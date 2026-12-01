namespace FinanceAgent.Infrastructure.Llm;

/// <summary>Resolves a possibly-relative model path by searching the current and parent directories.</summary>
internal static class ModelPathResolver
{
    public static string Resolve(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath))
            return configuredPath;

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, configuredPath);
                if (File.Exists(candidate)) return candidate;
            }
        }

        throw new FileNotFoundException(
            $"LLM model file '{configuredPath}' was not found in the working directory, the app folder, or any parent. " +
            "Run ./scripts/download-model.sh or set Llm:ModelPath to an absolute path.", configuredPath);
    }
}
