using System.Reflection;
using System.Text.Json;
using Rowles.NativeABI.Contracts;
using Rowles.NativeABI.Tool;
using Rowles.NativeABI.Tool.Review;

const string usage = """
    Usage: nativeabi <command>

      header <assembly> <header>                     Write the C header
      accept <assembly> <lock>                       Save the C API as the one to keep compatible
      verify <assembly> <library> <header> <lock>    Check a published library
      report <assembly>                              List what was exported, and what was left out and why

      select <assembly> <new lock> <version> <functions, prefix* or --all>    Choose the functions of a frozen API
      diff <old lock> <new lock> [--strict]                                   Compare two frozen APIs

      review <assembly> <new review> <old review or -> [dependencies] [--strict]    Find functions whose code changed
      accept-review <new review> <old review>                                       Approve those changes

    The assembly is the managed DLL from the build. It is loaded, so only use one that you trust.
    Add --json for output that another program can read.
    """;
if (args is [] or ["--help" or "-h" or "help"])
{
    await Console.Out.WriteLineAsync(usage);
    return 0;
}

bool json = args.Contains("--json");
bool strict = args.Contains("--strict");
args = args.Where(arg => arg is not ("--json" or "--strict")).ToArray();
Task Print(object value, string message) => Console.Out.WriteLineAsync(json ? JsonSerializer.Serialize(value) : message);

try
{
    if (strict && args.FirstOrDefault() is not ("review" or "diff")) throw new ArgumentException("--strict applies to review and diff.");
    if (args is ["diff", var oldPath, var newPath])
    {
        var before = await File.ReadAllTextAsync(oldPath);
        var after = await File.ReadAllTextAsync(newPath);
        var changes = ManifestFile.Compare(before, after);
        var old = Manifest.Parse(before);
        var next = Manifest.Parse(after);
        var summary = new { previous = old.Abi, current = next.Abi, next.NativeHash, next.BindingHash, changes };
        await Print(summary, $"{old.Abi} to {next.Abi}\nNative {next.NativeHash}\nBindings {next.BindingHash}\n" +
            string.Join("\n", changes.Select(change => change.Category + " " + change.Symbol)));
        return changes.Any(c => c.Category == "breaking" || strict && c.Category != "added") ? 1 : 0;
    }
    if (args is ["accept-review", var candidate, var baseline])
    {
        LockFile.CheckDestination(baseline);
        SemanticLock.Read(candidate);
        File.Copy(candidate, baseline, overwrite: true);
        await Print(new { baseline }, "Accepted " + baseline);
        return 0;
    }
    if (args is not (["select", _, _, _, _, ..] or ["header" or "accept", _, _] or ["report", _] or ["verify", _, _, _, _] or ["review", _, _, _, ..]))
        throw new ArgumentException("That command or its arguments are not right.\n\n" + usage);
    var library = Assembly.LoadFrom(Path.GetFullPath(args[1]));
    var text = library.GetType("Rowles.NativeABI.Runtime.NativeABIText", true)!;
    if (text.GetMethod("VerifyLayouts")!.Invoke(null, null) is string { Length: > 0 } bad)
        throw new InvalidDataException("Struct layouts differ " + bad);
    string Read(string field) => (string)text.GetField(field)!.GetRawConstantValue()!;
    switch (args[0])
    {
        case "select":
            var selected = ManifestFile.Select(Read("Manifest"), args[3], args[4..]);
            ManifestFile.Create(args[2], selected);
            var manifest = Manifest.Parse(selected);
            await Print(new { path = args[2], manifest.Abi, manifest.NativeHash, manifest.BindingHash, count = manifest.Entries.Count },
                $"{args[2]} ({manifest.Entries.Count} entries)\nNative {manifest.NativeHash}\nBindings {manifest.BindingHash}");
            return 0;
        case "review":
            var output = Path.GetFullPath(args[2]);
            LockFile.CheckDestination(output);
            if (args[3] != "-" && output.Equals(Path.GetFullPath(args[3]), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Keep the candidate separate from the reviewed baseline.");
            if (strict && args[3] == "-") throw new ArgumentException("Strict review requires a baseline.");
            var previous = args[3] == "-" ? null : SemanticLock.Read(args[3]);
            var rows = SemanticLock.Capture(library, args.Skip(4).Select(path => Assembly.LoadFrom(Path.GetFullPath(path))).ToArray());
            await File.WriteAllLinesAsync(output, rows.Select(pair => pair.Key + "\t" + pair.Value));
            var changes = previous == null ? [] : SemanticLock.Changes(previous, rows).ToArray();
            var limits = rows.Keys.Where(k => k.StartsWith("outside ") || k.StartsWith("unresolved ")).ToArray();
            await Print(new { output, changes, limits }, string.Join("\n", limits.Concat(changes.Select(c => c.ToString()))) + $"\nReview changes {changes.Length}");
            return strict && changes.Length != 0 ? 1 : 0;
        case "report":
            var report = Read("Report");
            var skipped = Read("Skipped");
            var generated = Read("Lock");
            var frozen = generated.StartsWith(Manifest.Marker, StringComparison.Ordinal);
            var contractInfo = Manifest.Parse(Read("Manifest"));
            var exports = generated.Split('\n').Where(row => row.Contains("\tint32_t ")).ToArray();
            var libraryVersion = Read("LibraryVersion");
            await Print(new { report, skipped, exports, frozen, libraryVersion, contractInfo.Abi, contractInfo.NativeHash, contractInfo.BindingHash },
                $"Library {libraryVersion} Frozen {frozen} Candidate ABI {contractInfo.Abi}\nNative {contractInfo.NativeHash}\nBindings {contractInfo.BindingHash}\n" + report + skipped + string.Join("\n", exports));
            return 0;
        case "verify":
            var contract = (await File.ReadAllTextAsync(args[4])).ReplaceLineEndings("\n");
            if (contract != Read("Lock")) throw new InvalidDataException("Lock differs from generated contract.");
            var header = (await File.ReadAllTextAsync(args[3])).ReplaceLineEndings("\n");
            if (header != Read("Header")) throw new InvalidDataException("Header differs from generated declarations.");
            var errors = BinaryContract.Verify(args[2], header, contract);
            await Print(new { errors }, errors.Length == 0 ? "Native exports match." : string.Join("\n", errors));
            return errors.Length == 0 ? 0 : 1;
        case "accept":
            LockFile.Accept(args[2], Read("Baseline"), Read("Lock"));
            break;
        default:
            LockFile.CheckDestination(args[2]);
            await File.WriteAllTextAsync(args[2], Read("Header"));
            break;
    }
    await Print(new { path = args[2] }, args[2]);
    return 0;
}
catch (Exception error)
{
    await Print(new { error = error.Message }, error.Message);
    return 1;
}
