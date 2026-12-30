using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rowles.NativeABI.Generator.Model;

namespace Rowles.NativeABI.Generator;

public sealed partial class NativeABIGenerator
{
    private static NativeFunction[] _functions;

    static partial void Inspect(IEnumerable<NativeFunction> functions) => _functions = functions.ToArray();

    private static string Python(NativeValue value)
    {
        string type = value.Kind switch
        {
            NativeKind.Int32 => "c.c_int32",
            NativeKind.Handle => "c.c_void_p",
            NativeKind.Utf8Buffer => "Buffer",
            _ => throw new NotSupportedException()
        };
        for (int i = value.Kind == NativeKind.Handle ? 1 : 0; i < value.Pointers; i++) type = "c.POINTER(" + type + ")";
        return type;
    }

    public static void Main(string[] args)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path));
        var sources = new[] { "src/Rowles.NativeABI/Attributes", "src/Rowles.NativeABI/Runtime", "examples/LineIndex" }
            .SelectMany(dir => Directory.GetFiles(dir, "*.cs")).Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)))
            .Append(CSharpSyntaxTree.ParseText("global using System; global using System.IO; global using System.Threading; global using System.Collections.Generic; global using System.Linq;"));
        var compilation = CSharpCompilation.Create("lines", sources, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create(new NativeABIGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        foreach (var error in diagnostics.Concat(output.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785"))
            throw new InvalidDataException(error.ToString());
        foreach (string name in args)
        {
            var function = _functions.Single(f => f.Symbol == name);
            Console.WriteLine($"# {function.Prototype()}");
            Console.WriteLine($"lib.{name}.restype = {Python(function.Status)}");
            Console.WriteLine($"lib.{name}.argtypes = [{string.Join(", ", function.Arguments.Select(p => Python(p.Value)))}]");
            foreach (var (argument, value) in function.Arguments.Where(p => p.Value.Release != null))
                Console.WriteLine($"{name}_{argument}_release = lib.{value.Release}");
        }
    }
}
