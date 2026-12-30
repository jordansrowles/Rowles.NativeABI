namespace Parks.Operations;

/// <summary>Holds up all work while it is shut, so that a test decides what happens first.</summary>
public static class Valve
{
    private static TaskCompletionSource s_open = Opened();

    internal static Task Wait => Volatile.Read(ref s_open).Task;
    public static void Shut() => Volatile.Write(ref s_open, new(TaskCreationOptions.RunContinuationsAsynchronously));
    public static void Open() => Volatile.Read(ref s_open).TrySetResult();

    private static TaskCompletionSource Opened()
    {
        var open = new TaskCompletionSource();
        open.SetResult();
        return open;
    }
}

/// <summary>A pond. Using it after it is disposed fails.</summary>
public sealed class Pond : IDisposable
{
    private static int s_open;
    private readonly string _name;
    private int _closed;

    public Pond(string name)
    {
        _name = name;
        Interlocked.Increment(ref s_open);
    }

    /// <summary>Gets how many ponds are not disposed.</summary>
    public static int Open => Volatile.Read(ref s_open);

    public string Name
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _closed) != 0, this);
            return _name;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0) Interlocked.Decrement(ref s_open);
    }
}

/// <summary>Ways for work to end.</summary>
public enum Ending { Well, Throw, NoTask, Fault, Cancel, TimeOut }

/// <summary>Work that takes a while.</summary>
public static class Works
{
    /// <summary>Describes a pond.</summary>
    public static async Task<string> Describe(Pond pond, string text, CancellationToken cancel = default)
    {
        await Valve.Wait.WaitAsync(cancel);
        return $"{pond.Name}: {text}";
    }

    /// <summary>Takes a signal and does not look at it. Fails at the end.</summary>
    public static async Task<string> Insist(Pond pond, string text, CancellationToken cancel)
    {
        await Valve.Wait;
        throw new IOException($"{pond.Name}: {text}" + (cancel.IsCancellationRequested ? ", and it was cancelled" : ""));
    }

    public static async Task<int> CountDucks(Pond? pond, int ducks)
    {
        await Valve.Wait;
        return pond is null ? 0 : ducks;
    }

    public static async Task<int> CountGeese(int geese)
    {
        await Valve.Wait;
        return geese * 2;
    }

    public static Task<string?> FindNote(bool any) => Task.FromResult(any ? "" : null);
    public static async Task<double?> Depth(bool known) { await Task.Yield(); return known ? 1.5 : null; }
    public static async Task<TimeSpan> Rest(TimeSpan time) { await Task.Yield(); return time * 2; }

    /// <summary>Ends in the chosen way.</summary>
    public static Task End(Ending ending) => ending switch
    {
        Ending.Well => Task.CompletedTask,
        Ending.Throw => throw new InvalidDataException("It never started."),
        Ending.NoTask => null!,
        Ending.Fault => Task.FromException(new UnauthorizedAccessException("The gate is locked.")),
        Ending.Cancel => Task.FromCanceled(new CancellationToken(true)),
        _ => Task.FromException(new TimeoutException("The work took too long."))
    };
}
