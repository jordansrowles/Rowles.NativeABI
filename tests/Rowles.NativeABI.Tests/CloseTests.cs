using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

/// <summary>Types that must be released with a function of their own.</summary>
[Collection(HandleModelTests.Handles)]
public sealed class CloseTests
{
    private const string Shed = """
        [assembly: NativeProject(typeof(Shed), "test_shed", ClosedBy = "CLOSER")]
        public class Shed : IDisposable {
            public static int Closes, Disposals;
            public static bool Full;
            public static int Count() => 7;
            public static void Sweep(Rake rake) {}
            public int Tools => 3;
            public void Close() { if (Full) throw new InvalidOperationException("The shed is not empty."); Closes++; }
            public void Dispose() => Disposals++;
        }
        [NativeHandle("test_rake")] public class Rake {}
        """;

    // Creates a shed, then tries what it is given: f for free, c for close, t for a call that uses the shed.
    private const string Probe = """
        internal static unsafe class Probe {
            private static int Call(nint handle, char step) {
                delegate* unmanaged[Cdecl]<nint, nint*, int> free = &Rowles.NativeABI.Runtime.NativeExports.test_free;
                delegate* unmanaged[Cdecl]<nint, nint*, int> close = &Rowles.NativeABI.Runtime.NativeExports.CLOSER;
                delegate* unmanaged[Cdecl]<nint, int*, nint*, int> tools = &Rowles.NativeABI.Runtime.NativeExports.test_shed_get_tools;
                int count = 0;
                Shed.Full = step == 'x';
                return step switch { 'f' => free(handle, null), 't' => tools(handle, &count, null), _ => close(handle, null) };
            }
            public static string Run(string steps, bool owned) {
                nint handle = Rowles.NativeABI.Runtime.NativeHandles.Add(new Shed(), owned);
                Shed.Closes = Shed.Disposals = 0;
                string statuses = string.Join(" ", System.Linq.Enumerable.Select(steps, step => Call(handle, step)));
                return $"{statuses} | closed {Shed.Closes} disposed {Shed.Disposals} open {Rowles.NativeABI.Runtime.NativeHandles.Live}";
            }
        }
        """;

    [Theory]
    // The general function refuses. Closing releases the handle, once.
    [InlineData("fcct", true, "12 0 2 2 | closed 1 disposed 1 open 0")]
    // A failure to close leaves the handle open, so the caller can try again.
    [InlineData("xtcf", true, "12 0 0 2 | closed 1 disposed 1 open 0")]
    // A borrowed handle cannot close an object that something else owns.
    [InlineData("ctf", false, "12 0 0 | closed 0 disposed 0 open 0")]
    public void ClosingReleasesTheHandleOnlyWhenItWorks(string steps, bool owned, string expected)
    {
        foreach (string closer in new[] { "test_shed_close", "test_lock_up" })
        {
            string code = (Shed + Probe + "public static class Adapter { [NativeExport(\"test_lock_up\")] public static void LockUp(Shed shed) => shed.Close(); }").Replace("CLOSER", closer);
            var library = Generate(code);
            Assert.Contains(closer == "test_lock_up" ? "closes shed" : "closes self", library.Lock);
            Assert.Equal(expected, Load(library).GetType("Probe")!.GetMethod("Run")!.Invoke(null, [steps, owned]));
        }
    }

    [Theory]
    [InlineData("test_shed_count")]
    [InlineData("test_shed_sweep")]
    [InlineData("test_free")]
    [InlineData("test_list_count")]
    [InlineData("test_missing")]
    public void AFunctionThatCannotCloseTheTypeIsRefused(string closer)
    {
        var library = Generate(Shed.Replace("CLOSER", closer), expected: "NABI001");
        Assert.Contains(library.Diagnostics, d => d.GetMessage().Contains($"'{closer}'", StringComparison.Ordinal));
    }

    /// <summary>Programs that are already built free this type with the general function, unless it is new.</summary>
    [Fact]
    public void OnlyANewTypeCanGetACloseFunction()
    {
        const string rake = "[assembly: NativeProject(typeof(Spade), \"test_spade\")] public class Spade { public void Close() {} }";
        string closed = rake.Replace("\"test_spade\"", "\"test_spade\", ClosedBy = \"test_spade_close\"");
        string shed = Shed.Replace("CLOSER", "test_shed_close");
        var first = Generate(rake).Lock;
        var second = Generate(shed.Insert(shed.IndexOf('\n') + 1, rake.Split(']')[0] + "]\n") + rake.Split(']')[1], first).Lock;
        Assert.Contains("close global::Shed=test_shed_close", second);
        Generate(closed, first, "NABI004");
        Generate(rake, Generate(closed).Lock, "NABI004");
    }

    [Fact]
    public void AnAdapterCanReleaseTheHandleItself()
    {
        string code = (Shed + Probe + """
            public static class Adapter {
                [NativeExport("test_lock_up")] public static void LockUp(nint shed) {
                    Rowles.NativeABI.Runtime.NativeHandles.Get<Shed>(shed, nameof(shed)).Close();
                    Rowles.NativeABI.Runtime.NativeHandles.Release(shed, dispose: true);
                }
            }
            """).Replace("CLOSER", "test_lock_up");
        Assert.Equal("12 0 2 2 | closed 1 disposed 1 open 0", Load(Generate(code)).GetType("Probe")!.GetMethod("Run")!.Invoke(null, ["fcct", true]));
    }

    [Fact]
    public void CloseAndUseExcludeEachOtherEvenOnTheSameThread()
    {
        var item = new object();
        nint handle = Runtime.NativeHandles.Add(item, true);
        int mark = Runtime.NativeHandles.Mark();
        try
        {
            Assert.Same(item, Runtime.NativeHandles.Get<object>(handle, "item"));
            Assert.Throws<InvalidOperationException>(() => Runtime.NativeHandles.BeginClose<object>(handle, "item"));
        }
        finally { Runtime.NativeHandles.Unpin(mark); }
        Assert.Same(item, Runtime.NativeHandles.BeginClose<object>(handle, "item"));
        Assert.Throws<InvalidOperationException>(() => Runtime.NativeHandles.Get<object>(handle, "item"));
        Runtime.NativeHandles.EndClose(handle, closed: true);
    }

    /// <summary>Two calls that close at the same time must not both run the close method.</summary>
    [Fact]
    public async Task OnlyOneCallCanCloseAtATime()
    {
        using ManualResetEventSlim entered = new(), leave = new();
        var item = new TrackedResource();
        nint handle = Runtime.NativeHandles.Add(item, true);
        var closing = Task.Run(() =>
        {
            Runtime.NativeHandles.BeginClose<TrackedResource>(handle, "item");
            entered.Set();
            Assert.True(leave.Wait(TimeSpan.FromSeconds(30)));
            Runtime.NativeHandles.EndClose(handle, closed: true);
        }, TestContext.Current.CancellationToken);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => Runtime.NativeHandles.BeginClose<TrackedResource>(handle, "item"));
        Assert.Throws<InvalidOperationException>(() => Runtime.NativeHandles.Get<object>(handle, "item"));
        Assert.Equal(0, item.Releases);
        leave.Set();
        await closing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(1, item.Releases);
        Assert.Throws<Runtime.NativeHandleException>(() => Runtime.NativeHandles.BeginClose<TrackedResource>(handle, "item"));
    }
}
