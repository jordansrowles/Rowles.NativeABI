using System.Text.RegularExpressions;
using Rowles.NativeABI.Tests.Infrastructure;
using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

/// <summary>Exceptions that have a status of their own.</summary>
public sealed class StatusTests
{
    private static string Map(params string[] rules) => string.Concat(rules.Select(rule => $"[assembly: NativeStatusMap(typeof({rule})]\n")) + "public class ParkException : Exception {} public class GateException : ParkException {} public class Park {}";

    [Theory]
    [InlineData("ParkException), 100", "status 100 needs a name, such as NativeStatusMap(typeof(ParkException), 100, \"park\")")]
    [InlineData("Park), 100, \"park\"", "it is not an exception")]
    [InlineData("ParkException), 6", "there is no general status 6. Your own start at 100")]
    [InlineData("ParkException), 0", "there is no general status 0. Your own start at 100")]
    [InlineData("ParkException), -1", "there is no general status -1. Your own start at 100")]
    [InlineData("ParkException), 4, \"park\"", "status 4 is already called 'io'. Leave out the name, or use 100 or more")]
    [InlineData("ParkException), 100, \"no park\"", "'no park' is not a name in C")]
    [InlineData("ParkException), 100, \"NOT_FOUND\"", "'NOT_FOUND' is already the name of status 3")]
    public void AMistakeIsExplainedWhereItIs(string rule, string problem)
    {
        var library = Generate(Map(rule), expected: "NABI012");
        var error = Assert.Single(library.Diagnostics);
        Assert.Equal($"The status of '{rule.Split(')')[0]}' cannot be used: {problem}", error.GetMessage());
        // The attribute is on the second line, after the one that the test adds.
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Theory]
    [InlineData("ParkException), 100, \"park\"", "ParkException), 101, \"other\"", "it already has a status")]
    [InlineData("ParkException), 100, \"park\"", "GateException), 100, \"gate\"", "status 100 is already called 'park'")]
    [InlineData("ParkException), 100, \"park\"", "GateException), 101, \"PARK\"", "'PARK' is already the name of status 100")]
    public void RulesThatDisagreeAreRefused(string first, string second, string problem)
    {
        var error = Assert.Single(Generate(Map(first, second), expected: "NABI012").Diagnostics);
        Assert.EndsWith(problem, error.GetMessage());
        Assert.Equal(2, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void ExceptionsCanShareAStatus()
    {
        var library = Generate(Map("ParkException), 100, \"park\"", "TimeoutException), 100, \"park\"", "GateException), 4") + """
            internal static class Probe {
                public static string Run() => string.Join(" ", System.Linq.Enumerable.Select(new Exception[] { new ParkException(), new TimeoutException(), new GateException(), new FormatException() },
                    failure => (int)Rowles.NativeABI.Runtime.NativeErrors.Classify(failure)));
            }
            """);
        Assert.Equal("100 100 4 1", Load(library).GetType("Probe")!.GetMethod("Run")!.Invoke(null, null));
        Assert.Contains("#define TEST_STATUS_PARK ((test_status)(100LL))", library.Header);
    }

    /// <summary>The guide must show rules that work.</summary>
    [Fact]
    public void TheGuideShowsValidRules()
    {
        string guide = File.ReadAllText(Path.Combine(Repository.Root, "docs", "guide.md"));
        var rules = Regex.Matches(guide, @"NativeStatusMap\((typeof\([^`]+)\)`");
        Assert.NotEmpty(rules);
        foreach (Match rule in rules)
            Generate($"[assembly: NativeStatusMap({rule.Groups[1].Value})]\npublic class ParkException : Exception {{}} public class GateStuckException : Exception {{}}");
    }
}
