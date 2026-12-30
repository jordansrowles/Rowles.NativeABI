using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>The settings that MSBuild passes to the generator.</summary>
internal sealed class StyleOptions(bool frozen) : AnalyzerConfigOptionsProvider
{
    public override AnalyzerConfigOptions GlobalOptions { get; } =
        new Values(new() { ["build_property.NativeABIMode"] = frozen ? "Frozen" : "Discovery" });

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => textFile is Documentation documentation
        ? new Values(new() { ["build_metadata.AdditionalFiles.NativeABIDocumentation"] = documentation.Assembly })
        : GlobalOptions;

    private sealed class Values(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
    }
}
