# FintechTCC: WhatsApp finance assistant

Two services that work as one:

| Folder | What it is |
|---|---|
| [`Baileys API/`](Baileys%20API/) | **WhatsApp gateway** (Node.js + Baileys). Receives WhatsApp messages, forwards them to the agent and sends back the reply. Also exposes `POST /api/messages/send` for proactive messages. |
| [`Agent API/`](Agent%20API/) | **FinanceAgent** (.NET 10 + local LLM). A "tesoureiro particular" that only talks about finances, ready to read the user's data from a financial DB API by phone number. |
| [`tools/mock-db-api/`](tools/mock-db-api/) | Optional mock of the future financial DB API, for demos. |

```
 User ⇄ WhatsApp ⇄ Baileys API ── POST /api/agent/chat {userId: phone, message} ──▶ FinanceAgent ──▶ local LLM
                     (gateway)  ◀───────────────────── {reply} ────────────────────┘      │
                                                                                          └─▶ financial DB API
                                                                       GET /users/{phone}/financial-snapshot
```

1. A user writes to the linked WhatsApp number.
2. The gateway resolves the sender's **phone number**, shows "typing…", and calls the agent, **waiting for the answer**.
3. The agent loads the conversation history and the user's financial data (requested **only with the phone number**),
   asks the local LLM, and returns the reply. Messages that are not about finances get a fixed refusal.
4. The gateway sends the reply to the user. If the agent fails or takes longer than `AGENT_TIMEOUT_MS`, the user
   gets the gateway's fallback message instead.

## Run everything with one command

Requirements: Node.js 20+, .NET 10 SDK, the LLM model file (~2.5 GB, once:
`cd "Agent API" && ./scripts/download-model.sh`).

```bash
npm start          # or ./start.sh (Linux/macOS), or start.cmd (Windows)
```

This builds both projects and starts them with their logs merged into one terminal (`[agent]`, `[bot]`, `[db]`).
The first run creates the root `.env` with fresh API keys. Then:

- if WhatsApp is not linked yet, scan the QR code shown in the terminal (WhatsApp › Settings › Linked devices);
- wait for `✔ Agent ready` (the model loads in a few seconds);
- send a message to the linked number.

`Ctrl+C` stops everything. If one service crashes, the launcher stops the other too.

## Configuration: the root `.env`

Both services are configured from this **one file**, so ports, URLs and keys always match on both sides. The
launcher translates it into each service's own settings (the gateway's env vars and the agent's `appsettings`
overrides). See [`.env.example`](.env.example) for all options.

| Setting | Default | Meaning |
|---|---|---|
| `BOT_PORT` / `AGENT_PORT` | `3000` / `5080` | Ports of the gateway and the agent. |
| `BOT_API_KEY` | generated | Protects the gateway's `/api/messages/*`. The agent uses it to send messages. |
| `AGENT_API_KEY` | generated | Protects the agent's `/api/*`. The gateway uses it to forward user messages. |
| `AGENT_TIMEOUT_MS` | `180000` | How long the gateway waits for the agent's reply. |
| `FINANCIAL_DATA_MODE` | `None` | `None` (no DB yet) · `Sample` (built-in fake data) · `Mock` (starts the mock DB API) · `Http` (real DB API). |
| `FINANCIAL_DATA_URL` | empty | Base URL of the real DB API (`Http` mode). |
| `FINANCIAL_DATA_PATH` | `/users/{phone}/financial-snapshot` | The agent's request. `{phone}` = digits with country code. |
| `FINANCIAL_DATA_API_KEY` / `_HEADER` | empty / `X-Api-Key` | Optional key for the DB API. |
| `LLM_BACKEND` | from appsettings (`Vulkan`) | `Vulkan` (GPU) or `Cpu`. |
| `WHATSAPP_AUTH_DIR` | `auth_state` | Folder with the linked WhatsApp session (relative to `Baileys API`). |

Settings that are not shared stay in each project: `Baileys API/.env` (fallback message, groups, log levels) and
`Agent API/src/FinanceAgent.Api/appsettings.json` (persona, LLM tuning, refusal text, memory).

## The financial DB API

The agent is ready for it: set `FINANCIAL_DATA_MODE=Http` and `FINANCIAL_DATA_URL`. No code changes. Its only
request is:

```
GET {FINANCIAL_DATA_URL}/users/5547999999999/financial-snapshot
```

The response format (accounts, current month, budgets, goals, investments, debts, transactions, market rates) is in
[`Agent API/docs/INTEGRATION_CONTRACTS.md`](Agent%20API/docs/INTEGRATION_CONTRACTS.md#3-financeagent--financial-db-api-future).
`404` means "unknown user". Errors or timeouts (4 s) make the agent answer without data and say so. Senders whose
phone number WhatsApp hides (LID-only) are never looked up.

To try the "with data" behaviour before the DB API exists, use `FINANCIAL_DATA_MODE=Mock`. The launcher then starts
[`tools/mock-db-api`](tools/mock-db-api/server.mjs), which serves [`users.json`](tools/mock-db-api/users.json): an
entry per phone number, or the `default` entry for any other number. Edits apply without a restart.

## Running a service on its own

Each project still runs alone with its own config:

```bash
cd "Agent API" && dotnet run -c Release --project src/FinanceAgent.Api     # http://localhost:5080
cd "Baileys API" && npm run dev                                              # uses Baileys API/.env
```

Without the launcher, keep the gateway's `AI_API_URL` (`http://localhost:5080/api/agent`) and `AI_API_KEY` in line
with the agent's `ApiSecurity:InboundApiKey`. Test the agent without WhatsApp:

```bash
curl -X POST localhost:5080/api/agent/chat -H 'Content-Type: application/json' \
  -H "Authorization: Bearer $AGENT_API_KEY" -d '{"userId":"5547999999999","message":"Qual é meu saldo?"}'
```

## Tests

```bash
npm test     # agent unit + integration tests (no model needed) and the gateway's TypeScript check
```
