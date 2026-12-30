using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

/// <summary>The C types do not say everything about a value, so the lock and the header say the rest.</summary>
public sealed class ResultTests
{
    private static string Method(string signature) =>
        "[NativeHandle(\"test_rake\")] public class Rake {} [NativeHandle(\"test_spade\")] public class Spade {} public enum Season { Spring }\n" +
        $"public static class Api {{ [NativeExport(\"test_run\")] public static {signature} => default!; }}";

    [Theory]
    [InlineData("string Run()", "byte[] Run()")]
    [InlineData("byte[] Run()", "ReadOnlyMemory<sbyte> Run()")]
    [InlineData("(string Name, int Size) Run()", "(byte[] Name, int Size) Run()")]
    [InlineData("(string Name, int Size) Run()", "(string? Name, int Size) Run()")]
    [InlineData("string[] Run()", "int[] Run()")]
    [InlineData("string[] Run()", "string?[] Run()")]
    [InlineData("Spade[] Run()", "Rake[] Run()")]
    [InlineData("char[] Run()", "ushort[] Run()")]
    [InlineData("char Run()", "ushort Run()")]
    [InlineData("char? Run()", "ushort? Run()")]
    [InlineData("int Run(char letter)", "int Run(ushort letter)")]
    [InlineData("int Run(string[] names)", "int Run(string?[] names)")]
    public void ADifferentMeaningIsADifferentContract(string before, string after)
    {
        foreach (var (first, second) in new[] { (before, after), (after, before) })
            Generate(Method(second), Generate(Method(first)).Lock, "NABI004");
    }

    [Theory]
    [InlineData("string Run()", "required result, result text")]
    [InlineData("byte[]? Run()", "nullable result, result bytes")]
    [InlineData("(string? Name, byte[] Picture) Run()", "nullable name text, required picture bytes")]
    [InlineData("ReadOnlyMemory<float> Run()", "result bytes of float")]
    [InlineData("System.Collections.Generic.List<string?> Run()", "required result, result list of optional text")]
    [InlineData("Season[] Run()", "required result, result list of test_season")]
    [InlineData("Rake?[]? Run()", "nullable result, result list of optional test_rake")]
    [InlineData("char Run(char letter)", "letter=UTF-16 unit, result UTF-16 unit")]
    [InlineData("int Run(System.Collections.Generic.IEnumerable<string?> names)", "names=required, names items=optional")]
    public void TheHeaderSaysWhatAResultHolds(string signature, string meaning)
    {
        var library = Generate(Method(signature));
        Assert.Contains("/* " + meaning + " */\nTEST_API int32_t test_run(", library.Header);
        Assert.Contains(" | " + meaning + "\n", library.Lock);
    }

    /// <summary>A missing item is not the same as an empty one, and neither is a missing list.</summary>
    [Fact]
    public void MissingAndEmptyStayApart()
    {
        const string api = """
            [NativeHandle("test_rake")] internal class Rake { public int Teeth => 9; }
            internal static unsafe class Probe {
                private static string Join(string?[]? names) => names == null ? "none" : string.Join(",", System.Linq.Enumerable.Select(names, name => name == null ? "null" : $"'{name}'"));
                public static string Seen = "";
                [NativeExport("test_optional")] internal static string? Optional(string?[]? names) { Seen = Join(names); return names == null ? null : ""; }
                [NativeExport("test_required")] internal static void Required(string[] names) => Seen = Join(names);
                [NativeExport("test_rakes")] internal static void Rakes(Rake?[] rakes) => Seen = string.Join(",", System.Linq.Enumerable.Select(rakes, rake => rake?.Teeth.ToString() ?? "null"));

                public static string Run() {
                    delegate* unmanaged[Cdecl]<Rowles.NativeABI.Runtime.NativeString*, nuint, Rowles.NativeABI.Runtime.NativeBuffer*, nint*, int> optional = &Rowles.NativeABI.Runtime.NativeExports.test_optional;
                    delegate* unmanaged[Cdecl]<Rowles.NativeABI.Runtime.NativeString*, nuint, nint*, int> required = &Rowles.NativeABI.Runtime.NativeExports.test_required;
                    delegate* unmanaged[Cdecl]<nint*, nuint, nint*, int> rakes = &Rowles.NativeABI.Runtime.NativeExports.test_rakes;
                    byte letter = (byte)'x';
                    var names = stackalloc Rowles.NativeABI.Runtime.NativeString[] { new(null, 0), new(&letter, 0), new(&letter, 1) };
                    var text = "";
                    void Add(int status) { text += $"{status} {Seen}; "; Seen = ""; }
                    Rowles.NativeABI.Runtime.NativeBuffer buffer;
                    Add(optional(null, 0, &buffer, null)); text += $"{buffer.Data == null} {buffer.Len}; ";
                    Add(optional(names, 0, &buffer, null)); text += $"{buffer.Data == null} {buffer.Len}; ";
                    buffer.Free();
                    Add(optional(names, 3, &buffer, null)); buffer.Free();
                    Add(required(null, 0, null));
                    Add(required(names + 1, 2, null));
                    Add(required(names, 3, null));
                    nint rake = Rowles.NativeABI.Runtime.NativeHandles.Add(new Rake(), true);
                    var handles = stackalloc nint[] { rake, 0 };
                    Add(rakes(handles, 2, null));
                    Rowles.NativeABI.Runtime.NativeCommon.Free(rake);
                    Add(rakes(handles, 2, null));
                    return text;
                }
            }
            """;
        Assert.Equal("0 none; True 0; 0 ; False 0; 0 null,'','x'; 0 ; 0 '','x'; 1 ; 0 9,null; 2 ; ",
            Load(Generate(api)).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null));
    }

    /// <summary>Changing one of these alone must be found in a frozen API too.</summary>
    [Fact]
    public void AFrozenApiRefusesAnotherKindOfBuffer()
    {
        string manifest = Candidate(Generate(Method("string Run()")), "--all");
        Generate(Method("byte[] Run()"), manifest, "NABI001", frozen: true);
        Assert.Contains(Tool.ManifestFile.Compare(manifest, Candidate(Generate(Method("byte[] Run()")), "--all")), change => change.Category == "breaking" && change.Symbol == "test_run");
    }
}
