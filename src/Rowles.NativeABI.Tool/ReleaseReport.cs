using Rowles.NativeABI.Contracts;

namespace Rowles.NativeABI.Tool;

/// <summary>Whether the files of a release belong together. Each file is checked, even if an earlier one is wrong.</summary>
public sealed record ReleaseReport(string Target, bool Frozen, string AbiVersion, string LibraryVersion, string NativeHash, ReleaseFile[] Files, ReleaseCheck[] Checks)
{
    public bool Passed => Checks.All(check => check.Result != "failed");

    /// <param name="run">Whether to load the library and ask it what it is, in a process of its own.</param>
    internal static ReleaseReport Create(GeneratedText text, string managed, string library, string header, string contract, bool run)
    {
        var binary = new LibraryFile(library);
        var manifest = Manifest.Parse(text["Manifest"]);
        string target = binary.Target, identity = text["Identity"], prefix = manifest.Prefix;
        string headerText = Read(header), contractText = Read(contract);
        var checks = new List<ReleaseCheck>
        {
            Check("struct layouts", () => text.LayoutErrors() is { Length: > 0 } bad ? [bad] : []),
            ReleaseCheck.Of("lock file", contractText == text["Lock"] ? [] : [$"{contract} is not the lock of {managed}."]),
            ReleaseCheck.Of("header", headerText == text["Header"] ? [] : [$"{header} is not the header of {managed}."]),
            Check("exports", () => BinaryContract.Verify(library, target, text["Header"], text["Lock"])),
            ReleaseCheck.Of("build", binary.Identities() is var found && found.Contains(identity) ? []
                : [$"{library} was not built with {managed}. Expected {identity} Found {(found.Length == 0 ? "nothing" : string.Join(" ", found))}"]),
            !run ? new("run", "skipped", "Add --run to load the library and ask it what it is.")
                : target != LibraryProbe.ThisSystem ? new("run", "failed", $"The library is for {target} and this is {LibraryProbe.ThisSystem}.")
                : Check("run", () => LibraryProbe.Check(library, prefix, manifest.Abi, identity))
        };
        return new(target, text["Lock"].StartsWith(Manifest.Marker, StringComparison.Ordinal), manifest.Abi.ToString(), text["LibraryVersion"], manifest.NativeHash,
            [.. new[] { ("managed", managed), ("library", library), ("header", header), ("lock", contract) }.Select(file => new ReleaseFile(file.Item1, Path.GetFileName(file.Item2), LibraryFile.Sha256(file.Item2)))],
            [.. checks]);
    }

    private static string Read(string path) => File.ReadAllText(path).ReplaceLineEndings("\n");

    private static ReleaseCheck Check(string name, Func<string[]> check)
    {
        try { return ReleaseCheck.Of(name, check()); }
        catch (Exception error) when (error is InvalidDataException or IOException) { return ReleaseCheck.Of(name, error.Message); }
    }

    public override string ToString() => $"{(Passed ? "Passed" : "Failed")}: {Files[1].Name} for {Target}, library version {LibraryVersion}, {(Frozen ? "frozen API " + AbiVersion : "API not frozen")}\n" +
        string.Join("\n", Checks.Select(check => $"  {check.Result,-7} {check.Name}{string.Concat(check.Problems.Select(problem => "\n          " + problem))}"));
}

/// <param name="Role">managed, library, header or lock.</param>
public sealed record ReleaseFile(string Role, string Name, string Sha256);
