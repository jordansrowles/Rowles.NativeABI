using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rowles.NativeABI.Tests.Infrastructure;
using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

public sealed class NamingTests
{
    private const string Seasons = """
        [assembly: NativeProject(typeof(Api), "test_api")]
        namespace A { public enum Season { Summer = 1 } }
        namespace B.Common { public enum Season { Spring = 2 } }
        namespace C.Common { public enum Season { Autumn = 3 } }
        """;

    /// <summary>Each argument must reach the method as the constant of its own enum, whatever the order.</summary>
    [Theory]
    [InlineData("A.Season", "B.Common.Season", "C.Common.Season")]
    [InlineData("C.Common.Season", "B.Common.Season", "A.Season")]
    [InlineData("B.Common.Season", "C.Common.Season", "A.Season")]
    [InlineData("C.Common.Season", "A.Season", "B.Common.Season")]
    public void EnumsWithOneNameKeepTheirOwnValues(string first, string second, string third)
    {
        var library = Generate(Seasons + $$"""
            public static class Api { public static int Join({{first}} a, {{second}} b, {{third}} c) => (int)a * 100 + (int)b * 10 + (int)c; }
            internal static unsafe class Probe {
                public static string Run(int a, int b, int c) {
                    int joined = -1;
                    delegate* unmanaged[Cdecl]<int, int, int, int*, nint*, int> call = &Rowles.NativeABI.Runtime.NativeExports.test_api_join;
                    return call(a, b, c, &joined, null) + " " + joined;
                }
            }
            """);
        var values = new Dictionary<string, int> { ["A.Season"] = 1, ["B.Common.Season"] = 2, ["C.Common.Season"] = 3 };
        int a = values[first], b = values[second], c = values[third];
        var run = Load(library).GetType("Probe")!.GetMethod("Run")!;
        Assert.Equal($"0 {a}{b}{c}", run.Invoke(null, [a, b, c]));
        Assert.Equal("1 -1", run.Invoke(null, [b, a, c]));
        foreach (string constant in new[] { "_SUMMER ", "_SPRING ", "_AUTUMN " })
            Assert.Contains(constant, library.Header);
    }

    [Fact]
    public void EnumsWithOneNameWorkInArraysCallbacksAndResults()
    {
        var library = Generate(Seasons + """
            public static class Api {
                public static A.Season[] All(B.Common.Season[] springs) => [A.Season.Summer];
                public static C.Common.Season? Next() => C.Common.Season.Autumn;
                public static void Visit([NativeSynchronous] Action<C.Common.Season, B.Common.Season> visit) => visit(C.Common.Season.Autumn, B.Common.Season.Spring);
            }
            """);
        var enums = library.Lock.Split('\n').Where(line => line.Contains("Season\tenum ", StringComparison.Ordinal)).Select(line => line.Split('\t')).ToArray();
        Assert.Equal(["enum int32_t AUTUMN=3", "enum int32_t SPRING=2", "enum int32_t SUMMER=1"], enums.Select(row => row[2]).Order(StringComparer.Ordinal));
        Assert.Equal(3, enums.Select(row => row[0]).Distinct().Count());
        foreach (string[] row in enums)
            Assert.Contains($"To_{row[0]}(global::{row[1][2..]} value)", library.Source);
    }

    /// <summary>Every C API has an error, a buffer and so on. A library can use those words too.</summary>
    [Fact]
    public void TypesOfALibraryDoNotTakeTheNamesThatEveryApiHas()
    {
        var library = Generate("""
            [assembly: NativeProjectAssembly(typeof(Parks.Error))]
            [NativeHandle("test_gate")] internal sealed class NativeGate { }
            namespace Parks {
                public class Error { public int Status => 1; }
                public class Buffer { }
                public class Cancel { }
                public class List { public int Count => 1; }
                public class Object { }
                public class Status { }
                public class Gate { }
            }
            """);
        foreach (string name in new[] { "error", "buffer", "cancel", "list", "object", "status", "gate" })
            Assert.Contains($"typedef struct test_parks_{name} test_parks_{name};", library.Header);
        Assert.Contains("test_parks_error_get_status(", library.Header);
        ClientCompiler.Check(library.Header);
    }

    /// <summary>A new enum that comes first must not take the name of one that programs already use.</summary>
    [Fact]
    public void LockedEnumsKeepTheirNames()
    {
        const string before = "public static class Api { public static int Read(C.Common.Season season) => (int)season; }";
        var first = Generate(Seasons + before);
        Assert.Contains("test_api_read(test_season season", first.Header);
        string after = Seasons + before.Replace("public static int Read", "public static int First(A.Season season, B.Common.Season other) => 0; public static int Read");
        var second = Generate(after, first.Lock);
        Assert.Contains("test_api_read(test_season season", second.Header);
        Assert.Contains("test_api_first(test_a_season season, test_common_season other", second.Header);
        Assert.Equal(second.Lock, Generate(after, second.Lock).Lock);
    }

    [Fact]
    public void AnEnumWithoutAFreeNameIsReported()
    {
        const string api = """
            namespace A { public enum Season { Summer } }
            public enum Season { Spring }
            public static class Api {
                [NativeExport("test_a")] public static void One(A.Season season) {}
                [NativeExport("test_b")] public static void Two(Season season) {}
            }
            """;
        var failed = Generate(api, expected: "NABI001");
        Assert.Contains(failed.Diagnostics, d => d.GetMessage() == "'test_b' cannot be exported: another type has the C name of the enum Season");
    }

    /// <summary>A method that is left out must not leave the types of its first parameters behind.</summary>
    [Fact]
    public void AMethodThatIsLeftOutChangesNothing()
    {
        const string api = """
            [assembly: NativeProjectAssembly(typeof(Garden))]
            namespace Other { public enum Colour { Blue } }
            public enum Colour { Red }
            public class Rake { }
            public class Garden { MORE public int Beds(Other.Colour colour) => 4; }
            """;
        var without = Generate(api.Replace("MORE", ""));
        var with = Generate(api.Replace("MORE", "public int Area(Colour colour, Rake rake, Guid id, decimal size) => 0;"));
        Assert.Equal(without.Header, with.Header);
        Assert.Equal(without.Lock, with.Lock);
    }

    [Fact]
    public void EveryMemberThatIsLeftOutHasAReason()
    {
        const string api = """
            [assembly: NativeProjectAssembly(typeof(One.Park))]
            namespace One { public class Park { public void Feed(int count) {} public void Feed(short count) {} public void feed(int count) {} public void FEED(int count) {} public void _feed(int count) {} } }
            namespace Two.One { public class Park { public int Beds => 1; } }
            namespace Three.One { public class Park { public int Beds => 1; } }
            """;
        var library = Generate(api);
        // The third type takes a longer name instead of going missing.
        Assert.Contains("test_one_park_get_beds(", library.Header);
        Assert.Contains("test_two_one_park_get_beds(", library.Header);
        string skipped = Text(library, "Skipped");
        int exported = library.Lock.Split('\n').Count(line => line.Contains("\tglobal::", StringComparison.Ordinal));
        int omitted = skipped.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.Contains($"projected {exported} of {exported + omitted} functions", Text(library, "Report"));
        Assert.Equal(1, omitted);
        Assert.All(skipped.Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.Contains("\tname clash with test_park_feed", line));
    }

    private const string Everything = """
        using System;
        using System.Collections.Generic;
        namespace Parks;
        public interface IPlot { int Size { get; } }
        public interface IPlots : IReadOnlyCollection<IPlot> { int Width { get; } }
        public interface IMade<T> where T : IMade<T> { static abstract T Make(); }
        public interface IKind { static abstract int Kind { get; } }
        public class Box<T> { public T Item => default!; }
        public struct Spot { public int X; }
        public ref struct Path { }
        public sealed class OldAttribute : Attribute { }
        [Obsolete] public class Bandstand { }
        public enum Colour { Red }
        public delegate void Visit(int post);
        public class ParkException : Exception { public int Code => 1; }
        public record Leaf(int Length) { public int Width => 1; }
        public readonly struct Pair { public Pair() { } public Pair(int a) { } public int A => 1; }
        public abstract class Plant { public Plant() { } public virtual int Height => 1; }
        public class Tree : Plant { public override int Height => 2; }
        public class Garden : IDisposable {
            public const int Most = 5;
            public const decimal Rate = 5;
            public const double Nowhere = double.NaN;
            public int Count;
            public Garden() { }
            public Garden(Garden other) { }
            public event Action? Opened { add { } remove { } }
            public int this[int bed] => bed;
            public int Beds { get; init; }
            public static int Total { get; set; }
            public int Roses { get; set; }
            public static Garden operator +(Garden left, Garden right) => left;
            public static Garden operator ++(Garden garden) => garden;
            public static explicit operator int(Garden garden) => 1;
            [Obsolete] public void Burn() { }
            [System.Diagnostics.CodeAnalysis.Experimental("PARK1")] public void Freeze() { }
            public override string ToString() => "";
            public string ToString(string format) => format;
            public void Deconstruct(out int beds) => beds = 1;
            public void Dispose() { }
            public void Dispose(int minutes) { }
            public decimal Price() => 1;
            internal int Hidden => 1;
        }
        """;

    /// <summary>Somebody who misses a member can find it in the report.</summary>
    [Fact]
    public void TheReportNamesEverythingThatIsLeftOut()
    {
        const string contract = "using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"test\")] [assembly: NativeProjectAssembly(typeof(Parks.Garden))] [assembly: NativeContract(\"test_garden_op_addition\", Owns = true)]";
        var output = Styles.TwoStyles.Inside(Everything, contract);
        Assert.Empty(output.Errors);
        string[] expected =
        [
            "Bandstand obsolete type", "Box<T> generic type", "IMade<T> generic type", "IKind interface with static abstract members", "OldAttribute attribute", "Path ref struct", "Spot writable struct",
            "Garden|E:Parks.Garden.Opened event", "Garden|F:Parks.Garden.Rate type outside the ABI: decimal", "Garden|F:Parks.Garden.Nowhere constant that C cannot write",
            "Garden|M:Parks.Garden.Burn obsolete", "Garden|M:Parks.Garden.Freeze experimental", "Garden|M:Parks.Garden.Price type outside the ABI: decimal",
            "Garden|M:Parks.Garden.op_Increment(Parks.Garden) operator", "Garden|M:Parks.Garden.set_Beds(System.Int32) init-only setter",
            "IPlots members of System.Collections.Generic.IEnumerable<Parks.IPlot>", "IPlots members of System.Collections.Generic.IReadOnlyCollection<Parks.IPlot>", "IPlots members of System.Collections.IEnumerable",
            "Leaf|M:Parks.Leaf.set_Length(System.Int32) init-only setter", "ParkException members of System.Exception", "Plant|M:Parks.Plant.#ctor constructor of an abstract class",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), output.Skipped.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(row => row.Replace("global::Parks.", "").Replace('\t', ' ')).Order(StringComparer.Ordinal));
        // Every member is either exported or in the list.
        int exported = output.Lock.Split('\n').Count(line => line.Contains("\tglobal::", StringComparison.Ordinal));
        Assert.Contains($"projected {exported} of {exported + output.Skipped.Split('\n').Count(row => row.Contains('|'))} functions", output.Report);
        output.AssertSame(Styles.TwoStyles.Outside(Everything, contract, reference: false));
        output.AssertSame(Styles.TwoStyles.Outside(Everything, contract, reference: true));
    }

    [Theory]
    [InlineData("Opened", "event")]
    [InlineData("Burn", "obsolete")]
    [InlineData("op_Increment", "operator")]
    [InlineData("Nothing", "no public member selected")]
    public void AskingForAMemberThatCannotCrossSaysWhy(string member, string reason)
    {
        var output = Styles.TwoStyles.Inside(Everything, $"using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"test\")] [assembly: NativeProject(typeof(Parks.Garden), \"test_garden\", Only = [\"Roses\", \"{member}\"])]");
        Assert.Contains(output.Errors, error => error.Contains(member, StringComparison.Ordinal) && error.Contains(reason, StringComparison.Ordinal));
    }

    /// <summary>C compiles a constant into the program, so a new value is a change to the API like any other.</summary>
    [Theory]
    [InlineData("int Most = 5", "int Most = 6")]
    [InlineData("int Most = 5", "long Most = 5")]
    [InlineData("string Most = \"5\"", "string Most = \"five\"")]
    public void ANewValueForAConstantIsNoticed(string before, string after)
    {
        string Api(string constant) => "[assembly: NativeProject(typeof(Garden), \"test_garden\")] public static class Garden { public const " + constant + "; }";
        var library = Generate(Api(before));
        Generate(Api(before), library.Lock);
        Generate(Api(after), library.Lock, "NABI004");
    }

    /// <summary>Every C compiler must read the same text, without a warning.</summary>
    [Fact]
    public void ConstantTextIsEscaped()
    {
        var library = Generate("[assembly: NativeProject(typeof(Garden), \"test_garden\")] public static class Garden { public const string Sign = \"\\\"Tea\\\"??/ \\\\ \\u00a35\\n9 a1\"; }");
        Assert.Contains("""#define TEST_GARDEN_SIGN "\"Tea\"\?\?/ \\ \302\243" "5\012" "9 a1" """.TrimEnd(), library.Header);
        ClientCompiler.Check(library.Header);
    }

    [Theory]
    [InlineData("double.PositiveInfinity", "double", "constant that C cannot write")]
    [InlineData("(Diet)7", "Diet", "constant that C cannot write")]
    [InlineData("null", "string?", "constant without a value")]
    [InlineData("\"a\\0b\"", "string", "zero byte")]
    [InlineData("5", "decimal", "type outside the ABI")]
    public void ConstantsWithoutACFormAreLeftOut(string value, string type, string reason)
    {
        var library = Generate("[assembly: NativeProject(typeof(Garden), \"test_garden\")] public enum Diet { Plants } public static class Garden { public const " + type + " Best = " + value + "; public const int Most = 5; }");
        Assert.DoesNotContain("BEST", library.Header);
        Assert.Contains("#define TEST_GARDEN_MOST 5\n", library.Header);
        Assert.Contains(reason, Text(library, "Skipped"));
        ClientCompiler.Check(library.Header);
    }

    /// <summary>The members of an enum are macros too, and those cannot go away.</summary>
    [Fact]
    public void AConstantAndAnEnumMemberCanWantTheSameName()
    {
        var library = Generate("""
            [assembly: NativeProjectAssembly(typeof(Garden))]
            public enum GardenSoil { Clay, Sand }
            public class Garden { public const int SoilClay = 5; public const int Rows = 2; public int ROWS() => 1; public GardenSoil Soil => GardenSoil.Sand; }
            """);
        Assert.Equal("global::Garden|F:Garden.SoilClay\tname clash with TEST_GARDEN_SOIL_CLAY\n", Text(library, "Skipped"));
        Assert.Contains("#define TEST_GARDEN_ROWS 2\n", library.Header);
        ClientCompiler.Check(library.Header);
    }

    /// <summary>The names that the guide promises for each kind of member.</summary>
    [Fact]
    public void MembersGetTheNamesInTheGuide()
    {
        string guide = File.ReadAllText(Path.Combine(Repository.Root, "docs", "guide.md")).ReplaceLineEndings("\n");
        guide = guide[guide.IndexOf("\n## What each member becomes\n", StringComparison.Ordinal)..guide.IndexOf("\n## Inside or outside the library\n", StringComparison.Ordinal)];
        var library = Generate("""
            [assembly: NativeProject(typeof(Garden), "test_garden", Async = true)]
            public class Garden {
                public const int MostBeds = 12;
                public int Benches;
                public Garden(int opened) { }
                public Garden(Garden other) { }
                public void Water() { }
                public void Water(int litres) { }
                public int this[int row] { get => row; set { } }
                public static Garden operator +(Garden garden, int benches) => garden;
                public static explicit operator int(Garden garden) => 1;
                public static explicit operator Garden(int opened) => new(opened);
                public override string ToString() => "";
                public System.Threading.Tasks.Task PlantAsync() => null!;
            }
            """);
        string[] names = [.. System.Text.RegularExpressions.Regex.Matches(guide, "`(park_garden_\\w+)`").Select(match => match.Groups[1].Value.Replace("park_", "test_"))];
        Assert.InRange(names.Length, 14, 30);
        Assert.All(names, name => Assert.Contains($"int32_t {name}(", library.Header));
        Assert.Contains(guide.Split('`').Single(code => code.StartsWith("#define", StringComparison.Ordinal)).Replace("PARK_", "TEST_") + "\n", library.Header);
    }

    /// <summary>Every header has macros of its own, and an enum that only a constant uses brings more.</summary>
    [Fact]
    public void ConstantsDoNotTakeTheMacrosThatEveryHeaderHas()
    {
        var library = Generate("""
            [assembly: NativeProject(typeof(Garden), "test")]
            public enum Soil { Clay, Sand }
            public static class Garden { public const int Api = 1, Nts = 2, Assert = 3, NativeH = 4, SoilSand = 5, Size = 6, StatusOk = 7, StatusLate = 8; public const Soil Usual = Soil.Clay; }
            """);
        ClientCompiler.Check(library.Header);
        Assert.Contains("#define TEST_SIZE 6\n", library.Header);
        Assert.Contains("#define TEST_USUAL TEST_SOIL_CLAY\n", library.Header);
        Assert.Equal(7, Text(library, "Skipped").Split('\n').Count(row => row.Contains("name clash with TEST_", StringComparison.Ordinal)));
    }

    /// <summary>C has one set of names for types and functions, and here the method is what brings the enum along.</summary>
    [Fact]
    public void AnEnumAndAMethodCanWantTheSameName()
    {
        const string api = """
            [assembly: NativeProjectAssembly(typeof(Parks.Path))]
            namespace Parks {
                public enum PathOp { Join, Split }
                public class Path { public int Op(PathOp op) => (int)op; public int Undo(PathOp op) => (int)op; }
            }
            """;
        var library = Generate(api);
        Assert.Contains("int32_t test_path_op(test_path* self, test_parks_path_op op,", library.Header);
        ClientCompiler.Check(library.Header);
        Assert.Equal(library.Header, Generate(api, library.Lock).Header);
    }

    /// <summary>The compiler puts the members of an extension block in the class, and makes a hidden type beside them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExtensionBlocksAreNotTypes(bool inside)
    {
        const string library = """
            namespace Parks;
            public class Pond { public int Depth => 1; }
            public static class PondExtras { extension(Pond pond) { public int Twice(int extra) => pond.Depth * 2 + extra; } }
            """;
        const string contract = "using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"test\")] [assembly: NativeProjectAssembly(typeof(Parks.Pond))]";
        var output = inside ? Styles.TwoStyles.Inside(library, contract) : Styles.TwoStyles.Outside(library, contract, reference: false);
        Assert.Empty(output.Errors);
        Assert.Equal("", output.Skipped);
        Assert.Contains("test_pond_extras_twice(test_pond* pond, int32_t extra,", output.Header);
    }

    /// <summary>C# cannot say which of the two it means, so neither can the generated code.</summary>
    [Fact]
    public void TypesThatTwoLibrariesHaveAreLeftOut()
    {
        const string twice = "namespace Parks { public static class Extras { public static int Twice(int count) => count * 2; } public class Pond { public int Depth => 1; } }";
        var other = CSharpCompilation.Create("Other", [CSharpSyntaxTree.ParseText("namespace Parks { public static class Extras { } }", cancellationToken: TestContext.Current.CancellationToken)], Styles.TwoStyles.Framework, new(OutputKind.DynamicallyLinkedLibrary)).ToMetadataReference();
        var output = Styles.TwoStyles.Outside(twice, "using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"test\")] [assembly: NativeProjectAssembly(typeof(Parks.Pond))]", reference: false, extra: other);
        Assert.Empty(output.Errors);
        Assert.Contains("test_pond_get_depth(", output.Header);
        Assert.Equal("global::Parks.Extras\ttype that another library has too\n", output.Skipped);
    }

    /// <summary>An adapter takes the place of a member, so nothing is missing.</summary>
    [Fact]
    public void MembersWithAnAdapterAreNotLeftOut()
    {
        const string contract = """
            using Rowles.NativeABI.Attributes;
            [assembly: NativeLibrary("test")] [assembly: NativeProjectAssembly(typeof(Parks.Garden))]
            [assembly: NativeProject(typeof(Parks.Box<int>), "test_box_int")]
            [assembly: NativeContract("test_garden_op_addition", Owns = true)]
            internal static class Adapters { [NativeExport("test_garden_price", Replaces = "Parks.Garden.Price")] internal static double Price(Parks.Garden garden) => 1; }
            """;
        var output = Styles.TwoStyles.Inside(Everything, contract);
        Assert.Empty(output.Errors);
        Assert.DoesNotContain("Price", output.Skipped);
        Assert.DoesNotContain("Box", output.Skipped);
    }

    /// <summary>Any legal C# name must work as a parameter, a result and a field in C and C++.</summary>
    [Fact]
    public void AwkwardNamesCompileInCAndCpp()
    {
        // Types, keywords and macros of C and C++, words that some platforms define, and words that the generated code uses.
        string[] names = ["int32T", "sizeT", "uintptrT", "wcharT", "ptrdiffT", "maxAlignT", "concept", "requires", "co_await", "co_yield", "consteval", "constinit",
            "char8_t", "delete", "register", "restrict", "typeof_", "asm", "errno", "assert", "stdin", "stdout", "linux", "unix", "small", "near", "far", "hyper",
            "@interface", "pascal", "cdecl", "complex", "noreturn", "@bool", "@true", "NULL", "EOF", "nullptr", "self", "handle", "error", "result", "mark", "exception",
            "testStatus", "testError", "test_free", "testObject", "returned", "receiver", "closed", "größe", "naïve", "_", "__", "len", "count"];
        var code = new System.Text.StringBuilder("""
            [assembly: NativeProject(typeof(Api), "test_api")]
            public sealed class Api {
            """);
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            code.Append($"public int Take{i}(int {name}, nuint after, string text) => {name};\n");
            code.Append($"public string Read{i}(string {name}, int[] after) => {name};\n");
            code.Append($"public static void Store{i}(out long {name}) => {name} = 1;\n");
            code.Append($"public (int {name}, string Other) Both{i}(int[] {name}) => (1, \"\");\n");
        }
        for (int i = 0; i < names.Length; i++)
            if (names[i].Trim('_').Length != 0)
                code.Append($"[NativeExport(\"test_use{i}\")] internal static void Use{i}(in Fields{i} fields) {{}}\n[NativeStruct(\"test_fields{i}\")] internal struct Fields{i} {{ public uint {names[i]}; public int Next; }}\n");
        var library = Generate(code.Append('}').ToString());
        Assert.Equal("", Text(library, "Skipped"));
        ClientCompiler.Check(library.Header);
    }

    /// <summary>One C# parameter can become two in C, and C names have no capital letters, so different names can meet.</summary>
    [Theory]
    [InlineData("string name, int nameLen", "const char* name, size_t name_len, int32_t name_len_2")]
    [InlineData("int[] items, int itemsCount", "const int32_t* items, size_t items_count, int32_t items_count_2")]
    [InlineData("int nameLen, string name", "int32_t name_len, const char* name_2, size_t name_2_len")]
    [InlineData("int Value, int value", "int32_t value, int32_t value_2")]
    [InlineData("int vCount, ref int count", "int32_t v_count, int32_t* count")]
    [InlineData("TimeSpan wait, long waitUs", "int64_t wait_us, int64_t wait_us_2")]
    [InlineData("int error, int error_", "int32_t error_, int32_t error_2")]
    [InlineData("[NativeSynchronous] Action<int> visit, nint visitContext", "void (*visit)(void*, int32_t), void* visit_context, void* visit_context_2")]
    public void ParametersThatMeetInCGetTheirOwnNames(string parameters, string expected)
    {
        var library = Generate("[assembly: NativeProject(typeof(Api), \"test_api\")] public static class Api { public static int Run(" + parameters + ") => 4; }");
        Assert.Contains($"test_api_run({expected}, int32_t* result, test_error** error)", library.Header);
        ClientCompiler.Check(library.Header);
    }

    [Fact]
    public void TupleItemsThatMeetInCGetTheirOwnNames()
    {
        var library = Generate("""
            [assembly: NativeProject(typeof(Api), "test_api")]
            public static class Api { public static (int? Size, bool HasSize, TimeSpan Wait, long WaitUs) Run(int size) => (size, true, default, 2); }
            """);
        Assert.Contains("test_api_run(int32_t size, int32_t* result_size, bool* has_result_size, bool* has_size, int64_t* wait_us, int64_t* wait_us_2, test_error** error)", library.Header);
        ClientCompiler.Check(library.Header);
    }

    /// <summary>A program can use two libraries.</summary>
    [Fact]
    public void HeadersCanBeIncludedTogether()
    {
        string first = Generate(Api).Header, second = first.Replace("test_", "other_", StringComparison.Ordinal).Replace("TEST_", "OTHER_", StringComparison.Ordinal);
        ClientCompiler.Check(first + second, second + first, first + first);
    }
}
