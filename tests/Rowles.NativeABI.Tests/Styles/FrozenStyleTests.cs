using Rowles.NativeABI.Tool;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>A frozen API in both styles, and moving from one style to the other.</summary>
public sealed class FrozenStyleTests
{
    public static TheoryData<string> Sets => TwinSets.All;

    private static string Select(StyleOutput output) => ManifestFile.Select(output.Manifest, "0.2.0", ["--all"]);

    [Theory]
    [MemberData(nameof(Sets))]
    public void MovingToTheOtherStyleKeepsTheNativeContract(string set)
    {
        string library = TwinSets.Read(set, "Source"), contract = TwinSets.Read(set, "Contract");
        string first = Select(TwoStyles.Inside(library, contract)), second = Select(TwoStyles.Outside(library, contract, reference: false));

        var inside = TwoStyles.Inside(library, contract, baseline: first, frozen: true);
        var outside = TwoStyles.Outside(library, contract, reference: false, baseline: second, frozen: true);
        Assert.Empty(inside.Errors);
        Assert.Empty(outside.Errors);
        Assert.Equal(first, inside.Lock);
        Assert.Equal(second, outside.Lock);
        Assert.NotEqual("", inside.Hash);
        Assert.Equal(inside.Hash, outside.Hash);
        Assert.Equal(inside.Header, outside.Header);

        // C programs see no difference. The manifest says that the support code and adapters are now in another assembly.
        var changes = ManifestFile.Compare(first, second);
        Assert.NotEmpty(changes);
        Assert.All(changes, change => Assert.Equal("binding", change.Category));
    }

    /// <summary>The move needs a review, so the manifest of the other style is refused.</summary>
    [Fact]
    public void AFrozenManifestBelongsToOneStyle()
    {
        string library = TwinSets.Read("Errors", "Source"), contract = TwinSets.Read("Errors", "Contract");
        var outside = TwoStyles.Outside(library, contract, reference: false, baseline: Select(TwoStyles.Inside(library, contract)), frozen: true);
        Assert.NotEmpty(outside.Errors);
        Assert.All(outside.Errors, error => Assert.StartsWith("NABI", error));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewMembersStayOutOfAFrozenApi(bool fromInside)
    {
        const string library = "namespace P; public class Bed { public int Roses => 3; }";
        const string contract = "using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"park\")] [assembly: NativeProjectAssembly(typeof(P.Bed))]";
        StyleOutput Generate(string source, string? baseline = null) => fromInside
            ? TwoStyles.Inside(source, contract, baseline: baseline, frozen: baseline != null)
            : TwoStyles.Outside(source, contract, reference: false, baseline: baseline, frozen: baseline != null);
        string manifest = Select(Generate(library));
        var next = Generate(library.Replace("public int Roses", "public int Tulips => 4; public int Roses") + " public class Shed { }", manifest);
        Assert.Empty(next.Errors);
        Assert.Equal(manifest, next.Lock);
        Assert.DoesNotContain("tulips", next.Header);
        var broken = Generate(library.Replace("int Roses => 3", "long Roses => 3"), manifest);
        Assert.NotEmpty(broken.Errors);
    }
}
