using FinanceAgent.Application.Abstractions;
using FinanceAgent.Application.Agent;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.Prompts;

/// <summary>Reads the prompt templates from text files next to the binaries (once, then cached).</summary>
internal sealed class FilePromptTemplateSource(IOptions<AgentOptions> options) : IPromptTemplateSource
{
    private readonly Lazy<PromptTemplates> _templates = new(() => new PromptTemplates(
        Read(options.Value.SystemPromptFile),
        Read(options.Value.NoDataPromptFile)));

    public PromptTemplates Get() => _templates.Value;

    private static string Read(string relativeOrAbsolute)
    {
        var path = Path.IsPathRooted(relativeOrAbsolute)
            ? relativeOrAbsolute
            : Path.Combine(AppContext.BaseDirectory, relativeOrAbsolute);

        if (!File.Exists(path))
            throw new FileNotFoundException($"Prompt file not found: {path}", path);

        return File.ReadAllText(path);
    }
}
