using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>The XML file with the comments of a referenced library.</summary>
internal sealed class Documentation(string assembly, string content) : AdditionalText
{
    public string Assembly => assembly;
    public override string Path => assembly + ".xml";
    public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content, Encoding.UTF8);
}
