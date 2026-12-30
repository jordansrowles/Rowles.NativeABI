using Rowles.NativeABI.Tests.Styles;
using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

public sealed class FeatureTests
{
    [Fact]
    public void OnlyLimitsBothStylesAndFrozenReplayKeepsTheSelection()
    {
        const string source = """
            public class Api {
                public void Run() {}
                public void Run(int n) {}
                public void Other() {}
                public void Send(Stream stream) {}
            }
            """;
        const string contract = """
            using Rowles.NativeABI.Attributes;
            [assembly: NativeLibrary("test")]
            [assembly: NativeProjectAssembly(typeof(Api))]
            [assembly: NativeProject(typeof(Api), "test_api", Only = ["Run", "Send"])]
            [assembly: NativeProject(typeof(Stream), "test_stream", Only = [])]
            """;
        var inside = TwoStyles.Inside(source, contract);
        Assert.Empty(inside.Errors);
        inside.AssertSame(TwoStyles.Outside(source, contract, reference: true));
        Assert.Equal(2, inside.Header.Split("test_api_run").Length - 1);
        Assert.DoesNotContain("test_api_other", inside.Header);
        Assert.DoesNotContain("test_stream_read", inside.Header);
        Assert.Contains("test_stream* stream", inside.Header);
        Assert.Contains(TwoStyles.Inside(source, contract.Replace("Only = []", "Only = [\"Missing\"]")).Errors, e => e.Contains("Missing"));
        var frozen = TwoStyles.Inside(source, contract, baseline: inside.Manifest, frozen: true);
        Assert.Empty(frozen.Errors);
        Assert.Equal(inside.Manifest, frozen.Manifest);
    }

    [Fact]
    public void AssemblySettingsStayWithTheirOwnTypes()
    {
        const string source = """
            namespace North { public class Pond { public Task Fill() => Task.CompletedTask; } }
            namespace Hidden { public class Water {} }
            """;
        const string contract = """
            using Rowles.NativeABI.Attributes;
            [assembly: NativeLibrary("test")]
            [assembly: NativeProjectAssembly(typeof(North.Pond), Async = true, Except = ["Hidden"])]
            [assembly: NativeProjectAssembly(typeof(South.Pond), SkipUndecided = true)]
            namespace South { public class Pond { public Task Fill() => Task.CompletedTask; } }
            namespace Local { public class Water {} }
            """;
        var both = TwoStyles.Outside(source, contract, reference: true);
        Assert.Empty(both.Errors);
        Assert.Contains("test_pond_fill_start(", both.Header);
        Assert.Contains("test_south_pond_new(", both.Header);
        Assert.DoesNotContain("test_south_pond_fill", both.Header);
        Assert.DoesNotContain("Hidden.Water", both.Lock);
        Assert.Contains("Local.Water", both.Lock);
    }

    [Fact]
    public void MissingStreamHasOneSuggestionForBothDirections()
    {
        var library = Generate("""
            [assembly: NativeProjectAssembly(typeof(Api))]
            public static class Api {
                public static System.IO.Stream Open() => new System.IO.MemoryStream();
                public static void Send(System.IO.Stream? stream) {}
            }
            """);
        var report = Text(library, "Report");
        Assert.Contains("NativeProject(typeof(global::System.IO.Stream)", report);
        Assert.Contains("test_api_open result (decide Owns)", report);
        Assert.Contains("test_api_send optional stream", report);
        Assert.DoesNotContain("test_stream", library.Header);
    }

    [Fact]
    public void FrameworkOverloadsCanBeSelectedByDocumentationId()
    {
        var library = Generate("""
            [assembly: NativeProject(typeof(System.Text.StringBuilder), "test_builder",
                Only = ["M:System.Text.StringBuilder.#ctor", "M:System.Text.StringBuilder.Append(System.String)", "M:System.Text.StringBuilder.ToString"])]
            [assembly: NativeContract("test_builder_append", Owns = false)]
            """);
        Assert.Contains("test_builder_new(", library.Header);
        Assert.Contains("test_builder_append(test_builder* self, const char*", library.Header);
        Assert.Contains("test_builder_to_string(", library.Header);
        Assert.DoesNotContain("test_builder_append_with", library.Header);
    }

    [Fact]
    public void FrameworkPropertiesRequireExplicitSelection()
    {
        var library = Generate("""
            [assembly: NativeProject(typeof(Exception), "test_exception", Only = ["Message"])]
            """);
        Assert.Contains("test_exception_get_message(", library.Header);
        Assert.DoesNotContain("test_exception_get_stack_trace", library.Header);
    }

    [Fact]
    public void OnlyByteVectorsBecomeBuffers()
    {
        const string source = """
            [assembly: NativeProjectAssembly(typeof(Api))]
            public static class Api {
                public static byte[] Bytes() => [];
                public static byte[,] Grid() => new byte[1,1];
                public static void Cube(out byte[,,] cube) => cube = new byte[1,1,1];
                public static (int Id, byte[,] Grid) Pair() => (1, Grid());
                public static byte[][] Rows() => [];
            }
            """;
        var result = Generate(source);
        Assert.Contains("test_api_bytes(test_buffer*", result.Header);
        var skipped = Text(result, "Skipped");
        foreach (string member in new[] { "Grid", "Cube", "Pair", "Rows" }) Assert.Contains("Api." + member, skipped);
        Assert.Equal(3, skipped.Split("one-dimensional array").Length - 1);
        Generate("[assembly: NativeProject(typeof(Api), \"test_api\", Only = [\"Grid\"])]" + source, expected: "NABI001");
    }

    [Theory]
    [InlineData("object", "")]
    [InlineData("Base", ", IDisposable")]
    [InlineData("IGate", "")]
    public void OperationChecksTheActualObjectBeforeCallingUserCode(string parameter, string extra)
    {
        var library = Generate($$"""
            [assembly: NativeProject(typeof(Gate), "test_gate", ClosedBy = "test_gate_close")]
            [assembly: NativeProject(typeof(Base), "test_base")]
            [assembly: NativeProject(typeof(IGate), "test_interface")]
            public interface IGate {}
            public class Base {}
            public class Gate : Base, IGate{{extra}} {
                public void Close() {}
                public void Dispose() {}
            }
            internal static unsafe class Probe {
                static int calls;
                [NativeExport("test_check", Async = true)]
                public static System.Threading.Tasks.Task Check({{parameter}} gate) {
                    calls++;
                    return System.Threading.Tasks.Task.CompletedTask;
                }
                public static string Run() {
                    nint id = Rowles.NativeABI.Runtime.NativeHandles.Add(new Gate(), true), result = 42;
                    delegate* unmanaged[Cdecl]<nint, nint*, nint*, int> start = &Rowles.NativeABI.Runtime.NativeExports.test_check_start;
                    delegate* unmanaged[Cdecl]<nint, nint*, int> close = &Rowles.NativeABI.Runtime.NativeExports.test_gate_close;
                    return $"{start(id, &result, null)} {calls} {result} {close(id, null)} {Rowles.NativeABI.Runtime.NativeHandles.Live}";
                }
            }
            """);
        Assert.Equal("12 0 42 0 0", Load(library).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null));
    }

    [Fact]
    public void FrozenFactoryCannotLoseTheCloseRuleOfItsResult()
    {
        const string source = """
            [assembly: NativeProject(typeof(Gate), "test_gate", ClosedBy = "test_gate_close")]
            [assembly: NativeProject(typeof(Base), "test_base")]
            public class Base {}
            public class Gate : Base { public void Close() {} }
            public static class Api {
                [NativeExport("test_open")] public static Base Open() => new Gate();
            }
            """;
        var subset = Candidate(Generate(source), "test_open");
        var result = Generate(source, subset, "NABI001", frozen: true);
        Assert.Contains(result.Diagnostics, d => d.GetMessage().Contains("custom close"));
    }

    [Fact]
    public void ArrayAndMemoryWritesStayInManagedCopies()
    {
        var library = Generate("""
            internal static unsafe class Probe {
                [NativeExport("test_fill")]
                public static int Fill(byte[] bytes, Memory<int> memory, Span<int> direct, bool[] flags, char[] units) {
                    bytes[0] = 12;
                    memory.Span[0]++;
                    direct[0]++;
                    return flags[0] ? units[0] : 0;
                }
                public static string Run() {
                    delegate* unmanaged[Cdecl]<byte*, nuint, int*, nuint, int*, nuint, byte*, nuint, ushort*, nuint, int*, nint*, int> fill = &Rowles.NativeABI.Runtime.NativeExports.test_fill;
                    byte b = 0, flag = 1;
                    ushort unit = 0xd800;
                    int copy = 6, direct = 6, result = 0;
                    int status = fill(&b, 1, &copy, 1, &direct, 1, &flag, 1, &unit, 1, &result, null);
                    return $"{status} {b} {copy} {direct} {result}";
                }
            }
            """);
        Assert.Contains("test_fill copies bytes, memory, flags, units", Text(library, "Report"));
        Assert.Equal("0 0 6 7 55296", Load(library).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null));
    }
}
