using Rowles.NativeABI.Tests.Styles;

namespace Rowles.NativeABI.Tests;

/// <summary>Methods that finish later have no C form yet. They are left out with a reason, and never exported as if they were finished.</summary>
public sealed class AsyncTests
{
    private const string Library = """
        namespace Parks;
        public class Pond {
            public Task Fill() => Task.CompletedTask;
            public Task<int> Count() => Task.FromResult(1);
            public ValueTask Drain() => default;
            public ValueTask<string> Name() => new("Top pond");
            public async void Splash() { await Task.Yield(); }
            public async IAsyncEnumerable<int> Ducks() { await Task.Yield(); yield return 1; }
            public void Feed(Task<int> portions) { }
            public Later.Task Plan() => new();
            public int Depth => 2;
        }
        """ + TwoStyles.NextFile + """
        namespace Parks.Later;
        public class Task { public int Minutes => 5; }
        """;

    [Fact]
    public void AsyncMethodsAreLeftOutWithAReason()
    {
        const string contract = "using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"park\")] [assembly: NativeProjectAssembly(typeof(Parks.Pond))]";
        var inside = TwoStyles.Inside(Library, contract);
        Assert.Empty(inside.Errors);
        foreach (string name in new[] { "Fill", "Count", "Drain", "Name", "Splash", "Ducks", "Feed" })
        {
            Assert.DoesNotContain($"park_pond_{name.ToLowerInvariant()}(", inside.Header);
            Assert.Matches($@"(?m)^.*Pond\.{name}\b.*\t.*\w", inside.Skipped);
        }
        // A type of the library that happens to be called Task is like any other.
        Assert.Contains("park_pond_plan(park_pond* self, park_task** result", inside.Header);
        Assert.Contains("park_pond_get_depth(", inside.Header);
        inside.AssertSame(TwoStyles.Outside(Library, contract, reference: false));
    }
}
