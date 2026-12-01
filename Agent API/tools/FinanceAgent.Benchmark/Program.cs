// -------------------------------------------------------------------------------------------------
// LLM benchmark: measures how fast the local model runs on THIS machine with different settings,
// using exactly the same code path (LlamaModelHost + LlamaSharpChatClient + PromptBuilder) as the API.
//
//   dotnet run -c Release --project tools/FinanceAgent.Benchmark -- --threads 2,4,6,8,10,12
//   dotnet run -c Release --project tools/FinanceAgent.Benchmark -- --Llm:Backend Vulkan --Llm:GpuLayerCount 99 --threads 4
//
// Any "Llm:*" setting can be overridden on the command line (standard .NET configuration binding).
// Two numbers matter for a chat bot:
//   * prefill (prompt) tokens/s  → how long until the model starts answering (compute-bound, likes threads)
//   * decode (generation) tok/s  → how long the answer takes to write    (memory-bandwidth-bound)
// -------------------------------------------------------------------------------------------------
using System.Diagnostics;
using System.Globalization;
using System.Text;
using FinanceAgent.Application;
using FinanceAgent.Application.Agent.Prompting;
using FinanceAgent.Domain.Conversations;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Infrastructure;
using FinanceAgent.Infrastructure.FinancialData;
using FinanceAgent.Infrastructure.Llm;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var builder = Host.CreateApplicationBuilder(args);
builder.Configuration.AddJsonFile(FindApiSettings(), optional: true); // same Llm defaults as the API
builder.Configuration.AddCommandLine(args);                           // command line wins
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddFinanceAgentApplication();
builder.Services.AddFinanceAgentInfrastructure(builder.Configuration);
using var app = builder.Build(); // not started: hosted services (warm-up) do not run

var cfg = app.Services.GetRequiredService<IConfiguration>();
var threadList = (cfg["threads"] ?? "4,6,8,10,12").Split(',').Select(int.Parse).ToArray();
var maxTokens = int.Parse(cfg["max-tokens"] ?? "128");
var runs = int.Parse(cfg["runs"] ?? "1");
var outFile = cfg["out"];
var show = bool.Parse(cfg["show"] ?? "false"); // print the generated text (sanity check of the chat template)
var llm = app.Services.GetRequiredService<IOptions<LlamaSharpOptions>>().Value;

var modelHost = app.Services.GetRequiredService<LlamaModelHost>();
var chat = app.Services.GetRequiredService<LlamaSharpChatClient>();
var prompts = app.Services.GetRequiredService<IPromptBuilder>();

// --- load -------------------------------------------------------------------------------------
var sw = Stopwatch.StartNew();
await modelHost.GetWeightsAsync(CancellationToken.None);
var loadSeconds = sw.Elapsed.TotalSeconds;

// --- scenario "conversation": the real agent, multi-turn, prompt caching OFF vs ON ------------
if (cfg["scenario"] == "conversation")
{
    await RunConversationScenarioAsync(app.Services, llm, chat, outFile);
    return;
}

// --- realistic prompt: persona + sample financial data + short history + question -------------
var now = DateTimeOffset.UtcNow;
var messages = prompts.Build(new PromptInput(
    "Estou gastando demais? O que eu deveria cortar primeiro para conseguir montar minha reserva de emergência?",
    [
        new ConversationTurn(ConversationRole.User, "Oi! Quero organizar minhas finanças.", now),
        new ConversationTurn(ConversationRole.Assistant, "Oi! Vamos juntos. Me conta: qual é seu principal objetivo agora?", now),
    ],
    FinancialDataResult.Available(SampleFinancialDataProvider.Build("bench", now)),
    "Ana"));

// Warm-up (pages the weights into RAM, initialises backend kernels). Not measured.
await chat.GetResponseAsync(messages, new ChatOptions { MaxOutputTokens = 1, Temperature = 0 });

var report = new StringBuilder();
void Out(string line) { Console.WriteLine(line); report.AppendLine(line); }

Out($"## {llm.Backend} backend — {modelHost.ModelId}");
Out("");
Out($"- Machine: {Environment.ProcessorCount} logical CPUs, {Environment.OSVersion}");
Out($"- Native library: {modelHost.NativeLibraryDescription}");
Out($"- Context {llm.ContextSize}, batch {llm.BatchSize}, GPU layers {(llm.Backend == LlamaBackend.Vulkan ? llm.GpuLayerCount : 0)}, load {loadSeconds:F1}s");
Out("");
Out("| threads | prompt tok | prefill s | prefill tok/s | gen tok | decode tok/s | total s |");
Out("|--------:|-----------:|----------:|--------------:|--------:|-------------:|--------:|");

var results = new List<(int Threads, double Prefill, double Decode)>();
foreach (var t in threadList)
{
    modelHost.Parameters!.Threads = t;
    modelHost.Parameters.BatchThreads = t;

    for (var r = 0; r < runs; r++)
    {
        chat.ResetCache(); // fresh context with the new thread count, and no prompt reuse: measures raw speed
        var options = new ChatOptions { MaxOutputTokens = maxTokens, Temperature = 0, Seed = 42 };
        var timer = Stopwatch.StartNew();
        TimeSpan? first = null;
        UsageDetails? usage = null;
        var text = new StringBuilder();
        await foreach (var update in chat.GetStreamingResponseAsync(messages, options))
        {
            text.Append(update.Text);
            if (first is null && !string.IsNullOrEmpty(update.Text)) first = timer.Elapsed;
            usage = update.Contents.OfType<UsageContent>().FirstOrDefault()?.Details ?? usage;
        }
        var total = timer.Elapsed.TotalSeconds;
        var prefill = (first ?? timer.Elapsed).TotalSeconds;
        var inTok = usage?.InputTokenCount ?? 0;
        var outTok = usage?.OutputTokenCount ?? 0;
        var prefillRate = inTok / prefill;
        var decodeRate = outTok > 1 ? (outTok - 1) / (total - prefill) : 0;
        results.Add((t, prefillRate, decodeRate));
        if (show) Console.WriteLine($"--- output ---\n{text}\n--------------");
        Out($"| {t,7} | {inTok,10} | {prefill,9:F1} | {prefillRate,13:F1} | {outTok,7} | {decodeRate,12:F2} | {total,7:F1} |");
    }
}

var bestPrefill = results.MaxBy(x => x.Prefill);
var bestDecode = results.MaxBy(x => x.Decode);
Out("");
Out($"- Best prefill: {bestPrefill.Prefill:F1} tok/s with {bestPrefill.Threads} threads → recommended `BatchThreads`");
Out($"- Best decode: {bestDecode.Decode:F2} tok/s with {bestDecode.Threads} threads → recommended `Threads`");
var typical = 1200 / bestPrefill.Prefill + 250 / bestDecode.Decode;
Out($"- Estimated time for a typical reply (1200-token prompt, 250-token answer): {typical:F0}s");

if (outFile is not null)
{
    await File.AppendAllTextAsync(outFile, report + Environment.NewLine);
    Console.WriteLine($"(appended to {outFile})");
}

// Simulates real WhatsApp traffic through ITreasurerAgent (same prompt, memory and post-processing as the API):
// three messages from Ana, then one from Bruno. Run twice: without and with KV-cache reuse.
static async Task RunConversationScenarioAsync(IServiceProvider services, LlamaSharpOptions llm, LlamaSharpChatClient chat, string? outFile)
{
    var agent = services.GetRequiredService<FinanceAgent.Application.Agent.ITreasurerAgent>();
    (string User, string Name, string Text)[] script =
    [
        ("5511900000001", "Ana", "Oi! Ganho R$ 4.000 por mês e não consigo guardar nada. Por onde começo?"),
        ("5511900000001", "Ana", "Meus gastos fixos são uns R$ 2.800. Quanto eu deveria ter de reserva de emergência?"),
        ("5511900000001", "Ana", "E onde eu deixo o dinheiro da reserva?"),
        ("5511900000002", "Bruno", "Qual é o meu saldo atual?"),
    ];

    var report = new StringBuilder();
    void Out(string line) { Console.WriteLine(line); report.AppendLine(line); }
    Out($"## Conversation scenario — {llm.Backend}, {llm.Threads} threads");
    Out("");
    Out("| caching | turn | user | prompt tok | reused tok | new tok | reply tok | reply time s |");
    Out("|--------:|-----:|------|-----------:|-----------:|--------:|----------:|-------------:|");

    foreach (var caching in new[] { false, true })
    {
        llm.PromptCaching = caching;
        chat.ResetCache();
        foreach (var (user, _, _) in script) await agent.ResetConversationAsync(user, CancellationToken.None);

        var turn = 0;
        foreach (var (user, name, text) in script)
        {
            turn++;
            var reply = await agent.ReplyAsync(
                new FinanceAgent.Domain.Messaging.IncomingMessage($"bench-{caching}-{turn}", user, text, DateTimeOffset.UtcNow, name),
                CancellationToken.None);
            var reused = reply.CachedInputTokens ?? 0;
            Out($"| {(caching ? "on" : "off"),7} | {turn,4} | {name,-4} | {reply.InputTokens,10} | {reused,10} | {reply.InputTokens - reused,7} | {reply.OutputTokens,9} | {reply.Elapsed.TotalSeconds,12:F1} |");
        }
    }

    if (outFile is not null) await File.AppendAllTextAsync(outFile, report + Environment.NewLine);
}

static string FindApiSettings()
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
    {
        var candidate = Path.Combine(dir.FullName, "src", "FinanceAgent.Api", "appsettings.json");
        if (File.Exists(candidate)) return candidate;
    }
    return "appsettings.json";
}
