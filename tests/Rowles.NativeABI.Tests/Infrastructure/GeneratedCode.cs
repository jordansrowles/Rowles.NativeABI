using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Rowles.NativeABI.Generator;
using Rowles.NativeABI.Tool;

namespace Rowles.NativeABI.Tests.Infrastructure;

/// <summary>Runs the generator on some source, and loads what it makes into this process.</summary>
internal static class GeneratedCode
{
    public static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
        .Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static readonly SyntaxTree[] s_support = [.. typeof(GeneratedCode).Assembly.GetManifestResourceNames()
        .Where(name => name.EndsWith(".cs", StringComparison.Ordinal))
        .Select(name => CSharpSyntaxTree.ParseText(SourceText.From(typeof(GeneratedCode).Assembly.GetManifestResourceStream(name)!)))];

    public static CSharpCompilation Compile(string code) => CSharpCompilation.Create("Example",
        s_support.Append(CSharpSyntaxTree.ParseText("using System; using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"test\")]\n" + code)), References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));

    public static GeneratorDriver Driver(string? baseline = null, bool frozen = false) => CSharpGeneratorDriver.Create(
        [new NativeABIGenerator().AsSourceGenerator()], additionalTexts: baseline is null ? [] : [new Baseline(baseline)],
        optionsProvider: frozen ? new FrozenOptions() : null, driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));

    public static GeneratedLibrary Generate(string source, string? baseline = null, string? expected = null, bool frozen = false)
    {
        var driver = Driver(baseline, frozen).RunGeneratorsAndUpdateCompilation(Compile(source), out var compilation, out var diagnostics);
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785").ToArray();
        if (expected == null) Assert.True(errors.Length == 0, string.Join("\n", (object[])errors));
        else Assert.Contains(errors, d => d.Id == expected);
        // A mistake must not also give errors about the support code, which hide the one that explains it.
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        string Field(string name) => (string?)compilation.GetTypeByMetadataName("Rowles.NativeABI.Runtime.NativeABIText")?
            .GetMembers(name).OfType<IFieldSymbol>().Single().ConstantValue ?? "";
        return new(Field("Header"), Field("Lock"), string.Join("\n", driver.GetRunResult().GeneratedTrees),
            diagnostics.ToArray(), compilation);
    }

    public static Assembly Load(GeneratedLibrary output)
    {
        using var stream = new MemoryStream();
        var result = output.Compilation.Emit(stream);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return Assembly.Load(stream.ToArray());
    }

    public static string Text(GeneratedLibrary library, string field) =>
        (string)Load(library).GetType("Rowles.NativeABI.Runtime.NativeABIText")!.GetField(field, BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;

    public static string Candidate(GeneratedLibrary library, params string[] symbols)
    {
        var text = library.Compilation.GetTypeByMetadataName("Rowles.NativeABI.Runtime.NativeABIText")!;
        var manifest = (string)((IFieldSymbol)text.GetMembers("Manifest").Single()).ConstantValue!;
        return ManifestFile.Select(manifest, "0.2.0", symbols);
    }

    /// <summary>A library with one of most things that a lock records.</summary>
    public const string Api = """
        [assembly: NativeContract("test_time", Meaning = "seconds")]
        [assembly: NativeContract("test_alias", Owns = false)]
        [assembly: NativeStatusMap(typeof(TimeoutException), 100, "late")]
        [NativeHandle("test_ticket")] internal class Ticket : IDisposable { public void Dispose() {} }
        public enum Diet { Plants, Meat, Both }
        [Flags] public enum Traits { Flies = 1, Swims = 2 }
        [NativeStruct("test_point")] internal struct Point { public int X; public int Y; }
        [NativeStruct("test_stats", Sized = true)] internal struct Stats { public uint StructSize; public int Count; public long Food; }
        internal static class Calls {
            [NativeExport("test_time")] public static int Duration(int portions = 3) => portions * 60;
            [NativeExport("test_alias")] public static Ticket Alias(Ticket item) => item;
            [NativeExport("test_read")] public static void Read(ref int amount) { amount = 1; }
            [NativeExport("test_feed")] public static int Feed(Diet diet, Traits traits, string? name) => diet == Diet.Both ? 1 : 0;
        }
        """;

    public static readonly Lazy<GeneratedLibrary> Original = new(() => Generate(Api));

    /// <summary>A library with a type, its close function and one more function.</summary>
    public const string Surface = """
        [assembly: NativeProject(typeof(Park), "test_park", ClosedBy = "test_close")]
        public class Park {
            public int Count(int days) => days;
            public string Name => "Richmond";
        }
        public static class Operations {
            [NativeExport("test_close")] public static void Close(Park park) {}
            [NativeExport("test_time")] public static int Seconds(int minutes) => minutes * 60;
        }
        """;

    public static readonly Lazy<string> Selected = new(() => Candidate(Generate(Surface), "test_park_count", "test_time"));
}
