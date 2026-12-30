using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Rowles.NativeABI.Generator;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>Gives one library a C API with the attributes inside it, and again from a separate project.</summary>
internal static class TwoStyles
{
    public const string Library = "Parks";
    public const string Wrapper = "Parks.Native";

    // The projects have these from ImplicitUsings.
    private const string Usings = """
        global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq;
        global using System.Threading; global using System.Threading.Tasks;
        """;

    private static readonly CSharpParseOptions s_parse = new(LanguageVersion.Preview, DocumentationMode.Parse);

    public static readonly ImmutableArray<MetadataReference> Framework = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
        .Select(path => MetadataReference.CreateFromFile(path))];

    private static readonly ImmutableArray<SyntaxTree> s_support = [.. typeof(TwoStyles).Assembly.GetManifestResourceNames()
        .Where(name => name.EndsWith(".cs", StringComparison.Ordinal))
        .Select(name => CSharpSyntaxTree.ParseText(SourceText.From(typeof(TwoStyles).Assembly.GetManifestResourceStream(name)!), s_parse))];

    private static readonly SyntaxTree s_usings = CSharpSyntaxTree.ParseText(Usings, s_parse);

    /// <summary>Goes between the files of a library that has several.</summary>
    public const string NextFile = "\n// next file\n";

    private static IEnumerable<SyntaxTree> Parse(string source) =>
        source.Split(NextFile).Select(file => CSharpSyntaxTree.ParseText("#nullable enable\n" + file, s_parse));

    private static CSharpCompilation Compile(string name, IEnumerable<SyntaxTree> trees, params MetadataReference[] references) =>
        CSharpCompilation.Create(name, trees.Append(s_usings), Framework.AddRange(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));

    public static StyleOutput Inside(string library, string contract, string name = Library, string? baseline = null, bool frozen = false) =>
        Generate(Compile(name, [.. s_support, .. Parse(library), .. Parse(contract)]), [], baseline, frozen);

    /// <param name="reference">Whether to compile against a reference assembly, as a project reference does, or the library itself, as a package does.</param>
    public static StyleOutput Outside(string library, string contract, bool reference, string name = Library, string? baseline = null, bool frozen = false)
    {
        var (assembly, documentation) = Emit(Compile(name, Parse(library)), reference);
        return Generate(Compile(Wrapper, [.. s_support, .. Parse(contract)], assembly), [new Documentation(name, documentation)], baseline, frozen);
    }

    /// <summary>Compiles a library that already has a C API of its own.</summary>
    public static StyleOutput Around(StyleOutput inner, string contract)
    {
        var (assembly, documentation) = Emit(inner.Compilation, reference: false);
        return Generate(Compile(Wrapper, [.. s_support, .. Parse(contract)], assembly), [new Documentation(Library, documentation)], null, false);
    }

    private static (MetadataReference, string) Emit(Compilation compilation, bool reference)
    {
        using MemoryStream image = new(), documentation = new();
        var result = compilation.Emit(image, xmlDocumentationStream: documentation,
            options: reference ? new EmitOptions(metadataOnly: true, includePrivateMembers: false) : null);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return (MetadataReference.CreateFromImage(image.ToArray()), System.Text.Encoding.UTF8.GetString(documentation.ToArray()));
    }

    private static StyleOutput Generate(CSharpCompilation compilation, AdditionalText[] files, string? baseline, bool frozen)
    {
        if (baseline != null) files = [.. files, new Baseline(baseline)];
        var driver = CSharpGeneratorDriver.Create([new NativeABIGenerator().AsSourceGenerator()], files, s_parse, new StyleOptions(frozen));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var reported);
        var errors = reported.Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785").ToArray();
        // The generator writes no code after an error, and then the support code cannot compile.
        if (errors.Length == 0) errors = [.. output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)];
        string Field(string name, string type = "NativeABIText") => (string?)output.GetTypeByMetadataName("Rowles.NativeABI.Runtime." + type)?
            .GetMembers(name).OfType<IFieldSymbol>().SingleOrDefault()?.ConstantValue ?? "";
        return new(Field("Header"), Field("Lock"), Field("Manifest"), Field("Skipped"), Field("Report"), Field("ContractHash", "NativeHooks"),
            [.. errors.Select(d => d.Id + " " + d.GetMessage()).Order(StringComparer.Ordinal)], output);
    }
}
