using Parks.Handles;
using Rowles.NativeABI.Attributes;
using Rowles.NativeABI.Runtime;

[assembly: NativeLibrary("hnd")]
[assembly: NativeProject(typeof(Park), "hnd_park", ClosedBy = "hnd_park_close")]
[assembly: NativeProject(typeof(Gate), "hnd_gate")]
[assembly: NativeProject(typeof(Ticket), "hnd_ticket")]
[assembly: NativeProject(typeof(Feeder), "hnd_feeder")]
[assembly: NativeProject(typeof(Shed), "hnd_shed", ClosedBy = "hnd_shed_close")]
[assembly: NativeProject(typeof(Counts), "hnd_counts")]
[assembly: NativeContract("hnd_park_get_main_gate", Owns = false, Meaning = "valid until the park is closed")]
[assembly: NativeContract("hnd_park_open_gate", Owns = true)]
[assembly: NativeContract("hnd_park_get_anything", Owns = false)]

internal static class Adapters
{
    /// <summary>Closes a park.</summary>
    [NativeExport("hnd_park_close")]
    internal static void Close(nint park)
    {
        NativeHandles.Get<Park>(park, nameof(park));
        NativeHandles.Release(park, dispose: true);
    }
}
