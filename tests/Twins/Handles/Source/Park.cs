namespace Parks.Handles;

/// <summary>Counts what is open, to show when things are really disposed.</summary>
public static class Counts
{
    internal static int s_parks, s_gates, s_feeders, s_sheds, s_held;
    internal static readonly ManualResetEventSlim s_letGo = new();

    public static int Parks => Volatile.Read(ref s_parks);
    public static int Gates => Volatile.Read(ref s_gates);
    public static int Feeders => Volatile.Read(ref s_feeders);
    /// <summary>Gets how many calls have held a gate.</summary>
    public static int Held => Volatile.Read(ref s_held);
    public static void LetGo() => s_letGo.Set();
    public static int Sheds => Volatile.Read(ref s_sheds);
}

/// <summary>A park. It must be closed with its own function.</summary>
public sealed class Park : IDisposable
{
    private int _closed;

    /// <summary>Opens a park.</summary>
    public Park(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
        MainGate = new Gate("main");
        Interlocked.Increment(ref Counts.s_parks);
    }

    public string Name { get; set; }

    /// <summary>Gets a gate that the park keeps.</summary>
    public Gate MainGate { get; }

    public object? Anything { get; set; }

    /// <summary>Makes a gate that the caller keeps.</summary>
    public Gate OpenGate(string label) => new(label);

    public Ticket Sell(int price) => new(price);
    public Ticket? Cheapest(Ticket? first, Ticket? second) =>
        first is null ? second : second is null || first.Price <= second.Price ? first : second;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        MainGate.Dispose();
        Interlocked.Decrement(ref Counts.s_parks);
    }
}

/// <summary>A gate, which must be disposed.</summary>
public sealed class Gate : IDisposable
{
    private readonly string _label;
    private int _closed;

    public Gate(string label)
    {
        _label = label;
        Interlocked.Increment(ref Counts.s_gates);
    }

    /// <summary>Gets the label. Fails after the gate is disposed.</summary>
    public string Label
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _closed) != 0, this);
            return _label;
        }
    }

    /// <summary>Waits for <see cref="Counts.LetGo"/>, to test freeing a gate that is in use.</summary>
    public string Hold()
    {
        Interlocked.Increment(ref Counts.s_held);
        if (!Counts.s_letGo.Wait(TimeSpan.FromMinutes(1))) throw new TimeoutException("Nobody let go of the gate.");
        return Label;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0) Interlocked.Decrement(ref Counts.s_gates);
    }
}

/// <summary>Holds nothing that needs releasing.</summary>
public sealed class Ticket(int price)
{
    public int Price => price;
}

/// <summary>A shed, which can refuse to close.</summary>
public sealed class Shed : IDisposable
{
    private int _closed;

    public Shed() => Interlocked.Increment(ref Counts.s_sheds);
    public int Rakes { get; set; }

    /// <summary>Closes the shed. Fails while there are rakes in it.</summary>
    public void Close()
    {
        if (Rakes > 0) throw new InvalidOperationException("Take the rakes out first.");
        Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0) Interlocked.Decrement(ref Counts.s_sheds);
    }
}

/// <summary>Can only be disposed asynchronously.</summary>
public sealed class Feeder : IAsyncDisposable
{
    public Feeder() => Interlocked.Increment(ref Counts.s_feeders);
    public int Portions { get; set; }

    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        Interlocked.Decrement(ref Counts.s_feeders);
    }
}
