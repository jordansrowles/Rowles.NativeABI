using Parks.Inheritance;
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("inh")]
[assembly: NativeProjectAssembly(typeof(Animal))]
[assembly: NativeProject(typeof(Box<int>), "inh_int_box")]
[assembly: NativeProject(typeof(Box<string>), "inh_text_box")]

/// <summary>This class is public, but its functions must still be exported once.</summary>
public static class Adapters
{
    /// <summary>Feeds every animal.</summary>
    [NativeExport("inh_feed_all")]
    public static int FeedAll(IReadOnlyList<Animal> animals, int portions) => animals.Sum(animal => animal.Feed(portions));
}
