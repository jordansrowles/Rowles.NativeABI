using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Rowles.NativeABI.Generator.Model;

/// <summary>Something that a function takes. It is usually a C# parameter, but setting a field also needs one.</summary>
internal sealed class Input
{
    private readonly ImmutableArray<AttributeData> _attributes = ImmutableArray<AttributeData>.Empty;

    public Input(IParameterSymbol parameter)
    {
        Name = parameter.Name;
        Type = parameter.Type;
        RefKind = parameter.RefKind;
        // Such as "bool TryGet(string key, [MaybeNullWhen(false)] out string value)".
        Optional = parameter.NullableAnnotation == NullableAnnotation.Annotated
            || RefKind == RefKind.Out && parameter.GetAttributes().Any(a => a.AttributeClass?.Name is "MaybeNullAttribute" or "MaybeNullWhenAttribute");
        HasDefault = parameter.HasExplicitDefaultValue;
        Default = HasDefault ? parameter.ExplicitDefaultValue : null;
        _attributes = parameter.GetAttributes();
    }

    public Input(string name, ITypeSymbol type, bool optional)
    {
        Name = name;
        Type = type;
        Optional = optional;
    }

    public string Name { get; }
    public ITypeSymbol Type { get; }
    public RefKind RefKind { get; }
    /// <summary>Gets whether it can be null.</summary>
    public bool Optional { get; }
    public bool HasDefault { get; }
    public object Default { get; }

    public bool Has(string attribute)
    {
        foreach (var data in _attributes)
            if (data.AttributeClass?.ToDisplayString() == "Rowles.NativeABI.Attributes." + attribute) return true;
        return false;
    }
}
