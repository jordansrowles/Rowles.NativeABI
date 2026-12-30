using Parks.Callbacks;
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("cbk")]
[assembly: NativeProjectAssembly(typeof(Walker))]

internal static class Adapters
{
    /// <summary>Visits posts until the function returns false.</summary>
    [NativeExport("cbk_walker_visit")]
    internal static int Visit(Walker walker, int from, [NativeSynchronous] Func<int, double, Pace, bool> visit) => walker.Visit(from, visit);

    /// <summary>Counts up and fails at a post. Reached is stored on failure too.</summary>
    [NativeExport("cbk_walker_walk")]
    internal static void Walk(Walker walker, int failAt, [NativeSynchronous] Action<int> step, [NativeProgress] out int reached)
    {
        for (reached = 0; reached < walker.Posts; reached++)
        {
            if (reached == failAt) throw new InvalidOperationException($"Post {failAt} is broken.");
            step(reached);
        }
    }
}
