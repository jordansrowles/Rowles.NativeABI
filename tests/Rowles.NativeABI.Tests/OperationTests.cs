using System.Text.RegularExpressions;
using Rowles.NativeABI.Runtime;
using Rowles.NativeABI.Tests.Infrastructure;
using Rowles.NativeABI.Tool.Review;
using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

/// <summary>Work that goes on after C gets control back, and what it keeps alive.</summary>
[Collection(HandleModelTests.Handles)]
public sealed class OperationTests
{
    private static NativeOperation Start(Func<Task> call, params nint[] uses)
    {
        int mark = NativeHandles.Mark();
        try
        {
            foreach (nint handle in uses) NativeHandles.GetForOperation<IDisposable>(handle, "item");
            return NativeOperation.Start("test_finish", mark, call);
        }
        finally { NativeHandles.Unpin(mark); }
    }

    private static void Done(NativeOperation operation) => Assert.True(operation.Wait(60_000), "The operation did not end.");

    private static int Status(Action action) => (int)NativeErrors.Classify(Assert.ThrowsAny<Exception>(action));

    [Fact]
    public void TheResultCanBeTakenOnce()
    {
        var work = new TaskCompletionSource<int>();
        var operation = Start(() => work.Task);
        Assert.False(operation.Wait(0));
        Assert.Equal(12, Status(() => operation.Finish<int>("test_finish")));
        work.SetResult(42);
        Done(operation);
        // The wrong function must not use up the result.
        Assert.Equal(2, Status(() => operation.Finish<int>("test_other_finish")));
        Assert.Equal(42, operation.Finish<int>("test_finish"));
        Assert.Equal(12, Status(() => operation.Finish<int>("test_finish")));
        Assert.True(operation.Wait(0));
        NativeCommon.Free(operation.Handle);
        Assert.Equal(0, NativeOperation.Running);
    }

    /// <summary>Everything that the caller can free goes first, and then the work fails. All of it is still released, once.</summary>
    [Theory]
    [InlineData("result")]
    [InlineData("failure")]
    [InlineData("cancelled")]
    public void ObjectsStayOpenUntilTheWorkIsDone(string end)
    {
        var item = new TrackedResource();
        nint handle = NativeHandles.Add(item, true);
        var work = new TaskCompletionSource<string>();
        var operation = Start(() => work.Task, handle, handle);
        NativeCommon.Free(handle);
        NativeCommon.Free(operation.Handle);
        Assert.Null(NativeHandles.Peek(handle));
        Assert.Equal((0, 1), (item.Releases, NativeOperation.Running));
        if (end == "result") work.SetResult("nobody wants this");
        else if (end == "failure") work.SetException(new IOException("The pond is empty."));
        else work.SetCanceled(TestContext.Current.CancellationToken);
        Done(operation);
        Assert.Equal((1, 0), (item.Releases, NativeOperation.Running));
    }

    [Fact]
    public void ACallThatNeverStartsKeepsNothing()
    {
        var item = new TrackedResource();
        nint handle = NativeHandles.Add(item, true);
        int live = NativeHandles.Live;
        Assert.Throws<IOException>(() => Start(() => throw new IOException("No water."), handle));
        Assert.Throws<InvalidOperationException>(() => Start(() => null!, handle));
        Assert.Equal((live, 0), (NativeHandles.Live, NativeOperation.Running));
        NativeCommon.Free(handle);
        Assert.Equal(1, item.Releases);
    }

    /// <summary>Another object could dispose a borrowed one while the operation uses it.</summary>
    [Fact]
    public void BorrowedObjectsAreRefusedBeforeTheCall()
    {
        nint handle = NativeHandles.Add(new TrackedResource(), false);
        bool called = false;
        Assert.Equal(12, Status(() => Start(() => { called = true; return Task.CompletedTask; }, handle)));
        Assert.False(called);
        NativeCommon.Free(handle);
    }

    [Fact]
    public void BorrowedValuesHaveNoIndependentLifetimeGuarantee()
    {
        nint handle = NativeHandles.Add(new object(), false);
        try { Assert.Throws<InvalidOperationException>(() => NativeHandles.GetForOperation<object>(handle, "item")); }
        finally { NativeCommon.Free(handle); }
    }

    [Fact]
    public void EachEndingHasItsStatus()
    {
        int Finish(Task task)
        {
            var operation = Start(() => task);
            Assert.True(operation.Wait(0));
            try { return Status(() => operation.Finish("test_finish")); }
            finally { NativeCommon.Free(operation.Handle); }
        }
        Assert.Equal(8, Finish(Task.FromCanceled(new CancellationToken(true))));
        Assert.Equal(4, Finish(Task.FromException(new IOException("No water."))));
        // The work ran out of time, which is not the same as a wait that did.
        Assert.Equal(10, Finish(Task.FromException(new TimeoutException())));
    }

    [Fact]
    public async Task OnlyOneCallTakesTheResult()
    {
        for (int round = 0; round < 200; round++)
        {
            var operation = Start(() => Task.FromResult(round));
            using var together = new Barrier(4);
            int taken = 0;
            await Task.WhenAll([.. Enumerable.Range(0, 4).Select(thread => Task.Factory.StartNew(() =>
            {
                together.SignalAndWait();
                // One of them frees it at the same moment.
                try { if (thread == 3) NativeCommon.Free(operation.Handle); else if (operation.Finish<int>("test_finish") == round) Interlocked.Increment(ref taken); }
                catch (InvalidOperationException) { /* Another call was first. */ }
            }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default))]);
            Assert.InRange(taken, 0, 1);
        }
        Assert.Equal(0, NativeOperation.Running);
    }

    /// <summary>The generated functions, called as C calls them.</summary>
    private const string Ponds = """
        [assembly: NativeProject(typeof(Pond), "test_pond")]
        [assembly: NativeStatusMap(typeof(OperationCanceledException), 100, "stopped")]
        public sealed class Pond : IDisposable { public static int Open; public Pond() => Open++; public void Dispose() => Open--; }
        public static class Ponds {
            public static readonly System.Threading.Tasks.TaskCompletionSource Water = new();
            [NativeExport("test_fill", Async = true)] public static async System.Threading.Tasks.Task<string> Fill(Pond pond, string name, int litres, System.Threading.CancellationToken cancel) {
                await Water.Task.WaitAsync(cancel);
                return $"{name} has {litres} litres, {Pond.Open} open";
            }
            [NativeExport("test_drain", Async = true)] public static System.Threading.Tasks.Task Drain() => System.Threading.Tasks.Task.CompletedTask;
        }
        """;

    /// <summary>The library maps the exceptions of a cancellation to 100, which is not for work that was cancelled.</summary>
    [Theory]
    [InlineData(false, "0 Top has 5 litres, 1 open")]
    [InlineData(true, "8 ")]
    public void CReadsTheResultAfterFreeingEverything(bool stop, string end)
    {
        var run = Load(Generate(Ponds + """
            internal static unsafe class Probe {
                public static string Run(bool stop) {
                    nint pond, cancel, operation = 0; byte ready = 9; Rowles.NativeABI.Runtime.NativeBuffer text = default;
                    delegate* unmanaged[Cdecl]<nint*, nint*, int> open = &Rowles.NativeABI.Runtime.NativeExports.test_pond_new;
                    delegate* unmanaged[Cdecl]<nint*, nint*, int> signal = &Rowles.NativeABI.Runtime.NativeExports.test_cancel_new;
                    delegate* unmanaged[Cdecl]<nint, nint*, int> trigger = &Rowles.NativeABI.Runtime.NativeExports.test_cancel_trigger, free = &Rowles.NativeABI.Runtime.NativeExports.test_free;
                    delegate* unmanaged[Cdecl]<nint, byte*, nuint, int, nint, nint*, nint*, int> start = &Rowles.NativeABI.Runtime.NativeExports.test_fill_start;
                    delegate* unmanaged[Cdecl]<nint, uint, byte*, nint*, int> wait = &Rowles.NativeABI.Runtime.NativeExports.test_operation_wait;
                    delegate* unmanaged[Cdecl]<nint, Rowles.NativeABI.Runtime.NativeBuffer*, nint*, int> finish = &Rowles.NativeABI.Runtime.NativeExports.test_fill_finish;
                    delegate* unmanaged[Cdecl]<nint, nint*, int> drained = &Rowles.NativeABI.Runtime.NativeExports.test_drain_finish;
                    open(&pond, null); signal(&cancel, null);
                    var name = new byte[] { (byte)'T', (byte)'o', (byte)'p' };
                    string log = "";
                    fixed (byte* p = name) {
                        log += start(pond, p, 3, 5, cancel, null, null);
                        log += start(pond, p, 3, 5, cancel, &operation, null);
                        name[0] = name[1] = name[2] = (byte)'x';
                    }
                    log += " " + wait(operation, 0, &ready, null) + ready + finish(operation, &text, null) + drained(operation, null);
                    if (stop) trigger(cancel, null); else Ponds.Water.SetResult();
                    log += " " + free(pond, null) + free(cancel, null) + free(pond, null);
                    log += " " + wait(operation, 60000, &ready, null) + ready + finish(operation, null, null);
                    log += " " + finish(operation, &text, null) + " " + (text.Data == null ? "" : System.Text.Encoding.UTF8.GetString(text.Data, (int)text.Len)) + " ";
                    log += finish(operation, &text, null) + "" + free(operation, null) + free(operation, null) + Pond.Open;
                    return log;
                }
            }
            """)).GetType("Probe")!.GetMethod("Run")!;
        // Started without room for the operation, then well. Not ready, still running, wrong function.
        Assert.Equal($"10 00122 002 011 {end} 12020", run.Invoke(null, [stop]));
    }

    [Fact]
    public void CancellingHasOneStatusWhateverTheMapSays()
    {
        var library = Load(Generate(Ponds));
        var errors = library.GetType("Rowles.NativeABI.Runtime.NativeErrors")!.GetMethod("Classify")!;
        var cancelled = Activator.CreateInstance(library.GetType("Rowles.NativeABI.Runtime.NativeCancelledException")!)!;
        Assert.Equal(8, Convert.ToInt32(errors.Invoke(null, [cancelled]), null));
        Assert.Equal(100, Convert.ToInt32(errors.Invoke(null, [new OperationCanceledException()]), null));
    }

    [Fact]
    public void TheHeaderAndLockDescribeBothHalves()
    {
        var library = Generate(Ponds);
        Assert.Contains("int32_t test_fill_start(test_pond* pond, const char* name, size_t name_len, int32_t litres, test_cancel* cancel, test_operation** result, test_error** error);", library.Header);
        Assert.Contains("int32_t test_fill_finish(test_operation* operation, test_buffer* result, test_error** error);", library.Header);
        Assert.Contains("int32_t test_drain_finish(test_operation* operation, test_error** error);", library.Header);
        Assert.Contains("int32_t test_operation_wait(test_operation* operation, uint32_t timeout_ms, bool* result, test_error** error);", library.Header);
        Assert.Contains("/* finished by test_fill_finish, pond=required, name=required */", library.Header);
        Assert.Contains("/* finishes test_fill_start, required result, result text */", library.Header);
        Assert.DoesNotContain("test_fill(", library.Header);
        ClientCompiler.Check(library.Header);
    }

    /// <summary>What the guide shows must work as it is written there.</summary>
    [Fact]
    public void TheGuideIsRight()
    {
        string guide = File.ReadAllText(Path.Combine(Repository.Root, "docs", "guide.md")).ReplaceLineEndings("\n");
        guide = guide[guide.IndexOf("\n## Asynchronous methods\n", StringComparison.Ordinal)..];
        string Code(string language, int number = 0) => Regex.Matches(guide, $"```{language}\n(.*?)```", RegexOptions.Singleline)[number].Groups[1].Value.Replace("park_", "test_").Replace("PARK_", "TEST_");
        const string weather = "static class Weather { public static System.Threading.Tasks.Task<string> ForecastAsync(string place, System.Threading.CancellationToken cancel) => null!; }";
        Assert.Contains("int32_t test_weather_forecast_start(", Generate(Code("csharp") + "public " + weather).Header);
        var library = Generate($$"""
            internal {{weather}}
            internal static class Adapters { {{Code("csharp", 1).Replace("Task<", "System.Threading.Tasks.Task<").Replace("CancellationToken", "System.Threading.CancellationToken")}} }
            """);
        ClientCompiler.Check(library.Header + "#include <stdio.h>\n" + Code("c") + "\nint main(void) { return (int)forecast(); }\n");
    }

    /// <summary>One half is no use alone, so choosing either brings both, and nothing of other operations.</summary>
    [Theory]
    [InlineData("test_fill_start")]
    [InlineData("test_fill_finish")]
    public void SelectingOneHalfBringsTheOther(string chosen)
    {
        var library = Generate(Ponds);
        string manifest = Candidate(library, chosen);
        var frozen = Generate(Ponds, manifest, frozen: true);
        foreach (string name in new[] { "test_fill_start(", "test_fill_finish(", "test_operation_wait(", "test_cancel_new(" })
            Assert.Contains(name, frozen.Header);
        Assert.DoesNotContain("test_drain", frozen.Header);

        string half = string.Join("\n", manifest.Split('\n').Where(row => !row.StartsWith("test_fill_finish\t", StringComparison.Ordinal)));
        Generate(Ponds, half, "NABI001", frozen: true);
    }

    [Fact]
    public void SelectingOtherFunctionsBringsNoOperations()
    {
        var frozen = Generate(Ponds, Candidate(Generate(Ponds), "test_pond_new"), frozen: true);
        Assert.Contains("test_pond_new(", frozen.Header);
        Assert.DoesNotContain("operation", frozen.Header);
    }

    /// <summary>Behaviour after an await belongs to the function that starts it.</summary>
    [Fact]
    public void ReviewFollowsTheWorkAfterAnAwait()
    {
        const string before = "{name} has {litres} litres";
        Assert.Contains(before, Ponds);
        var changes = SemanticLock.Changes(SemanticLock.Capture(Load(Generate(Ponds))), SemanticLock.Capture(Load(Generate(Ponds.Replace(before, "{litres} litres in {name}"))))).ToArray();
        var change = Assert.Single(changes, change => change.Kind == "implementation");
        Assert.Equal(["test_fill_start"], change.Exports);
    }

    /// <summary>Cancelling runs code of the library, which can fail. That is no reason to lose the operation.</summary>
    [Fact]
    public void AFailureWhileCancellingLeavesTheOperation()
    {
        using var cancel = new CancellationTokenSource();
        var work = new TaskCompletionSource<int>();
        var operation = Start(() =>
        {
            cancel.Token.Register(() => throw new IOException("The alarm is broken."));
            return work.Task;
        });
        Assert.Throws<AggregateException>(cancel.Cancel);
        Assert.False(operation.Wait(0));
        // The work took no notice, so it has a result.
        work.SetResult(5);
        Done(operation);
        Assert.Equal(5, operation.Finish<int>("test_finish"));
        NativeCommon.Free(operation.Handle);
    }

    [Theory]
    [InlineData("test_fill_start")]
    [InlineData("test_fill_finish")]
    [InlineData("test_operation_wait")]
    public void NamesOfOperationsAreTaken(string symbol) =>
        Assert.Contains(Generate(Ponds + $$"""
            public static class More { [NativeExport("{{symbol}}")] public static int Count() => 1; }
            """, expected: "NABI006").Diagnostics, d => d.Id == "NABI006" && d.GetMessage(null).Contains(symbol, StringComparison.Ordinal));

    [Fact]
    public void ContractsDescribeTheResult()
    {
        string Contract(string symbol, string what) => $"[assembly: NativeContract(\"{symbol}\", {what})]\n" + Ponds;
        Assert.Contains("/* finishes test_fill_start, meaning=\"a sentence\"", Generate(Contract("test_fill_finish", "Meaning = \"a sentence\"")).Header);
        Generate(Contract("test_fill_start", "Meaning = \"a sentence\""), expected: "NABI001");
        Generate(Contract("test_fill_finish", "Owns = true"), expected: "NABI001");
    }

    /// <summary>Clients of the old function would no longer link.</summary>
    [Fact]
    public void AFunctionCannotBecomeAnOperation()
    {
        const string before = "public static class Tap { [NativeExport(\"test_run\")] public static int Run() => 1; }";
        string after = before.Replace("\"test_run\"", "\"test_run\", Async = true").Replace("int Run() => 1", "System.Threading.Tasks.Task<int> Run() => System.Threading.Tasks.Task.FromResult(1)");
        Generate(after);
        Generate(after, Generate(before).Lock, "NABI003");
    }

    /// <summary>Libraries without operations must not change at all.</summary>
    [Fact]
    public void NothingIsAddedWithoutOperations()
    {
        var library = Generate("""
            [assembly: NativeProjectAssembly(typeof(Parks.Operation))]
            namespace Parks { public class Operation { public int Wait => 1; } }
            """);
        Assert.Contains("typedef struct test_operation test_operation;", library.Header);
        Assert.Contains("test_operation_get_wait(", library.Header);
        Assert.DoesNotContain("timeout_ms", library.Header);
    }

    /// <summary>A Task needs a decision, because waiting for it takes two functions.</summary>
    [Fact]
    public void AProjectionStartsTasksOnlyWhenAsked()
    {
        string Api(string options) => $$"""
            [assembly: NativeProject(typeof(Pump), "test_pump"{{options}})]
            public class Pump {
                public System.Threading.Tasks.Task<int> FillAsync(int litres) => null!;
                public System.Threading.Tasks.ValueTask Drain() => default;
                public System.Threading.Tasks.Task<int[]> Levels() => null!;
                public int Litres => 1;
            }
            """;
        var plain = Generate(Api(""));
        Assert.DoesNotContain("_start(", plain.Header);
        Assert.DoesNotContain("test_operation", plain.Header);
        Assert.Contains("Pump.FillAsync", Text(plain, "Skipped"));
        var library = Generate(Api(", Async = true"));
        foreach (var name in new[] { "test_pump_fill_start(test_pump* self, int32_t litres,", "test_pump_fill_finish(", "test_pump_drain_start(", "test_pump_drain_finish(", "test_pump_get_litres(" })
            Assert.Contains(name, library.Header);
        Assert.Contains("an operation cannot have the result int[]", Text(library, "Skipped"));
        // Names that are in the lock file stay.
        Assert.Equal(library.Lock, Generate(Api(", Async = true"), library.Lock).Lock);
        string Pumps(GeneratedLibrary made) => string.Join("\n", made.Header.Split('\n').Where(line => line.Contains("test_pump_", StringComparison.Ordinal)));
        Assert.Equal(Pumps(library), Pumps(Generate(Api(", Async = true"), Candidate(library, "--all"), frozen: true)));
    }

    /// <summary>The close function would pull the object from under the work.</summary>
    [Fact]
    public void AnObjectWithACloseFunctionCannotStartWork()
    {
        var library = Generate("""
            [assembly: NativeProject(typeof(Pump), "test_pump", Async = true, ClosedBy = "test_pump_close")]
            public class Pump { public void Close() { } public System.Threading.Tasks.Task Fill() => null!; }
            """);
        Assert.DoesNotContain("test_pump_fill", library.Header);
        Assert.Contains("its object has a close function", Text(library, "Skipped"));
    }

    [Theory]
    [InlineData("Async = true", "Task<int> Run(int[] numbers) => null!", "'numbers' is not a value, text, a handle or a cancellation token")]
    [InlineData("Async = true", "Task Run(ReadOnlyMemory<byte> data) => null!", "'data' is not a value")]
    [InlineData("Async = true", "Task Run(nint address) => null!", "'address' is not a value")]
    [InlineData("Async = true", "Task Run(ref int count) => null!", "'count' is passed by reference")]
    [InlineData("Async = true", "Task Run(Shed shed) => null!", "'shed' has a close function")]
    [InlineData("Async = true", "Task<Shed> Run() => null!", "an operation cannot have the result Shed")]
    [InlineData("Async = true", "Task<int[]> Run() => null!", "an operation cannot have the result int[]")]
    [InlineData("Async = true", "Task<Task<int>> Run() => null!", "an operation cannot have the result")]
    [InlineData("Async = true", "ValueTask<int[]> Run() => default", "an operation cannot have the result int[]")]
    [InlineData("Async = true", "int Run() => 1", "Async needs a method that returns a Task or a ValueTask")]
    [InlineData("Async = true", "Later.Task Run() => new()", "Async needs a method that returns a Task or a ValueTask")]
    [InlineData("Async = true, Replaces = \"Shed.Close\"", "Task Run() => null!", "Replaces is for functions with one part")]
    [InlineData("Async = false", "Task<int> Run() => null!", "set Async = true")]
    [InlineData("Async = false", "async void Run() => await Task.Yield()", "async void")]
    public void OtherShapesAreExplained(string options, string method, string reason)
    {
        string full = Regex.Replace(method, @"(?<!Later\.)\b(Value)?Task\b", "System.Threading.Tasks.$0");
        var library = Generate($$"""
            [assembly: NativeProject(typeof(Shed), "test_shed", ClosedBy = "test_shed_close")]
            public class Shed { public void Close() { } }
            public static class Calls { [NativeExport("test_run", {{options}})] public static {{full}}; }
            namespace Later { public class Task { } }
            """, expected: "NABI001");
        Assert.Contains(library.Diagnostics, d => d.Id == "NABI001" && d.GetMessage(null).Contains(reason, StringComparison.Ordinal));
        Assert.DoesNotContain("test_run", library.Header);
    }
}
