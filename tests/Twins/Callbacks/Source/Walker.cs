namespace Parks.Callbacks;

public enum Pace { Slow, Fast = 3 }

/// <summary>Walks along numbered posts.</summary>
public sealed class Walker(int posts)
{
    public int Posts => posts;
    public Pace Pace { get; set; }

    /// <summary>Visits posts until it is told to stop.</summary>
    public int Visit(int from, Func<int, double, Pace, bool> visit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        int visited = 0;
        for (int post = from; post < posts; post++)
        {
            visited++;
            if (!visit(post, post * 0.5, Pace)) break;
        }
        return visited;
    }

    /// <summary>Waits until it is cancelled or the time is up.</summary>
    public bool Rest(TimeSpan time, CancellationToken cancel = default)
    {
        cancel.WaitHandle.WaitOne(time);
        cancel.ThrowIfCancellationRequested();
        return true;
    }
}
