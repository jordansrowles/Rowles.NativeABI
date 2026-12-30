using Parks.Operations;
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("ops")]
[assembly: NativeProjectAssembly(typeof(Pond))]

internal static class Adapters
{
    /// <summary>Starts to describe a pond.</summary>
    [NativeExport("ops_describe", Async = true)]
    internal static Task<string> Describe(Pond pond, string text, CancellationToken cancel) => Works.Describe(pond, text, cancel);

    [NativeExport("ops_insist", Async = true)]
    internal static Task<string> Insist(Pond pond, string text, CancellationToken cancel) => Works.Insist(pond, text, cancel);

    [NativeExport("ops_count_ducks", Async = true)]
    internal static Task<int> CountDucks(Pond? pond, int ducks) => Works.CountDucks(pond, ducks);

    [NativeExport("ops_count_geese", Async = true)]
    internal static Task<int> CountGeese(int geese) => Works.CountGeese(geese);

    [NativeExport("ops_find_note", Async = true)]
    internal static Task<string?> FindNote(bool any) => Works.FindNote(any);

    [NativeExport("ops_depth", Async = true)]
    internal static Task<double?> Depth(bool known) => Works.Depth(known);

    [NativeExport("ops_rest", Async = true)]
    internal static Task<TimeSpan> Rest(TimeSpan time) => Works.Rest(time);

    [NativeExport("ops_end", Async = true)]
    internal static Task End(Ending ending) => Works.End(ending);
}
