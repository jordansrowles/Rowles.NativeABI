using Microsoft.CodeAnalysis;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>What the generator made for one library in one of the two ways.</summary>
internal sealed record StyleOutput(string Header, string Lock, string Manifest, string Skipped, string Report, string Hash, string[] Errors, Compilation Compilation)
{
    /// <summary>Requires the same C API, or the same reasons for having none.</summary>
    /// <remarks>The names of the two assemblies may differ in the manifest, and so may its binding hash. Nothing else may.</remarks>
    public void AssertSame(StyleOutput other, string because = "")
    {
        void Same(string what, string left, string right)
        {
            if (left == right) return;
            string[] first = left.Split('\n'), second = right.Split('\n');
            Assert.Fail($"{what} differs. {because}\nInside only:\n{string.Join("\n", first.Except(second).Take(10))}\nOutside only:\n{string.Join("\n", second.Except(first).Take(10))}");
        }
        Same("The list of errors", string.Join("\n", Errors), string.Join("\n", other.Errors));
        Same("The header", Header, other.Header);
        Same("The lock", Lock, other.Lock);
        Same("The list of skipped members", Skipped, other.Skipped);
        Same("The report", Report, other.Report);
        if (Errors.Length != 0) return;
        Same("The manifest", Manifest.Replace(TwoStyles.Wrapper + ":", TwoStyles.Library + ":"), other.Manifest.Replace(TwoStyles.Wrapper + ":", TwoStyles.Library + ":"));
        Assert.Equal(Hash, other.Hash);
    }
}
