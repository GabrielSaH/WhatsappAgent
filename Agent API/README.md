# FinanceAgent: a local LLM "private treasurer" for WhatsApp

A C#/.NET 10 agent that answers WhatsApp messages as a personal finance advisor (a *tesoureiro particular*),
running a large language model **entirely on the local machine**: no cloud API, no per-message cost, and user data
never leaves the computer.

- **Inbound:** the WhatsApp gateway ("Baileys API" in this repository) `POST`s each user message to
  `/api/agent/chat` with the sender's phone number, and waits for the reply.
- **Processing:** the agent runs: memory + financial data + prompt + local LLM.
- **Scope:** it only talks about finances. Off-topic messages get a fixed refusal (see ARCHITECTURE §4.3).
- **Financial data:** the agent is ready to call a future *financial DB API* with **only the user's phone number**
  (`GET /users/{phone}/financial-snapshot`). Until it exists, the agent works as a general financial advisor and
  **states clearly that it has no access to the user's data**.

```
WhatsApp ⇄ gateway ──POST /api/agent/chat {userId: phone, message}──▶ TreasurerAgent ──▶ local LLM (Qwen3-4B, llama.cpp)
                   ◀────────────────── {reply} ─────────────────────┘        └──▶ financial DB API: GET /users/{phone}/…
```

**Run it together with the gateway:** `npm start` in the repository root (see the root README). Both services are
then configured from the root `.env`.

## Quick start

Requirements: .NET 10 SDK, ~3 GB disk, 8+ GB RAM. Optional: a Vulkan-capable GPU (an Intel Iris Xe counts).

```bash
./scripts/download-model.sh                      # 2.5 GB GGUF model → models/
dotnet test                                      # 85 tests, no model needed (LLM is faked)
dotnet run -c Release --project src/FinanceAgent.Api   # http://localhost:5080
```

Then, in another terminal:

```bash
# Synchronous test: the reply comes back in the response
curl -X POST localhost:5080/api/agent/chat -H 'Content-Type: application/json' \
  -d '{"userId":"5511999998888","message":"Ganho 4 mil e não consigo guardar nada. Por onde começo?"}'

# Queued flow: 202 immediately, then the reply shows up in the dev outbox
curl -X POST localhost:5080/api/whatsapp/messages -H 'Content-Type: application/json' \
  -d '{"messageId":"m1","from":"5511999998888","text":"Qual é meu saldo?"}'
curl localhost:5080/api/dev/outbox
```

More requests are in [src/FinanceAgent.Api/FinanceAgent.Api.http](src/FinanceAgent.Api/FinanceAgent.Api.http).
To see how the agent behaves *with* user data, start it with fictitious sample data:
`FinancialData__Mode=Sample dotnet run -c Release --project src/FinanceAgent.Api`.

## Solution layout

| Project | Role |
|---|---|
| `src/FinanceAgent.Domain` | Plain C# types: messages, conversation turns, the financial data model. No dependencies. |
| `src/FinanceAgent.Application` | The agent: orchestration, prompt building, post-processing, and the **ports** (interfaces) it needs. Prompt texts live in `Prompts/*.md`. |
| `src/FinanceAgent.Infrastructure` | **Adapters** for those ports: the local LLM (LLamaSharp/llama.cpp), WhatsApp HTTP client, DB API client, memory, queue. |
| `src/FinanceAgent.Api` | ASP.NET Core host: HTTP endpoints, background worker, health check, configuration. |
| `tools/FinanceAgent.Benchmark` | Measures LLM speed on the current machine to choose backend/threads. |
| `tests/FinanceAgent.Tests` | xUnit unit and integration tests (in-memory API with a fake LLM). |

## Documentation

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): how everything works, layer by layer, and why.
- [docs/INTEGRATION_CONTRACTS.md](docs/INTEGRATION_CONTRACTS.md): JSON contracts for the WhatsApp bot and the financial DB API.
- [docs/PERFORMANCE_TUNING.md](docs/PERFORMANCE_TUNING.md): benchmarks on the development notebook and the chosen settings.

## Main configuration (`src/FinanceAgent.Api/appsettings.json`)

| Setting | Default | Meaning |
|---|---|---|
| `Llm:Backend` | `Vulkan` | `Vulkan` (GPU, incl. Intel iGPU) or `Cpu`. |
| `Llm:GpuLayerCount` | `99` | Layers offloaded to the GPU (99 = all). |
| `Llm:Threads` | `4` | CPU threads. |
| `Llm:PromptCaching` | `true` | Reuse the KV cache between messages (large speed-up). |
| `FinancialData:Mode` | `None` | `None` (no DB yet) · `Sample` (fake data for demos) · `Http` (real DB API). |
| `FinancialData:SnapshotPathTemplate` | `/users/{phone}/financial-snapshot` | The DB request; `{phone}` = digits with country code. |
| `WhatsApp:Mode` | `Http` (`DevOutbox` in Development) | Deliver replies to the bot API, or keep them in memory for testing. |
| `WhatsApp:BaseUrl` / `SendMessagePath` | `http://localhost:3000` / `/api/messages/send` | The gateway's send endpoint (queued flow only). |
| `WhatsApp:ApiKey` | empty | The gateway's `BOT_API_KEY`, sent as `Authorization: Bearer`. |
| `ApiSecurity:InboundApiKey` | empty | Shared secret callers send as `Authorization: Bearer` or `X-Api-Key` (the gateway's `AI_API_KEY`). **Set it outside development.** |
| `Agent:NoDataNotice` | `EveryReply` | When to append the "no access to your data" notice. |
| `Agent:OutOfScopeReplyText` | (pt-BR text) | The fixed reply to messages that are not about finances. |

Every setting can be overridden with environment variables (`Llm__Backend=Cpu`) or command-line arguments
(`--Llm:Backend Cpu`), using standard .NET configuration.
