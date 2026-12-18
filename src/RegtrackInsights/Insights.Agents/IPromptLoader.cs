namespace Insights.Agents;

/// <summary>Prompts are files under Agents:PromptDirectory, never string literals in code (docs/CONFIGURATION.md).</summary>
public interface IPromptLoader
{
    Task<string> LoadAsync(string fileName, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IPromptLoader"/>
public sealed class FilePromptLoader(string promptDirectory) : IPromptLoader
{
    public Task<string> LoadAsync(string fileName, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(Path.IsPathRooted(promptDirectory) ? promptDirectory : Path.Combine(AppContext.BaseDirectory, promptDirectory));
        var rootWithSeparator = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

        // Prompt names may carry a sub-folder ("v2/03_narrative_analyst.md"), so the folder part is
        // kept - but the resolved file must stay inside the prompt directory (CWE-22). A rooted name
        // or a "..\" climb resolves outside it and is refused, never read.
        var fullPath = Path.GetFullPath(Path.Combine(rootWithSeparator, fileName));
        if (Path.IsPathRooted(fileName) || !fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Prompt file '{fileName}' resolves outside the prompt directory.", nameof(fileName));

        return File.ReadAllTextAsync(fullPath, cancellationToken);
    }
}
