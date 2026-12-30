using System.Diagnostics;
using Rowles.NativeABI.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Rowles.NativeABI.Generator;
using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

public sealed class GeneratorTests
{
    [Fact]
    public void HeaderCompilesInBothLanguages()
    {
        var output = Generate("""
            public enum Bits : uint { High = 2147483648U }
            [NativeStruct("test_record")] internal struct Record { public int Union; }
            public static class Example {
                [NativeExport("test_remove")] public static Bits Remove(int delete, int friend) => Bits.High;
            }
            """);
        using var directory = new TemporaryFolder();
        WindowsCompiler.Prepare();
        foreach (var (compiler, language, standard) in new[] { ("cc", "c", "c11"), ("c++", "c++", "c++17") })
        {
            string file = Path.Combine(directory.Path, language == "c" ? "check.c" : "check.cpp");
            File.WriteAllText(file, output.Header);
            var start = OperatingSystem.IsWindows()
                ? new ProcessStartInfo("cl", // NOSONAR: S4036, the developer environment decides which compiler this is.
                    $"/nologo /std:{standard} /WX /Zs")
                : new ProcessStartInfo(compiler, $"-x {language} -std={standard} -pedantic-errors -Werror -fsyntax-only");
            start.Arguments += $" \"{file}\"";
            start.RedirectStandardError = true;
            using var process = Process.Start(start)!;
            string errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, errors);
        }
    }

    [Fact]
    public void UnrelatedEditsReuseIdenticalOutput()
    {
        var input = Compile("class Other { int N => 1; }");
        var driver = Driver().RunGenerators(input, TestContext.Current.CancellationToken);
        var edited = input.AddSyntaxTrees(CSharpSyntaxTree.ParseText("class More { }", cancellationToken: TestContext.Current.CancellationToken));
        var result = driver.RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult();
        Assert.Equal(Driver().RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult().GeneratedTrees.Select(t => t.ToString()), result.GeneratedTrees.Select(t => t.ToString()));
        Assert.Equal(IncrementalStepRunReason.Unchanged, result.Results.Single().TrackedSteps["NativeExports"].Single().Outputs.Single().Reason);
    }

    [Fact]
    public void LockedOverloadRetainsItsNameAndReadOnlyTarget()
    {
        const string api = """
            [assembly: NativeProject(typeof(Api), "test_api")]
            public static class Api {
                public static int Read(ReadOnlySpan<int> values) => 1;
            }
            """;
        var first = Generate(api);
        var second = Generate(api.Replace("=> 1;", "=> 1; public static int Read(Span<int> values) => 2;"), first.Lock);
        Assert.Contains("test_api_read(const int32_t*", second.Header);
        Assert.Contains("(global::System.ReadOnlySpan<int>)", second.Source);
        Assert.Contains("MethodImplOptions.NoInlining", second.Source);
        Assert.Contains("try { if (global::Rowles.NativeABI.Runtime.NativeProcess.Forked)", second.Source);
    }

    [Fact]
    public void InheritedMethodsHaveIndependentLockEntries()
    {
        const string api = """
            [assembly: NativeProject(typeof(A), "test_a")]
            [assembly: NativeProject(typeof(B), "test_b")]
            public class Parent { public int Read() => 1; }
            public class A : Parent { }
            public class B : Parent { }
            """;
        var first = Generate(api);
        Assert.Contains("test_b_read", first.Header);
        Assert.Equal(first.Lock, Generate(api, first.Lock).Lock);
        Generate(api, first.Lock + first.Lock, "NABI001");
    }

    [Fact]
    public void RejectsMutableProjectionsAndInvalidNames()
    {
        Generate("[assembly: NativeProject(typeof(Counter), \"test_counter\")] public struct Counter { public int Count; }", expected: "NABI001");
        Generate("class Api { [NativeExport(\"delete\")] public static void Run() {} }", expected: "NABI001");
    }
}
