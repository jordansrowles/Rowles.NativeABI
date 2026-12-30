using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Rowles.NativeABI.Generator;

/// <summary>
/// The comments of referenced libraries, from the XML files beside them. A library that is wrapped from outside
/// gets the same comments in its C header as one that has the attributes itself.
/// </summary>
internal sealed class LibraryDocumentation
{
    public static readonly LibraryDocumentation None = new LibraryDocumentation(ImmutableArray<(AdditionalText, string)>.Empty);

    private readonly ImmutableArray<(AdditionalText File, string Assembly)> _files;
    private readonly Dictionary<string, Dictionary<string, string>> _members = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

    public LibraryDocumentation(ImmutableArray<(AdditionalText File, string Assembly)> files) => _files = files;

    public string Find(ISymbol symbol)
    {
        var assembly = symbol.ContainingAssembly?.Name;
        var id = symbol.OriginalDefinition.GetDocumentationCommentId();
        if (assembly == null || id == null) return "";
        if (!_members.TryGetValue(assembly, out var members)) _members[assembly] = members = Read(assembly);
        return members.TryGetValue(id, out var xml) ? xml : "";
    }

    private Dictionary<string, string> Read(string assembly)
    {
        var members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (file, _) in _files.Where(item => item.Assembly.Equals(assembly, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                foreach (var member in XDocument.Parse(file.GetText()?.ToString() ?? "").Descendants("member"))
                    if (member.Attribute("name")?.Value is string name) members[name] = member.ToString();
            }
            catch (XmlException) { /* Comments only help the reader, so a damaged file must not stop the build. */ }
        }
        return members;
    }
}
