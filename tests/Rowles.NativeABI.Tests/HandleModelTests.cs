using Rowles.NativeABI.Runtime;

namespace Rowles.NativeABI.Tests;

/// <summary>Uses handles in random orders, and compares the result of every step with a simple model.</summary>
/// <remarks>A failure prints the shortest sequence that still fails, which can become a test of its own.</remarks>
[Collection(Handles)]
public sealed class HandleModelTests
{
    /// <summary>Tests that share the handle table of this process. One of them uses up all handles for a moment.</summary>
    internal const string Handles = "Handles";

    private enum Step { Add, Borrow, Get, GetWrongType, BeginCall, EndCall, Free, BeginClose, CloseWorks, CloseFails }

    /// <summary>What a handle should do. The object is released when an owning handle is gone and no call uses it.</summary>
    private sealed class Expected(nint handle, TrackedResource resource, bool owns)
    {
        public readonly nint Handle = handle;
        public readonly TrackedResource Resource = resource;
        public readonly bool Owns = owns;
        public bool Open = true, Closing;
        public int Uses;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void HandlesFollowTheModel(int batch)
    {
        for (int seed = batch * 1000; seed < batch * 1000 + 500; seed++)
        {
            var random = new Random(seed);
            var steps = Enumerable.Range(0, 60).Select(_ => ((Step)random.Next(10), random.Next(1000))).ToList();
            if (Play(steps) is null) continue;
            for (int i = steps.Count - 1; i >= 0; i--)
            {
                var shorter = steps.Where((_, at) => at != i).ToList();
                if (Play(shorter) is null) continue;
                steps = shorter;
                i = steps.Count;
            }
            Assert.Fail($"Seed {seed}: {Play(steps)}\n{string.Join("\n", steps)}");
        }
    }

    /// <returns>What went wrong, or null.</returns>
    private static string? Play(List<(Step Kind, int Choice)> steps)
    {
        var all = new List<Expected>();
        var calls = new Stack<(int Mark, List<Expected> Used)>();
        int start = NativeHandles.Mark();
        string? problem = null;

        // Handles that were freed stay in the list, so later steps also try those.
        void Try(string what, bool allowed, Action action)
        {
            Exception? error = Record.Exception(action);
            if (allowed != (error is null)) problem = $"{what} should {(allowed ? "work" : "fail")}: {error?.Message ?? "it worked"}";
        }

        foreach (var (kind, choice) in steps)
        {
            var one = all.Count == 0 ? null : all[choice % all.Count];
            if (kind == Step.Add)
            {
                var resource = new TrackedResource();
                all.Add(new(NativeHandles.Add(resource, true), resource, true));
            }
            else if (kind == Step.BeginCall) calls.Push((NativeHandles.Mark(), []));
            else if (kind == Step.EndCall && calls.TryPop(out var call))
            {
                NativeHandles.Unpin(call.Mark);
                foreach (var used in call.Used) used.Uses--;
            }
            else if (one != null)
                switch (kind)
                {
                    case Step.Borrow:
                        all.Add(new(NativeHandles.Add(one.Resource, false), one.Resource, false));
                        break;
                    // Outside a call nothing would let go of the object again.
                    case Step.Get when calls.Count > 0:
                        Try("Get", one.Open && !one.Closing, () => Assert.Same(one.Resource, NativeHandles.Get<TrackedResource>(one.Handle, "item")));
                        if (!one.Open || one.Closing || !one.Owns) break;
                        one.Uses++;
                        calls.Peek().Used.Add(one);
                        break;
                    case Step.GetWrongType:
                        Try("Get of another type", false, () => NativeHandles.Get<string>(one.Handle, "item"));
                        break;
                    case Step.Free when !one.Closing:
                        Try("Free", one.Open, () => NativeCommon.Free(one.Handle));
                        one.Open = false;
                        break;
                    case Step.BeginClose:
                        bool allowed = one is { Open: true, Owns: true, Closing: false, Uses: 0 };
                        Try("Closing", allowed, () => NativeHandles.BeginClose<TrackedResource>(one.Handle, "item"));
                        one.Closing |= allowed;
                        break;
                    case Step.CloseWorks or Step.CloseFails when one.Closing:
                        NativeHandles.EndClose(one.Handle, closed: kind == Step.CloseWorks);
                        one.Closing = false;
                        one.Open = kind == Step.CloseFails;
                        break;
                }
            problem ??= Check(all, "After " + kind);
            if (problem != null) break;
        }

        NativeHandles.Unpin(start);
        foreach (var one in all) one.Uses = 0;
        foreach (var one in all.Where(one => one.Open))
        {
            if (one.Closing) NativeHandles.EndClose(one.Handle, closed: true);
            else NativeCommon.Free(one.Handle);
            one.Open = false;
        }
        return problem ?? Check(all, "At the end");
    }

    private static string? Check(List<Expected> all, string when)
    {
        foreach (var one in all)
        {
            if (NativeHandles.Peek(one.Handle) != (one.Open ? one.Resource : null)) return $"{when}, handle {all.IndexOf(one)} should be {(one.Open ? "open" : "gone")}.";
            int releases = one is { Open: false, Uses: 0 } ? 1 : 0;
            if (one.Owns && one.Resource.Releases != releases) return $"{when}, object {all.IndexOf(one)} was released {one.Resource.Releases} times and not {releases}.";
        }
        return null;
    }

    /// <summary>Several threads use and free the same handles. Every object is released once, and never while a call uses it.</summary>
    [Fact]
    public async Task ThreadsReleaseEachObjectOnce()
    {
        const int threads = 4, rounds = 300, items = 8;
        for (int round = 0; round < rounds; round++)
        {
            var resources = Enumerable.Range(0, items).Select(_ => new TrackedResource()).ToArray();
            nint[] handles = [.. resources.Select(resource => NativeHandles.Add(resource, true))];
            int freed = 0, early = 0;
            using var together = new Barrier(threads);
            await Task.WhenAll([.. Enumerable.Range(0, threads).Select(thread => Task.Factory.StartNew(() =>
            {
                var random = new Random(round * threads + thread);
                together.SignalAndWait();
                for (int i = 0; i < items * 4; i++)
                {
                    int at = random.Next(items), mark = NativeHandles.Mark();
                    try
                    {
                        if (i % 4 == 3) { NativeCommon.Free(handles[at]); Interlocked.Increment(ref freed); }
                        else if (Volatile.Read(ref NativeHandles.Get<TrackedResource>(handles[at], "item").Releases) != 0) Interlocked.Increment(ref early);
                    }
                    catch (NativeHandleException) { /* Another thread freed it first. */ }
                    finally { NativeHandles.Unpin(mark); }
                }
            }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default))]);
            foreach (nint handle in handles.Where(handle => NativeHandles.Peek(handle) != null)) { NativeCommon.Free(handle); freed++; }
            Assert.Equal(0, early);
            Assert.Equal(items, freed);
            Assert.All(resources, resource => Assert.Equal(1, resource.Releases));
        }
    }
}
