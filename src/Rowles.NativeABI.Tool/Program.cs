using System.Reflection;
using System.Text;
using System.Text.Json;
using Rowles.NativeABI.Contracts;
using Rowles.NativeABI.Tool;
using Rowles.NativeABI.Tool.Review;

const string usage = """
    Usage: nativeabi <command>

      header <assembly> <header>                     Write the C header
      accept <assembly> <lock>                       Save the C API as the one to keep compatible
      verify <assembly> <library> <header> <lock> [--run]    Check that the files of a release belong together
      report <assembly>                              List what was exported, and what was left out and why

      select <assembly> <new lock> <version> <functions, prefix* or --all>    Choose the functions of a frozen API
      diff <old lock> <new lock> [--strict]                                   Compare two frozen APIs

      review <assembly> <new review> <old review or -> [dependencies] [--strict]    Find functions whose code changed
      accept-review <new review> <old review>                                       Approve those changes

    The assembly is the managed DLL from the build. It is loaded, so only use one that you trust.
    With --run, verify also loads the native library and asks it what it is.
    Add --json for output that another program can read.
    """;
if (args is [] or ["--help" or "-h" or "help"])
{
    await Console.Out.WriteLineAsync(usage);
    return 0;
}

if (args is [LibraryProbe.Command, var probed, var probedPrefix])
{
    Console.OutputEncoding = Encoding.UTF8;
    await Console.Out.WriteLineAsync(LibraryProbe.Ask(probed, probedPrefix));
    return 0;
}

bool json = args.Contains("--json");
bool run = args.Contains("--run");
bool strict = args.Contains("--strict");
args = args.Where(arg => arg is not ("--json" or "--strict" or "--run")).ToArray();
Task Print(object value, string message) => Console.Out.WriteLineAsync(json ? JsonSerializer.Serialize(value) : message);

try
{
    if (strict && args.FirstOrDefault() is not ("review" or "diff")) throw new ArgumentException("--strict applies to review and diff.");
    if (run && args.FirstOrDefault() is not "verify") throw new ArgumentException("--run applies to verify.");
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
    var text = GeneratedText.Load(args[1]);
    if (args is ["verify", var managed, var native, var headerPath, var lockPath])
    {
        var release = ReleaseReport.Create(text, managed, native, headerPath, lockPath, run);
        await Print(release, release.ToString());
        return release.Passed ? 0 : 1;
    }
    if (text.LayoutErrors() is { Length: > 0 } bad)
        throw new InvalidDataException("Struct layouts differ " + bad);
    string Read(string field) => text[field];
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
            var rows = SemanticLock.Capture(text.Library, args.Skip(4).Select(path => Assembly.LoadFrom(Path.GetFullPath(path))).ToArray());
            await File.WriteAllLinesAsync(output, rows.Select(pair => pair.Key + "\t" + pair.Value));
            var changes = previous == null ? [] : SemanticLock.Changes(previous, rows).ToArray();
            var limits = rows.Keys.Where(k => k.StartsWith("outside ") || k.StartsWith("unresolved ")).ToArray();
            var notCompared = SemanticLock.NotCompared(rows.Keys);
            await Print(new { output, changes, notCompared, limits }, string.Concat(changes.Select(c => c + "\n")) +
                $"Review changes {changes.Length}\n{limits.Length} calls lead to code that was not compared, such as .NET itself. Use --json to list them." +
                (notCompared.Length == 0 ? "" : $"\nNot compared at all: {string.Join(", ", notCompared)}. Add the paths of those DLLs to include them."));
            return strict && changes.Length != 0 ? 1 : 0;
        case "report":
            var report = Read("Report");
            var skipped = Read("Skipped");
            var generated = Read("Lock");
            var frozen = generated.StartsWith(Manifest.Marker, StringComparison.Ordinal);
            var contractInfo = Manifest.Parse(Read("Manifest"));
            var exports = generated.Split('\n').Where(row => row.Contains("\tint32_t ")).ToArray();
            var libraryVersion = Read("LibraryVersion");
            var omitted = skipped.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(row => row.Split('\t')).Select(row => new { member = row[0], reason = row[1] });
            var functions = exports.Select(row => row.Split('\t')).Select(row => new
            {
                symbol = row[0], member = row[1], declaration = row[2].Split(" | ")[0], notes = row[2].Contains(" | ") ? row[2][(row[2].IndexOf(" | ", StringComparison.Ordinal) + 3)..] : ""
            });
            await Print(new { report, skipped = omitted, exports = functions, frozen, libraryVersion, contractInfo.Abi, contractInfo.NativeHash, contractInfo.BindingHash },
                $"Library {libraryVersion} Frozen {frozen} Candidate ABI {contractInfo.Abi}\nNative {contractInfo.NativeHash}\nBindings {contractInfo.BindingHash}\n" + report + skipped + string.Join("\n", exports));
            return 0;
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
