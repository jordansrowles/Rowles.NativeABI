using System.Collections.Concurrent;
using Rowles.NativeABI.Tests.Infrastructure;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>A library must get the same C API whether the attributes are inside it or in a separate project.</summary>
public sealed class StyleTests
{
    public static TheoryData<string> Sets => TwinSets.All;

    [Theory]
    [MemberData(nameof(Sets))]
    public void EverySetHasTheSameApiInBothStyles(string set)
    {
        string library = TwinSets.Read(set, "Source"), contract = TwinSets.Read(set, "Contract");
        var inside = TwoStyles.Inside(library, contract);
        Assert.Empty(inside.Errors);
        Assert.Contains(inside.Report.Split('\n'), line => line.StartsWith("projected ", StringComparison.Ordinal) && !line.StartsWith("projected 0 ", StringComparison.Ordinal));
        inside.AssertSame(TwoStyles.Outside(library, contract, reference: false));
        // The projects are built against this file.
        Assert.Equal(TwinSets.Lock(set), inside.Lock);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RandomApisAreTheSameInBothStyles(int batch)
    {
        const int size = 40;
        var headers = new ConcurrentBag<string>();
        Parallel.For(batch * size, (batch + 1) * size, seed =>
        {
            var (library, contract) = RandomApi.Create(seed);
            var inside = TwoStyles.Inside(library, contract);
            string[] broken = [.. inside.Errors.Where(error => error.StartsWith("CS", StringComparison.Ordinal))];
            Assert.True(broken.Length == 0, $"Seed {seed}\n{string.Join("\n", broken)}");
            inside.AssertSame(TwoStyles.Outside(library, contract, reference: seed % 2 == 0), "Seed " + seed);
            // The only mistake that a random library can make is to leave open who owns an object.
            bool decided = contract.Contains("SkipUndecided", StringComparison.Ordinal);
            Assert.True(inside.Errors.Length == 0 || !decided && inside.Errors.All(error => error.EndsWith("declare handle ownership", StringComparison.Ordinal)),
                $"Seed {seed}\n{string.Join("\n", inside.Errors)}");
            if (inside.Errors.Length == 0) headers.Add(inside.Header);
        });
        // Otherwise this would mostly compare empty results.
        Assert.InRange(headers.Count, size * 3 / 4, size);
        string every = string.Concat(headers);
        foreach (string part in new[] { "_op_addition(", "_get_item(", "_set_item(", "_new_copy(", "_to_int32(", "_to_string(", "_get_depth(", "_set_depth(", "_deconstruct(", "_start(", "_MOTTO \"", "_MOST 5" })
            Assert.Contains(part, every);
        ClientCompiler.Check([.. headers]);
    }
}
