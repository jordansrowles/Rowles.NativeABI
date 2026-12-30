using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Rowles.NativeABI.Generator.Model;

/// <summary>One thing that C can call: a method, or one half of a property, an indexer or a field.</summary>
internal sealed class Callable
{
    /// <summary>The member that the comment and the lock file are about.</summary>
    public ISymbol Symbol;
    /// <summary>Tells the parts of one type apart in the lock file.</summary>
    public string Id;
    /// <summary>What comes after the name of the type in C, unless another member has that name.</summary>
    public string Name;
    public IReadOnlyList<Input> Inputs;
    /// <summary>Null if there is no result.</summary>
    public ITypeSymbol Result;
    public bool IsStatic, IsConstructor, IsGeneric;
    /// <summary>Whether C owns an object that this returns, if nobody says otherwise. A property only shows what another object has.</summary>
    public bool Owns = true;
    /// <summary>Writes the call in C#, from the object or type before the dot and the arguments.</summary>
    public Func<string, IReadOnlyList<string>, string> Call;

    public static Callable Method(IMethodSymbol method, string name = null) => new Callable
    {
        Symbol = method,
        Id = method.GetDocumentationCommentId(),
        Name = name ?? TypeMapper.Snake(method.Name),
        Inputs = method.Parameters.Select(p => new Input(p)).ToArray(),
        Result = method.ReturnsVoid ? null : method.ReturnType,
        IsStatic = method.IsStatic,
        IsConstructor = method.MethodKind == MethodKind.Constructor,
        IsGeneric = method.IsGenericMethod,
        Call = (target, arguments) => target + ".@" + method.Name + "(" + string.Join(", ", arguments) + ")"
    };

    /// <summary>Lists what C can do with a member. Nothing, if there is no C form for it.</summary>
    public static IEnumerable<Callable> Parts(ISymbol member)
    {
        switch (member)
        {
            case IPropertySymbol property: return Property(property);
            case IFieldSymbol { IsConst: false } field: return Field(field);
            case IMethodSymbol { MethodKind: MethodKind.Constructor } constructor:
                // Otherwise a copy could take the name that the constructor of a type usually has.
                bool copies = constructor.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(constructor.Parameters[0].Type, constructor.ContainingType);
                var made = Method(constructor, copies ? "new_copy" : "new");
                made.Result = constructor.ContainingType;
                made.Call = (_, arguments) => "new " + TypeMapper.Cs(constructor.ContainingType) + "(" + string.Join(", ", arguments) + ")";
                return new[] { made };
            case IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } method:
                var called = Operator(method);
                return called == null ? Array.Empty<Callable>() : new[] { called };
            case IMethodSymbol method: return new[] { Method(method) };
            default: return Array.Empty<Callable>();
        }
    }

    private static IEnumerable<Callable> Property(IPropertySymbol property)
    {
        string name = TypeMapper.Snake(property.MetadataName.Split('.').Last());
        string At(string target, IEnumerable<string> arguments) => property.IsIndexer ? target + "[" + string.Join(", ", arguments) + "]" : target + ".@" + property.Name;
        if (property.GetMethod is { DeclaredAccessibility: Accessibility.Public } getter)
        {
            var read = Method(getter, "get_" + name);
            read.Owns = false;
            read.Call = At;
            yield return read;
        }
        if (property.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } setter && (property.IsStatic || property.ContainingType.IsReferenceType))
        {
            var write = Method(setter, "set_" + name);
            write.Call = (target, arguments) => At(target, arguments.Take(arguments.Count - 1)) + " = " + arguments[arguments.Count - 1];
            yield return write;
        }
    }

    private static IEnumerable<Callable> Field(IFieldSymbol field)
    {
        string id = field.GetDocumentationCommentId(), name = TypeMapper.Snake(field.Name);
        yield return new Callable
        {
            Symbol = field, Id = id, Name = "get_" + name, Inputs = Array.Empty<Input>(), Result = field.Type, IsStatic = field.IsStatic, Owns = false,
            Call = (target, _) => target + ".@" + field.Name
        };
        // C has a copy of a struct, so a change to it would be lost.
        if (field.IsReadOnly || !field.IsStatic && field.ContainingType.IsValueType) yield break;
        yield return new Callable
        {
            Symbol = field, Id = id + "=", Name = "set_" + name, Inputs = new[] { new Input("value", field.Type, field.NullableAnnotation == NullableAnnotation.Annotated) }, IsStatic = field.IsStatic,
            Call = (target, arguments) => target + ".@" + field.Name + " = " + arguments[0]
        };
    }

    private static readonly Dictionary<string, string> s_operators = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["op_Addition"] = "+", ["op_Subtraction"] = "-", ["op_Multiply"] = "*", ["op_Division"] = "/", ["op_Modulus"] = "%",
        ["op_BitwiseAnd"] = "&", ["op_BitwiseOr"] = "|", ["op_ExclusiveOr"] = "^",
        ["op_LeftShift"] = "<<", ["op_RightShift"] = ">>", ["op_UnsignedRightShift"] = ">>>",
        ["op_Equality"] = "==", ["op_Inequality"] = "!=", ["op_LessThan"] = "<", ["op_GreaterThan"] = ">", ["op_LessThanOrEqual"] = "<=", ["op_GreaterThanOrEqual"] = ">=",
        ["op_UnaryPlus"] = "+", ["op_UnaryNegation"] = "-", ["op_LogicalNot"] = "!", ["op_OnesComplement"] = "~"
    };

    private static Callable Operator(IMethodSymbol method)
    {
        // C# only lets an expression call an operator, so these need one. Others, such as ++, have no simple one.
        if (method.Parameters.Any(p => p.RefKind is not (RefKind.None or RefKind.In))) return null;
        if (method.MethodKind == MethodKind.Conversion)
        {
            if (method.Name is not ("op_Implicit" or "op_Explicit")) return null;
            bool from = SymbolEqualityComparer.Default.Equals(method.ReturnType, method.ContainingType);
            var converted = Method(method, from ? "from_" + TypeMapper.TypeName(method.Parameters[0].Type) : "to_" + TypeMapper.TypeName(method.ReturnType));
            converted.Call = (_, arguments) => "(" + TypeMapper.Cs(method.ReturnType) + ")(" + arguments[0] + ")";
            return ByValue(converted);
        }
        if (!s_operators.TryGetValue(method.Name, out var sign)) return null;
        var called = Method(method);
        called.Call = (_, arguments) => arguments.Count == 1 ? sign + "(" + arguments[0] + ")" : "(" + arguments[0] + ") " + sign + " (" + arguments[1] + ")";
        return ByValue(called);
    }

    /// <summary>An operator never needs the word "in" where it is used.</summary>
    private static Callable ByValue(Callable called)
    {
        called.Inputs = called.Inputs.Select(p => p.RefKind == RefKind.None ? p : new Input(p.Name, p.Type, p.Optional)).ToArray();
        return called;
    }
}
