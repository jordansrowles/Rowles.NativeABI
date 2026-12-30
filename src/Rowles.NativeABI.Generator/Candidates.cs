using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Rowles.NativeABI.Generator;

/// <summary>Decides which public types and members can be exported. Everything else has a reason, which the report shows.</summary>
internal static class Candidates
{
    private const string DotNet = "overrides a member of .NET";

    /// <returns>Why a whole-assembly projection leaves the type out, or null.</returns>
    internal static string Reason(INamedTypeSymbol type, Compilation compilation)
    {
        if (type.IsRefLikeType) return "ref struct";
        if (type.IsGenericType) return "generic type";
        if (type.IsValueType && !type.IsReadOnly) return "writable struct";
        if (type.BaseType?.Name == nameof(Attribute)) return "attribute";
        // The code that calls it could not say which of them it means.
        if (compilation.GetTypesByMetadataName(MetadataName(type)).Count(t => compilation.IsSymbolAccessibleWithin(t, compilation.Assembly)) > 1) return "type that another library has too";
        if (!CanBeArgument(type)) return "interface with static abstract members";
        return Withdrawn(type) is string withdrawn ? withdrawn + " type" : null;
    }

    /// <summary>Whether the type can be a type argument, which every handle needs.</summary>
    internal static bool CanBeArgument(INamedTypeSymbol type) => type.TypeKind != TypeKind.Interface ||
        !type.AllInterfaces.Add(type).Any(i => i.GetMembers().Any(m => m.IsStatic && m.IsAbstract));

    /// <summary>Lists every public member. Those with a reason are left out, and a property can be here for each of its halves.</summary>
    internal static IEnumerable<(ISymbol Member, string Id, string Reason)> Members(INamedTypeSymbol type, Dictionary<ITypeSymbol, string> handles)
    {
        if (type.TypeKind == TypeKind.Interface)
            foreach (var inherited in type.AllInterfaces.Where(i => !handles.ContainsKey(i) && !IsDisposable(i)))
                yield return (inherited, null, "members of " + inherited.ToDisplayString());
        for (var t = type; t != null && t.SpecialType != SpecialType.System_Object && t.SpecialType != SpecialType.System_ValueType; t = t.BaseType)
        {
            if (t.IsStatic && t.TypeKind != TypeKind.Class) yield break;
            bool own = SymbolEqualityComparer.Default.Equals(t, type);
            // A projected base type already exports its own members; the derived handle is accepted there.
            if (!own && handles.ContainsKey(t)) yield break;
            if (TypeMapper.IsFramework(t.ContainingAssembly))
            {
                yield return (t, null, "members of " + t.ToDisplayString());
                yield break;
            }
            foreach (var member in t.GetMembers().Where(m => m.DeclaredAccessibility == Accessibility.Public))
            {
                if (member is IPropertySymbol property)
                {
                    foreach (var part in Parts(property)) yield return part;
                    continue;
                }
                if (!Matters(member, type, own)) continue;
                var reason = Reason(member, type);
                // The compiler writes some members of a record, and nobody misses those.
                if (reason == null || !IsWrittenByCompiler(member)) yield return (member, member.GetDocumentationCommentId(), reason);
            }
        }
    }

    private static IEnumerable<(ISymbol, string, string)> Parts(IPropertySymbol property)
    {
        var reason = Withdrawn(property) ?? (IsStaticVirtual(property) ? "static interface member" : property.IsIndexer ? "indexer" : null);
        if (reason == null && property.IsOverride)
        {
            var first = property;
            while (first.OverriddenProperty != null) first = first.OverriddenProperty;
            // An override of a member of the library is already there, on its base type.
            if (!TypeMapper.IsFramework(first.ContainingAssembly)) yield break;
            reason = DotNet;
        }
        if (reason != null)
        {
            yield return (property, property.GetDocumentationCommentId(), reason);
            yield break;
        }
        yield return (property, null, null);
        if (property.SetMethod is not { DeclaredAccessibility: Accessibility.Public } setter) yield break;
        reason = setter.IsInitOnly ? "init-only setter" : property.IsStatic ? "setter of a static property" : property.ContainingType.IsReferenceType ? null : "setter of a struct";
        if (reason != null) yield return (property, setter.GetDocumentationCommentId(), reason);
    }

    /// <summary>Whether somebody could look for the member in the C API and not find it.</summary>
    private static bool Matters(ISymbol member, INamedTypeSymbol type, bool own)
    {
        if (member is IFieldSymbol or IEventSymbol) return true;
        if (!(member is IMethodSymbol method)) return false;
        switch (method.MethodKind)
        {
            case MethodKind.Constructor: return own;
            case MethodKind.UserDefinedOperator:
            case MethodKind.Conversion: return true;
            // The others belong to a property or an event.
            case MethodKind.Ordinary: break;
            default: return false;
        }
        // Such as the copy method of a record. No C# program can call it by name.
        if (!method.CanBeReferencedByName) return false;
        // The free function calls these.
        if (method.Name is "Dispose" or "DisposeAsync" && !method.IsStatic && method.Parameters.Length == 0 && type.AllInterfaces.Any(IsDisposable)) return false;
        return !method.IsOverride || TypeMapper.IsFramework(First(method).ContainingAssembly);
    }

    private static string Reason(ISymbol member, INamedTypeSymbol type)
    {
        if (Withdrawn(member) is string withdrawn) return withdrawn;
        if (member is IFieldSymbol field) return field.IsConst ? "constant" : "field";
        if (member is IEventSymbol) return "event";
        var method = (IMethodSymbol)member;
        if (IsStaticVirtual(method)) return "static interface member";
        if (method.MethodKind == MethodKind.Constructor)
        {
            if (type.IsAbstract) return "constructor of an abstract class";
            if (type.IsValueType && method.Parameters.Length == 0) return "constructor of a struct without parameters";
            return method.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type) ? "copy constructor" : null;
        }
        if (method.MethodKind != MethodKind.Ordinary) return "operator";
        if (method.IsOverride) return DotNet;
        return method.Name switch
        {
            "Equals" or "GetHashCode" or "ToString" => "has the name of a member that every .NET object has",
            "Dispose" or "DisposeAsync" => "has the name of a member that the free function calls",
            "Deconstruct" => "deconstruction",
            _ => null
        };
    }

    private static IMethodSymbol First(IMethodSymbol method)
    {
        while (method.OverriddenMethod != null) method = method.OverriddenMethod;
        return method;
    }

    private static string Withdrawn(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
            if (attribute.AttributeClass?.Name is "ObsoleteAttribute") return "obsolete";
            else if (attribute.AttributeClass?.Name is "ExperimentalAttribute") return "experimental";
        return null;
    }

    private static string MetadataName(INamedTypeSymbol type) => type.ContainingType != null ? MetadataName(type.ContainingType) + "+" + type.MetadataName
        : type.ContainingNamespace.IsGlobalNamespace ? type.MetadataName : type.ContainingNamespace.ToDisplayString() + "." + type.MetadataName;

    private static bool IsDisposable(INamedTypeSymbol type) => type.ToDisplayString() is "System.IDisposable" or "System.IAsyncDisposable";

    /// <summary>C# can call a static member of an interface that types implement only through a type parameter.</summary>
    private static bool IsStaticVirtual(ISymbol member) => member.IsStatic && (member.IsAbstract || member.IsVirtual);

    private static bool IsWrittenByCompiler(ISymbol member) => member.IsImplicitlyDeclared
        || member.GetAttributes().Any(a => a.AttributeClass?.Name == "CompilerGeneratedAttribute");
}
