using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Rowles.NativeABI.Generator.Model;

namespace Rowles.NativeABI.Generator;

/// <summary>Decides which public types and members can be exported. Everything else has a reason, which the report shows.</summary>
internal static class Candidates
{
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
    internal static IEnumerable<(ISymbol Member, string Id, string Reason)> Members(INamedTypeSymbol type, Dictionary<ITypeSymbol, string> handles, bool selected = false)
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
            if (TypeMapper.IsFramework(t.ContainingAssembly) && !(own && selected))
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
                yield return (member, member.GetDocumentationCommentId(), Reason(member, type));
            }
        }
    }

    private static IEnumerable<(ISymbol, string, string)> Parts(IPropertySymbol property)
    {
        if (IsAlreadyThere(property.OverriddenProperty)) yield break;
        var reason = Withdrawn(property) ?? (IsStaticVirtual(property) ? "static interface member" : null);
        if (reason != null)
        {
            yield return (property, property.GetDocumentationCommentId(), reason);
            yield break;
        }
        yield return (property, null, null);
        if (property.SetMethod is not { DeclaredAccessibility: Accessibility.Public } setter) yield break;
        reason = setter.IsInitOnly ? "init-only setter" : property.IsStatic || property.ContainingType.IsReferenceType ? null : "setter of a struct";
        if (reason != null) yield return (property, setter.GetDocumentationCommentId(), reason);
    }

    /// <summary>Whether somebody could look for the member in the C API and not find it.</summary>
    private static bool Matters(ISymbol member, INamedTypeSymbol type, bool own)
    {
        if (member is IFieldSymbol or IEventSymbol) return true;
        if (!(member is IMethodSymbol method)) return false;
        switch (method.MethodKind)
        {
            // A struct always has one without parameters, which gives the same as no struct at all.
            case MethodKind.Constructor: return own && !(type.IsValueType && method.IsImplicitlyDeclared);
            case MethodKind.UserDefinedOperator:
            case MethodKind.Conversion: return !IsWrittenByCompiler(method);
            // The others belong to a property or an event.
            case MethodKind.Ordinary: break;
            default: return false;
        }
        // Such as the copy method of a record. No C# program can call it by name.
        if (!method.CanBeReferencedByName) return false;
        // The free function calls these.
        if (method.Name is "Dispose" or "DisposeAsync" && !method.IsStatic && method.Parameters.Length == 0 && type.AllInterfaces.Any(IsDisposable)) return false;
        return !IsWrittenByCompiler(method) && !IsAlreadyThere(method.OverriddenMethod);
    }

    private static string Reason(ISymbol member, INamedTypeSymbol type)
    {
        if (Withdrawn(member) is string withdrawn) return withdrawn;
        if (member is IFieldSymbol) return null;
        if (member is IEventSymbol) return "event";
        var method = (IMethodSymbol)member;
        if (IsStaticVirtual(method)) return "static interface member";
        if (method.MethodKind == MethodKind.Constructor) return type.IsAbstract ? "constructor of an abstract class" : null;
        return Callable.Parts(method).Any() ? null : "operator";
    }

    /// <summary>An override of a member of the library has nothing to add, because its base type has the function already.</summary>
    private static bool IsAlreadyThere(ISymbol overridden)
    {
        for (; overridden != null && !TypeMapper.IsFramework(overridden.ContainingAssembly); overridden = overridden is IMethodSymbol m ? m.OverriddenMethod : ((IPropertySymbol)overridden).OverriddenProperty)
            if (!IsWrittenByCompiler(overridden)) return true;
        return false;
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

    /// <summary>The compiler writes these for a record. It also writes the methods of an extension block, but somebody asked for those.</summary>
    private static bool IsWrittenByCompiler(ISymbol member) => !member.ContainingType.IsStatic
        && member.Name is "ToString" or "GetHashCode" or "Equals" or "Deconstruct" or "op_Equality" or "op_Inequality"
        && (member.IsImplicitlyDeclared || member.GetAttributes().Any(a => a.AttributeClass?.Name == "CompilerGeneratedAttribute"));
}
