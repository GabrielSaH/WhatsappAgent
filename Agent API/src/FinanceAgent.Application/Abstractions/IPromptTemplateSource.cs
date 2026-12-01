namespace FinanceAgent.Application.Abstractions;

/// <summary>The raw prompt texts (with {{PLACEHOLDERS}}) that define the agent's persona.</summary>
/// <param name="System">Persona, style and rules. Always sent.</param>
/// <param name="NoData">Instructions used instead of the user's data when the DB is not reachable.</param>
public sealed record PromptTemplates(string System, string NoData);

/// <summary>Where prompt texts come from (files on disk today; could be a DB or remote config later).</summary>
public interface IPromptTemplateSource
{
    PromptTemplates Get();
}
