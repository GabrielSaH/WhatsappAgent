# Performance tuning on the development notebook

## Hardware

| | |
|---|---|
| CPU | Intel Core i5-1235U (12th gen, 15 W): 2 performance cores (4 threads) + 8 efficiency cores = 12 threads, AVX2 |
| RAM | 16 GB (shared with the integrated GPU) |
| GPU | Intel Iris Xe (integrated), Vulkan via Mesa ANV driver |
| OS | Ubuntu 24.04, .NET 10.0.15 |
| Model | Qwen3-4B-Instruct-2507, Q4_K_M (2.5 GB GGUF) |

## Two numbers that matter

An LLM reply has two phases, limited by different hardware resources:

| Phase | What happens | Bound by | Felt as |
|---|---|---|---|
| **Prefill** | The whole prompt (persona + data + history + message, ~800–1 700 tokens) is processed in batches. | **Compute** (matrix multiplications) | Delay before the answer starts |
| **Decode** | Tokens are generated one at a time; each one reads all 2.5 GB of weights. | **Memory bandwidth** | Writing speed |

## Method

`tools/FinanceAgent.Benchmark` uses the same classes as the API (`LlamaModelHost`, `LlamaSharpChatClient`,
`PromptBuilder`). It builds a realistic prompt (persona, sample financial data, two history messages, a question:
~1 400 tokens), discards a warm-up run, then measures with greedy sampling (temperature 0) so every configuration
generates the same text.

```bash
# CPU thread sweep
dotnet run -c Release --project tools/FinanceAgent.Benchmark -- --Llm:Backend Cpu --Llm:GpuLayerCount 0 --threads 4,8,10,12 --max-tokens 64
# Vulkan (integrated GPU)
dotnet run -c Release --project tools/FinanceAgent.Benchmark -- --Llm:Backend Vulkan --Llm:GpuLayerCount 99 --threads 4,8 --max-tokens 64
# Real multi-turn conversation through the agent, prompt caching off vs on
dotnet run -c Release --project tools/FinanceAgent.Benchmark -- --scenario conversation --Agent:MaxReplyTokens 150
```

Add `--show true` to print the generated text, and `--out file.md` to append the tables to a file.

## Results

### CPU backend (AVX2)

| threads | prompt tok | prefill s | prefill tok/s | gen tok | decode tok/s |
|--------:|-----------:|----------:|--------------:|--------:|-------------:|
| 4  | 1402 | 55.1 | 25.5 | 64 | 6.29 |
| 8  | 1402 | 47.4 | 29.6 | 64 | **7.69** |
| 10 | 1402 | 47.6 | 29.4 | 64 | 7.63 |
| 12 | 1402 | 46.2 | **30.4** | 64 | 6.61 |

- Generation peaks at **8 threads** and gets *worse* at 12. Decode is bandwidth-bound, and extra threads on efficiency
  cores and hyper-threads only add contention.
- Prefill barely improves beyond 8 threads (+3%).
- Results vary by about ±15% between runs (thermal throttling of a 15 W CPU).

### Vulkan backend (Iris Xe iGPU, all 36 layers offloaded)

| threads | prompt tok | prefill s | prefill tok/s | gen tok | decode tok/s |
|--------:|-----------:|----------:|--------------:|--------:|-------------:|
| 4 | 1403 | 13.5 | **103.7** | 64 | 7.84 |
| 8 | 1403 | 13.7 | 102.2 | 64 | 7.87 |

- **Prefill is 3.4× faster than the best CPU setting.** The iGPU's execution units are much better at batched matrix
  math.
- Decode is about the same as the CPU (~7.8 tok/s). The iGPU uses the *same* RAM, so it hits the same bandwidth limit.
- Thread count no longer matters, so 4 threads leave the CPU free for the web server.

### Prompt (KV-cache) reuse: real conversation through `TreasurerAgent`, Vulkan

| caching | turn | user | prompt tok | reused tok | new tok | reply tok | reply time s |
|--------:|-----:|------|-----------:|-----------:|--------:|----------:|-------------:|
| off | 1 | Ana   |  812 |    0 |  812 | 150 | 25.1 |
| off | 2 | Ana   | 1001 |    0 | 1001 | 150 | 26.9 |
| off | 3 | Ana   | 1171 |    0 | 1171 | 150 | 28.6 |
| off | 4 | Bruno |  793 |    0 |  793 | 136 | 23.8 |
| on  | 1 | Ana   |  812 |    0 |  812 | 150 | 25.2 |
| on  | 2 | Ana   | 1001 |  962 |   39 | 150 | 18.9 |
| on  | 3 | Ana   | 1171 | 1151 |   20 | 150 | 19.9 |
| on  | 4 | Bruno |  793 |  773 |   20 |  99 | 12.9 |

- From the second message on, 96–98% of the prompt comes from the cache, and what's left of the reply time is pure
  generation.
- A **different user** (turn 4) still reuses the shared persona + no-data block.
- In the running API, the startup warm-up pre-caches the persona, so even the *first* message of the day reuses it
  (measured: 899 of 977 tokens).
- On the CPU backend, where prefill is 3.4× slower, caching saves ~30 s per message instead of ~8 s.

## Chosen configuration (`appsettings.json`)

```json
"Llm": {
  "Backend": "Vulkan",
  "GpuLayerCount": 99,
  "Threads": 4,
  "BatchThreads": 4,
  "ContextSize": 4096,
  "BatchSize": 512,
  "PromptCaching": true,
  "WarmupOnStartup": true
}
```

Resulting end-to-end times observed through the API: **~13–20 s** for short answers in an ongoing conversation,
**~30–50 s** for long answers (250–300 tokens) or a new user with a data block. The model loads in ~1.4 s and uses
about 2.5 GB for weights plus ~0.6 GB for the 4 096-token KV cache.

### If Vulkan is unavailable

`WithAutoFallback(true)` makes LLamaSharp load the CPU build instead of crashing. For best CPU performance on this
machine, set:

```bash
Llm__Backend=Cpu Llm__Threads=8 Llm__BatchThreads=8 Llm__GpuLayerCount=0 dotnet run -c Release --project src/FinanceAgent.Api
```

## Other knobs (not needed here)

| Setting | Effect |
|---|---|
| Smaller model (e.g. `./scripts/download-model.sh small` → Qwen2.5-3B) | ~25% faster, noticeably weaker reasoning and Portuguese. |
| Bigger model (7–8B Q4) | Better answers, ~2× slower decode (~4 tok/s): about a minute per reply on this laptop. |
| `Agent:MaxReplyTokens` | Caps the longest (slowest) answers; 350 ≈ 260 Portuguese words. |
| `Agent:MaxHistoryMessages` | Fewer = smaller prompts; matters only when the cache misses. |
| `Llm:ContextSize` | 4096 fits persona + data + 6 messages + reply; larger costs RAM and attention time. |

Re-run the benchmark after any hardware or model change. The best settings are machine-specific, which is the whole
point of measuring.
