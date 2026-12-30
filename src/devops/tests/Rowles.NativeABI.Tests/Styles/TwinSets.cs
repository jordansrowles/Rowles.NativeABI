using Rowles.LeanCorpus.Tests.Shared.Fixtures;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>The libraries in src/devops/tests/Twins, which have a project for each style.</summary>
internal static class TwinSets
{
    public static string Root { get; } = Path.Combine(RepositoryTemporaryStorage.RepositoryRoot, "src", "devops", "tests", "Twins");

    public static readonly string[] Names = [.. Directory.GetDirectories(Root).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    public static TheoryData<string> All => [.. Names];

    public static string Read(string set, string part) =>
        string.Join("\n", Directory.GetFiles(Path.Combine(Root, set, part), "*.cs").Order(StringComparer.Ordinal).Select(File.ReadAllText));

    public static string Lock(string set) => File.ReadAllText(Path.Combine(Root, set, "native-abi.lock")).ReplaceLineEndings("\n");
}
