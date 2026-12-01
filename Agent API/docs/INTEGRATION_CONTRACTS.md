# Integration contracts

FinanceAgent talks to two external systems: the **WhatsApp gateway** ("Baileys API", in both directions) and the
**future financial DB API** (outbound only). All bodies are JSON with camelCase property names. When both services are
started with `npm start` from the repository root, ports, URLs and keys come from the root `.env`.

---

## 1. WhatsApp gateway → FinanceAgent (inbound, synchronous): the main path

The gateway ("Baileys API") calls this for **every text message** a user sends and **waits for the reply**, keeping
"typing…" visible in the chat meanwhile. It then sends the returned `reply` to the user.

```
POST http://<agent-host>:5080/api/agent/chat
Content-Type: application/json
Authorization: Bearer <ApiSecurity:InboundApiKey>     (or X-Api-Key: <key>; required when the key is configured)
```

```json
{
  "userId": "5511999998888",
  "message": "Quanto devo guardar por mês?",
  "senderName": "Ana",
  "messageId": "3EB0C4A1F29D7E"
}
```

| Field | Required | Notes |
|---|---|---|
| `userId` | yes | The sender's **phone number**, digits only with country code. Key for conversation memory and the only value sent to the financial DB API (§3). When WhatsApp hides the number (LID-only sender) the gateway sends the raw `…@lid` id instead, and the agent then answers **without** querying the DB. |
| `message` | yes | 1–4096 characters (the gateway truncates longer texts). |
| `senderName` | no | WhatsApp display name; the agent may use it to address the user. |
| `messageId` | no | WhatsApp message id, for log correlation. |

Response `200 OK`:

```json
{
  "reply": "*Comece pela reserva de emergência* …",
  "dataStatus": "Available",
  "elapsedSeconds": 16.8,
  "promptTokens": 1636, "cachedPromptTokens": 1243, "replyTokens": 243,
  "isFallback": false,
  "isOutOfScope": false
}
```

- `reply` is already formatted for WhatsApp (`*bold*`, `_italic_`, `- lists`), at most ~3 000 characters.
- `isOutOfScope: true` → the message was not about finances and `reply` is the standard refusal (`Agent:OutOfScopeReplyText`).
- `isFallback: true` → the LLM failed and `reply` is the apology text (`Agent:FallbackReplyText`).
- Typical latency with the local LLM: **2–7 s** for refusals, **10–50 s** for real answers. Replies are generated one at a
  time, so the gateway waits up to `AI_TIMEOUT_MS` (default 180 s) before sending its own fallback message. If the
  gateway gives up, the aborted request also cancels the generation.
- `400` invalid body (ProblemDetails with `errors`), `401` wrong or missing key.

### 1b. Queued alternative: `POST /api/whatsapp/messages`

For callers that cannot wait: the agent answers `202 Accepted` immediately and delivers the reply later through §2.

```json
{ "messageId": "3EB0C4A1F29D7E", "from": "5511999998888", "text": "Quanto devo guardar por mês?", "senderName": "Ana" }
```

| Status | Body | Meaning |
|---|---|---|
| `202 Accepted` | `{"messageId":"…","status":"queued","queueLength":1}` | Will be answered via §2. |
| `200 OK` | `{"messageId":"…","status":"duplicate","queueLength":0}` | Already received; ignored (ids kept 60 min). |
| `400` / `401` | | Invalid body / wrong or missing key. |
| `503 Service Unavailable` | ProblemDetails | Queue full; retry later. |

---

## 2. FinanceAgent → WhatsApp gateway (outbound message)

Used by the queued path (§1b). Matches the gateway's own send endpoint.

```
POST {WhatsApp:BaseUrl}{WhatsApp:SendMessagePath}      default: http://localhost:3000/api/messages/send
Content-Type: application/json
Authorization: Bearer {WhatsApp:ApiKey}                (= the gateway's BOT_API_KEY)
```

```json
{
  "phone": "5511999998888",
  "message": "*Comece pela reserva de emergência* …\n\nℹ️ _Ainda não tenho acesso aos seus dados financeiros…_",
  "replyToMessageId": "3EB0C4A1F29D7E"
}
```

- `phone` is digits only (a `…@s.whatsapp.net` user id is converted); `replyToMessageId` is informational.
- Any `2xx` is success. On `5xx`/timeouts the agent retries 3 times with exponential back-off. The gateway answers
  `503` while WhatsApp is not connected and `404` if the number is not on WhatsApp.
- `WhatsApp:ApiKeyHeader` = `Authorization` (default) sends `Bearer <key>`; any other header name sends the raw key.
- Body shape lives only in `src/FinanceAgent.Infrastructure/WhatsApp/SendMessageRequest.cs`.

---

## 3. FinanceAgent → Financial DB API (future)

The agent asks for a user's data with **one request that carries only the phone number**:

```
GET {FinancialData:BaseUrl}/users/{phone}/financial-snapshot
{FinancialData:ApiKeyHeader}: {FinancialData:ApiKey}      (only if configured)
```

`{phone}` is the international number, digits only, e.g. `5511999998888`. The path is configurable
(`FinancialData:SnapshotPathTemplate`), a query string works too: `/financial-snapshot?phone={phone}`. Senders without a
known phone number are never sent (status `UserNotFound`). A ready-made mock of this API is in `tools/mock-db-api`
at the repository root (`FINANCIAL_DATA_MODE=Mock`).

### Responses and how the agent reacts

| DB API response | Agent status | Agent behaviour |
|---|---|---|
| `200` + snapshot JSON | `Available` | Answers using the data; no disclaimer. |
| `404`, or the sender has no known phone number (no request is made) | `UserNotFound` | Answers as a general advisor + "no access to your data" notice. |
| other status, timeout (4 s), network error, invalid JSON, circuit open | `Unreachable` | Same as above; a warning is logged. |
| `FinancialData:Mode = None` (today) | `NotConfigured` | Same as above, without any network call. |

### Snapshot body (`200 OK`)

Amounts are decimals in `currency`. **Expenses in `recentTransactions` are negative.** Percentages are plain numbers
(`12.5` = 12.5%). Dates are ISO-8601. Lists may be empty or omitted; `currentMonth` and `market` may be `null` or
omitted.

```json
{
  "userId": "5511999998888",
  "currency": "BRL",
  "asOf": "2026-11-24T14:00:00-03:00",
  "accounts": [
    { "name": "Conta corrente", "type": "corrente", "balance": 1850.40 },
    { "name": "Poupança",       "type": "poupança", "balance": 3200.00 }
  ],
  "currentMonth": {
    "month": "2026-11-01",
    "income": 5200.00,
    "expenses": 4310.75,
    "expensesByCategory": { "Moradia": 1600.00, "Alimentação": 1120.35, "Lazer": 610.40 }
  },
  "budgets": [
    { "category": "Alimentação", "limit": 1000.00, "spent": 1120.35 }
  ],
  "goals": [
    { "name": "Reserva de emergência", "targetAmount": 15000.00, "currentAmount": 3200.00, "deadline": "2027-12-01" }
  ],
  "investments": [
    { "name": "Tesouro Selic", "type": "Tesouro Direto", "currentValue": 2000.00 }
  ],
  "debts": [
    { "name": "Cartão de crédito (rotativo)", "outstandingBalance": 2400.00, "monthlyInterestRate": 12.5, "monthlyPayment": 300.00 }
  ],
  "recentTransactions": [
    { "date": "2026-11-08", "description": "Supermercado", "category": "Alimentação", "amount": -412.90 },
    { "date": "2026-11-01", "description": "Salário",      "category": "Receita",     "amount": 5200.00 }
  ],
  "market": {
    "selicAnnual": 15.0,
    "cdiAnnual": 14.9,
    "savingsAnnual": 8.3,
    "inflationIpca12Months": 4.7,
    "asOf": "2026-11-24"
  }
}
```

> `market` is optional but **strongly recommended**: tests showed the small local model invents rates when they are
> not provided, and quotes them correctly when they are (see ARCHITECTURE §8).

Recommendations for the DB API team:

- Send **at most ~50 recent transactions**. The agent shows the model only the 10 most recent anyway (prompt size =
  response time on a laptop).
- Respond in **under 1 s**. The agent gives up after 4 s per attempt and answers without data.
- `deadline` and `currentMonth` may be omitted or `null`.

### Enabling it

```json
"FinancialData": {
  "Mode": "Http",
  "BaseUrl": "http://localhost:8080",
  "SnapshotPathTemplate": "/users/{phone}/financial-snapshot",
  "ApiKey": "secret",
  "ApiKeyHeader": "X-Api-Key",
  "TimeoutSeconds": 4,
  "CacheSeconds": 60
}
```

With the root launcher: `FINANCIAL_DATA_MODE=Http` and `FINANCIAL_DATA_URL=...` in the root `.env`.

No code changes are needed. The contract is enforced by `HttpFinancialDataProviderTests`, which serialize the domain
model and parse it back exactly as the DB API's JSON would be parsed.
