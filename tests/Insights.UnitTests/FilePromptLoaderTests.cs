using Insights.Agents;
using Xunit;

namespace Insights.UnitTests;

/// <summary>CodeAnt CWE-22: a prompt name must never read a file outside the prompt directory.</summary>
public sealed class FilePromptLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "prompt-loader-" + Guid.NewGuid().ToString("N"));
    private readonly string _prompts;

    public FilePromptLoaderTests()
    {
        _prompts = Path.Combine(_root, "prompts");
        Directory.CreateDirectory(Path.Combine(_prompts, "v2"));
        File.WriteAllText(Path.Combine(_prompts, "a.md"), "top");
        File.WriteAllText(Path.Combine(_prompts, "v2", "b.md"), "nested");
        File.WriteAllText(Path.Combine(_root, "secret.txt"), "outside");
        Directory.CreateDirectory(Path.Combine(_root, "prompts-evil"));
        File.WriteAllText(Path.Combine(_root, "prompts-evil", "c.md"), "sibling");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Reads_a_top_level_prompt()
        => Assert.Equal("top", await new FilePromptLoader(_prompts).LoadAsync("a.md"));

    [Fact]
    public async Task Reads_a_prompt_in_a_sub_folder()
        => Assert.Equal("nested", await new FilePromptLoader(_prompts).LoadAsync("v2/b.md"));

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("v2/../../secret.txt")]
    [InlineData("../prompts-evil/c.md")]
    public async Task Refuses_a_name_that_climbs_out(string name)
        => await Assert.ThrowsAsync<ArgumentException>(() => new FilePromptLoader(_prompts).LoadAsync(name));

    [Fact]
    public async Task Refuses_a_rooted_name()
        => await Assert.ThrowsAsync<ArgumentException>(
            () => new FilePromptLoader(_prompts).LoadAsync(Path.Combine(_root, "secret.txt")));
}
