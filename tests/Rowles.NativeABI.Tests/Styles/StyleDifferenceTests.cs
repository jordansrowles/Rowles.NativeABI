using Microsoft.CodeAnalysis;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>Cases where the two styles once gave different answers, and what only one of them can do.</summary>
public sealed class StyleDifferenceTests
{
    private const string Prefix = "using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"park\")]\n";

    private static (StyleOutput Inside, StyleOutput Outside) Both(string library, string contract, string name = TwoStyles.Library)
    {
        var inside = TwoStyles.Inside(library, Prefix + contract, name);
        var outside = TwoStyles.Outside(library, Prefix + contract, reference: true, name);
        TwoStyles.Outside(library, Prefix + contract, reference: false, name).AssertSame(outside, "The outside style depends on the kind of reference.");
        return (inside, outside);
    }

    /// <summary>The names of libraries that are not part of .NET must not switch the check off.</summary>
    [Theory]
    [InlineData("Parks")]
    [InlineData("Systematic")]
    [InlineData("System.Parks")]
    [InlineData("Microsoft.Parks")]
    public void OwnershipMustBeDeclaredWhateverTheLibraryIsCalled(string name)
    {
        const string library = """
            namespace P;
            public class Seed { }
            public class Oak : Seed, IDisposable { public void Dispose() { } }
            public class Bed { public Seed Take() => new Oak(); }
            """;
        var (inside, outside) = Both(library, "[assembly: NativeProjectAssembly(typeof(P.Bed))]", name);
        Assert.Equal(["NABI001 'park_bed_take' cannot be exported: declare handle ownership"], inside.Errors);
        Assert.Equal(inside.Errors, outside.Errors);
    }

    [Theory]
    [InlineData("Systematic.Parks")]
    [InlineData("System.Parks")]
    public void NamespacesThatStartLikeDotNetKeepTheirMembers(string space)
    {
        var (inside, outside) = Both($"namespace {space}; public class Bed {{ public int Roses => 3; }}", $"[assembly: NativeProject(typeof({space}.Bed), \"park_bed\")]");
        Assert.Contains("park_bed_get_roses(", inside.Header);
        inside.AssertSame(outside);
    }

    [Fact]
    public void AStaticClassWithNothingPublicDoesNotUseUpAName()
    {
        var (inside, outside) = Both("namespace P.A { public static class Bed { internal static int Hidden() => 1; } } namespace P.B { public class Bed { public int Roses => 1; } }",
            "[assembly: NativeProjectAssembly(typeof(P.B.Bed))]");
        Assert.Contains("park_bed_get_roses(", inside.Header);
        inside.AssertSame(outside);
    }

    [Fact]
    public void TypesAndFunctionsThatOnlyExistForCAreNotProjected()
    {
        var (inside, outside) = Both("namespace P; public class Bed { public int Roses => 1; }", """
            [assembly: NativeProjectAssembly(typeof(P.Bed))]
            public static class Extra { [NativeExport("park_water")] public static int Water(P.Bed bed) => 1; }
            [NativeHandle("park_can")] public class Can { public int Litres => 5; }
            [NativeStruct("park_spot")] public readonly struct Spot { public readonly int X; public Spot(int x) => X = x; public int Twice => X * 2; }
            """);
        Assert.Contains("park_water(", inside.Header);
        Assert.DoesNotContain("park_extra", inside.Header);
        Assert.DoesNotContain("litres", inside.Header);
        Assert.DoesNotContain("twice", inside.Header);
        inside.AssertSame(outside);
    }

    /// <summary>Other public functions in the same class are ordinary members of the library.</summary>
    [Fact]
    public void AnAdapterDoesNotHideTheFunctionsBesideIt()
    {
        var output = TwoStyles.Inside("namespace P; public class Bed { }", Prefix + """
            [assembly: NativeProjectAssembly(typeof(P.Bed))]
            public static class Tools { [NativeExport("park_water")] public static int Water() => 1; public static int Rake() => 2; }
            """);
        Assert.Empty(output.Errors);
        Assert.Contains("park_water(", output.Header);
        Assert.Contains("park_tools_rake(", output.Header);
        Assert.DoesNotContain("park_tools_water(", output.Header);
    }

    [Fact]
    public void CommentsReachTheHeaderInBothStyles()
    {
        var (inside, outside) = Both("""
            namespace P;
            /// <summary>When it opens.</summary>
            public enum Hours { Day }
            public class Bed<T>
            {
                /// <summary>Counts the <see cref="Hours"/> of sun.</summary>
                public int Sun(Hours hours) => 1;
                /// <summary>What grows here.</summary>
                public T Plant => default!;
            }
            """, "[assembly: NativeProject(typeof(P.Bed<int>), \"park_bed\")]");
        foreach (string comment in new[] { "/** When it opens. */", "/** Counts the Hours of sun. */", "/** What grows here. */" })
            Assert.Contains(comment, inside.Header);
        inside.AssertSame(outside);
    }

    /// <summary>These are names for the generator's own variables, or parameters that every function already has.</summary>
    [Theory]
    [InlineData("self")]
    [InlineData("mark")]
    [InlineData("exception")]
    [InlineData("error")]
    [InlineData("result")]
    [InlineData("handle")]
    [InlineData("returned")]
    [InlineData("receiver")]
    public void ParametersMayHaveAnyName(string name)
    {
        var (inside, outside) = Both($"namespace P; public class Bed {{ public Bed? Plant(Bed? {name}) => {name}; public int Water(int {name}) => {name}; public static int Rake(string {name}) => {name}.Length; }}",
            "[assembly: NativeProject(typeof(P.Bed), \"park_bed\")]");
        Assert.Empty(inside.Errors);
        foreach (string function in new[] { "plant", "water", "rake" }) Assert.Contains($"park_bed_{function}(", inside.Header);
        inside.AssertSame(outside);
    }

    /// <summary>Only the inside style can reach internal types. The compiler says so from outside.</summary>
    [Fact]
    public void OnlyTheInsideStyleReachesInternalTypes()
    {
        var (inside, outside) = Both("namespace P; internal class Shed { public int Tools => 4; }", "[assembly: NativeProject(typeof(P.Shed), \"park_shed\")]");
        Assert.Empty(inside.Errors);
        Assert.Contains("park_shed_get_tools(", inside.Header);
        Assert.Contains(outside.Errors, error => error.StartsWith("CS0122", StringComparison.Ordinal) && error.Contains("Shed"));
    }

    /// <summary>Callbacks need an attribute on the parameter. A library that does not know about C cannot have it, so it needs an adapter.</summary>
    [Fact]
    public void OnlyTheInsideStyleCanMarkACallbackOnTheLibraryItself()
    {
        const string library = "using Rowles.NativeABI.Attributes; namespace P; public class Bed { public int Each([NativeSynchronous] Func<int, int> visit) => visit(1); }";
        const string contract = Prefix + "[assembly: NativeProject(typeof(P.Bed), \"park_bed\")]";
        Assert.Contains("park_bed_each(", TwoStyles.Inside(library, contract).Header);
        var outside = TwoStyles.Outside(library.Replace("[NativeSynchronous] ", "").Replace("using Rowles.NativeABI.Attributes; ", ""), contract, reference: true);
        Assert.DoesNotContain("park_bed_each(", outside.Header);
        Assert.Contains("callback", outside.Skipped);
    }

    /// <summary>A library with a C API of its own can also be wrapped by another project. The two APIs stay apart.</summary>
    [Fact]
    public void ALibraryWithItsOwnApiCanBeWrappedAgain()
    {
        const string library = "namespace P; public class Bed { public int Roses => 3; }";
        var inner = TwoStyles.Inside(library, Prefix + "[assembly: NativeProject(typeof(P.Bed), \"park_bed\")] public static class Tools { [NativeExport(\"park_rake\")] public static int Rake() => 2; }");
        Assert.Empty(inner.Errors);
        var outer = TwoStyles.Around(inner, "using Rowles.NativeABI.Attributes; [assembly: NativeLibrary(\"town\")] [assembly: NativeProjectAssembly(typeof(P.Bed))]");
        Assert.Empty(outer.Errors);
        Assert.Contains("town_bed_get_roses(", outer.Header);
        // The other library exports this under its own name. Here it is a public function like any other.
        Assert.Contains("town_tools_rake(", outer.Header);
        Assert.DoesNotContain("park_", outer.Header);
    }
}
