using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Rowles.NativeABI.Generator.Model;

namespace Rowles.NativeABI.Generator;

/// <summary>Decides how managed types cross the C boundary. Returns a reason instead of guessing when they cannot.</summary>
internal sealed class TypeMapper
{
    public static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat;
    private readonly Dictionary<ITypeSymbol, string> _handles;
    private readonly Dictionary<ITypeSymbol, (string Name, bool Sized)> _structs;
    public readonly SortedDictionary<string, INamedTypeSymbol> UsedEnums = new SortedDictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
    public readonly Dictionary<string, (bool? Owns, string Meaning)> Contracts = new Dictionary<string, (bool?, string)>();
    /// <summary>The types that each close function must accept.</summary>
    public readonly Dictionary<string, List<INamedTypeSymbol>> Closers = new Dictionary<string, List<INamedTypeSymbol>>(StringComparer.Ordinal);
    /// <summary>A word left out of C type names.</summary>
    public string Strip;
    /// <summary>Every type that something disposable derives from or implements.</summary>
    public HashSet<ITypeSymbol> DisposableBases = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
    public LibraryDocumentation Documentation = LibraryDocumentation.None;
    public readonly string Prefix;
    public readonly HashSet<string> Dependencies = new HashSet<string>(StringComparer.Ordinal);
    public readonly Dictionary<string, string> PinnedEnums = new Dictionary<string, string>(StringComparer.Ordinal);
    public readonly SortedSet<string> UsedHandles = new SortedSet<string>(StringComparer.Ordinal);
    /// <summary>C names that no enum may take, and those of the functions so far.</summary>
    public readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.Ordinal), Functions = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> _newEnums = new List<string>(), _newHandles = new List<string>();

    public TypeMapper(string prefix, Dictionary<ITypeSymbol, string> handles, Dictionary<ITypeSymbol, (string, bool)> structs)
    {
        Prefix = prefix + "_";
        _handles = handles;
        _structs = structs;
        Reserved.UnionWith(handles.Values);
        Reserved.UnionWith(structs.Values.Select(s => s.Item1));
        Reserved.Add(Prefix + "object");
        Reserved.Add(Prefix + "status");
    }

    /// <summary>Starts another export, which must be followed by Reject if it cannot be made.</summary>
    public void Begin()
    {
        Dependencies.Clear();
        _newEnums.Clear();
        _newHandles.Clear();
    }

    /// <summary>Uses the handle of an operation, and returns its C type.</summary>
    public string Operation()
    {
        UseHandle(Prefix + "operation");
        return Prefix + "operation*";
    }

    /// <summary>Whether a value can go into an operation or come out of it. Text is copied, and nothing else refers to memory or needs releasing.</summary>
    public bool IsPlainValue(ITypeSymbol t) => t.SpecialType is SpecialType.System_String || t.ToDisplayString() is "System.Guid" or "System.TimeSpan"
        || t.SpecialType != SpecialType.System_IntPtr && t.TypeKind != TypeKind.Pointer && TryPlain(t, out _, out _)
        || t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n && IsPlainValue(n.TypeArguments[0]);

    /// <summary>Forgets the types that only the rejected export used.</summary>
    public void Reject()
    {
        foreach (var name in _newEnums) UsedEnums.Remove(name);
        foreach (var name in _newHandles) UsedHandles.Remove(name);
    }

    public bool IsTypeName(string name) => Reserved.Contains(name) || UsedEnums.ContainsKey(name);

    public static string Cs(ITypeSymbol t) => t.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(Full);

    /// <summary>The name of a type as part of the name of a function.</summary>
    public static string TypeName(ITypeSymbol t) => t is IArrayTypeSymbol a ? TypeName(a.ElementType) + "_array"
        : t is INamedTypeSymbol n && n.IsGenericType ? Snake(n.Name) + "_" + string.Join("_", n.TypeArguments.Select(TypeName)) : Snake(t.Name);

    public static string Snake(string name)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '_' || c == '.' || c == '`' || c == '<' || c == '>') { if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_'); continue; }
            bool boundary = i > 0 && char.IsUpper(c) && (!char.IsUpper(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])));
            if (boundary && sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>Plain values that are the same bits on both sides.</summary>
    public bool TryPlain(ITypeSymbol t, out string c, out string cs)
    {
        c = null; cs = null;
        switch (t.SpecialType)
        {
            case SpecialType.System_Boolean: c = "bool"; cs = "byte"; return true;
            case SpecialType.System_SByte: c = "int8_t"; cs = "sbyte"; return true;
            case SpecialType.System_Byte: c = "uint8_t"; cs = "byte"; return true;
            case SpecialType.System_Int16: c = "int16_t"; cs = "short"; return true;
            case SpecialType.System_UInt16: c = "uint16_t"; cs = "ushort"; return true;
            case SpecialType.System_Char: c = "uint16_t"; cs = "ushort"; return true;
            case SpecialType.System_Int32: c = "int32_t"; cs = "int"; return true;
            case SpecialType.System_UInt32: c = "uint32_t"; cs = "uint"; return true;
            case SpecialType.System_Int64: c = "int64_t"; cs = "long"; return true;
            case SpecialType.System_UInt64: c = "uint64_t"; cs = "ulong"; return true;
            case SpecialType.System_Single: c = "float"; cs = "float"; return true;
            case SpecialType.System_Double: c = "double"; cs = "double"; return true;
            case SpecialType.System_UIntPtr: c = "size_t"; cs = "nuint"; return true;
            case SpecialType.System_IntPtr: c = "void*"; cs = "nint"; return true;
        }
        if (t.TypeKind == TypeKind.Enum)
        {
            var e = (INamedTypeSymbol)t;
            if (!TryPlain(e.EnumUnderlyingType, out _, out cs)) return false;
            c = EnumName(e);
            if (c == null) return false;
            if (!UsedEnums.ContainsKey(c)) _newEnums.Add(c);
            UsedEnums[c] = e;
            Dependencies.Add(c);
            return true;
        }
        return false;
    }

    /// <summary>A name that belongs to this enum alone, or null if every name it could have belongs to another type.</summary>
    private string EnumName(INamedTypeSymbol e)
    {
        bool Own(string name) => UsedEnums.TryGetValue(name, out var other) && SymbolEqualityComparer.Default.Equals(other, e);
        bool Free(string name) => !UsedEnums.ContainsKey(name) && !Reserved.Contains(name) && !Functions.Contains(name);
        if (PinnedEnums.TryGetValue(e.GetDocumentationCommentId(), out var pinned))
            return Own(pinned) || !UsedEnums.ContainsKey(pinned) ? pinned : null;
        var plain = Plain(e, Strip);
        // The support code's own enums are Native* in C#; C does not need the word.
        if (e.ContainingNamespace.ToDisplayString() == "Rowles.NativeABI.Runtime" && plain.StartsWith("Native", StringComparison.Ordinal))
            return Prefix + Snake(plain.Substring(6));
        var names = Names(Prefix, e, plain).ToList();
        return names.FirstOrDefault(Own) ?? names.FirstOrDefault(Free);
    }

    /// <summary>The short C name of a type, then longer ones with more and more of its namespace.</summary>
    public static IEnumerable<string> Names(string prefix, INamedTypeSymbol type, string plain)
    {
        yield return prefix + Snake(plain);
        var space = "";
        for (var n = type.ContainingNamespace; n is { IsGlobalNamespace: false }; n = n.ContainingNamespace)
        {
            space = n.Name + "_" + space;
            yield return prefix + Snake(space + plain);
        }
    }

    public static string Nested(INamedTypeSymbol t) => t.ContainingType is null ? t.Name : Nested(t.ContainingType) + "_" + t.Name;

    public static string Plain(INamedTypeSymbol t, string strip)
    {
        var name = Nested(t);
        var rest = string.IsNullOrEmpty(strip) ? name : name.Replace(strip, "");
        return rest.Length > 0 && char.IsLetter(rest[0]) ? rest : name;
    }

    /// <summary>
    /// Whether .NET itself has this assembly. The name alone does not show that: anyone can call a library System.Something,
    /// and it is checked like any other library.
    /// </summary>
    public static bool IsFramework(IAssemblySymbol assembly) => assembly != null
        && (assembly.Name is "System" or "mscorlib" or "netstandard" || assembly.Name.StartsWith("System.", StringComparison.Ordinal))
        && string.Concat(assembly.Identity.PublicKeyToken.Select(b => b.ToString("x2"))) is "7cec85d7bea7798e" or "b03f5f7f11d50a3a" or "b77a5c561934e089" or "cc7b13ffcd2ddd51";

    public static bool Disposes(ITypeSymbol t) => t.AllInterfaces.Concat(new[] { t }).Any(i => i.Name == "IDisposable" || i.Name == "IAsyncDisposable");

    /// <summary>
    /// Whether freeing a handle to this type could dispose something. If not, owned and borrowed mean the same.
    /// The assemblies of .NET are not scanned, so their types count as disposable unless they are sealed and plainly are not.
    /// </summary>
    public bool CanDispose(ITypeSymbol t) => Disposes(t)
        || t is INamedTypeSymbol { IsSealed: false, IsValueType: false } && (IsFramework(t.ContainingAssembly) || DisposableBases.Contains(t.OriginalDefinition));

    private string ToManaged(ITypeSymbol t, string expression)
    {
        if (t.SpecialType == SpecialType.System_Boolean) return "(" + expression + " != 0)";
        if (t.SpecialType == SpecialType.System_Char) return "(char)" + expression;
        return t.TypeKind == TypeKind.Enum ? "global::Rowles.NativeABI.Runtime.NativeEnums.From_" + EnumName((INamedTypeSymbol)t) + "(" + expression + ")" : expression;
    }

    private string FromManaged(ITypeSymbol t, string expression)
    {
        if (t.SpecialType == SpecialType.System_Boolean) return "(byte)(" + expression + " ? 1 : 0)";
        if (t.SpecialType == SpecialType.System_Char) return "(ushort)" + expression;
        return t.TypeKind == TypeKind.Enum ? "global::Rowles.NativeABI.Runtime.NativeEnums.To_" + EnumName((INamedTypeSymbol)t) + "(" + expression + ")" : expression;
    }

    private void UseHandle(string name)
    {
        if (UsedHandles.Add(name)) _newHandles.Add(name);
        Dependencies.Add(name);
    }

    private bool TryHandle(ITypeSymbol t, out string c)
    {
        if (t.SpecialType == SpecialType.System_Object) c = Prefix + "object";
        else if (!_handles.TryGetValue(t.WithNullableAnnotation(NullableAnnotation.None), out c)) return false;
        UseHandle(c);
        return true;
    }

    /// <summary>Lists are always copied into a list handle of their own, so only these can alias a managed object.</summary>
    public bool IsHandle(ITypeSymbol t) => t.SpecialType == SpecialType.System_Object || _handles.ContainsKey(t);

    /// <summary>A list handle owns only its own copy of the list. Nobody would dispose items that have no other owner.</summary>
    public bool IsListOfDisposables(ITypeSymbol t) =>
        !_handles.ContainsKey(t) && TryElement(t, out var element, out _) && IsHandle(element) && CanDispose(element);

    /// <summary>What an item of a buffer or list is. char and ushort have one C type, but only one of them is text.</summary>
    private static string Item(ITypeSymbol t, string c) =>
        (t.NullableAnnotation == NullableAnnotation.Annotated ? "optional " : "") + (t.SpecialType == SpecialType.System_String ? "text" : IsUtf16(t) ? "UTF-16 units" : c);

    public static bool IsUtf16Input(ITypeSymbol t) => TryElement(t, out var element, out _) && element.SpecialType == SpecialType.System_Char
        && t.ToDisplayString() is not ("System.ReadOnlySpan<char>" or "System.ReadOnlyMemory<char>");

    public static bool IsUtf16(ITypeSymbol t) => t.SpecialType == SpecialType.System_Char
        || t is INamedTypeSymbol n && n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T && IsUtf16(n.TypeArguments[0]);

    /// <summary>Whether the items of a list can be missing.</summary>
    public static bool HasOptionalItems(ITypeSymbol t) => TryElement(t, out var element, out _)
        && element.IsReferenceType && element.NullableAnnotation == NullableAnnotation.Annotated;

    private static bool TryElement(ITypeSymbol t, out ITypeSymbol element, out string shape)
    {
        element = null; shape = null;
        if (t is IArrayTypeSymbol a && a.IsSZArray) { element = a.ElementType; shape = "array"; return true; }
        if (t is INamedTypeSymbol n && n.IsGenericType && n.TypeArguments.Length == 1)
        {
            switch (n.ConstructedFrom.ToDisplayString())
            {
                case "System.ReadOnlySpan<T>": shape = "rospan"; break;
                case "System.Span<T>": shape = "span"; break;
                case "System.ReadOnlyMemory<T>": case "System.Memory<T>": shape = "array"; break;
                case "System.Collections.Generic.IReadOnlyList<T>": case "System.Collections.Generic.IEnumerable<T>":
                case "System.Collections.Generic.IReadOnlyCollection<T>": case "System.Collections.Generic.IList<T>":
                case "System.Collections.Generic.ICollection<T>": shape = "array"; break;
                case "System.Collections.Generic.List<T>": shape = "list"; break;
                case "System.Collections.Generic.ISet<T>": case "System.Collections.Generic.IReadOnlySet<T>":
                case "System.Collections.Generic.HashSet<T>": shape = "set"; break;
                default: return false;
            }
            element = n.TypeArguments[0];
            return true;
        }
        return false;
    }

    private string Boundaries(ITypeSymbol type) => string.Concat(
        StructContract.Create(_structs[type].Name, (INamedTypeSymbol)type, true, this, _ => { })
            .Fields.Select(field => ", " + (field.Offset + field.Size)));

    /// <param name="rawName">The C# name, or another one if two parameters would have the same name in C.</param>
    /// <summary>Whether a parameter goes to C in the same way as something that the method returns.</summary>
    public static bool IsResult(Input p) => p.RefKind == RefKind.Out && !p.Has("NativeProgressAttribute")
        && p.Type.TypeKind != TypeKind.Enum && p.Type.SpecialType is not (SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_SByte or SpecialType.System_Byte
            or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_UIntPtr);

    public string TryParameter(Input p, string rawName, out Marshalled m)
    {
        m = null;
        if (p.RefKind == RefKind.Ref && p.Type.ToDisplayString() == "Rowles.NativeABI.Runtime.NativeBuffer")
        {
            var buffer = Identifier(rawName);
            Dependencies.Add(Prefix + "buffer");
            m = new Marshalled
            {
                Before = $"if ({buffer} == null) throw new global::System.ArgumentNullException(nameof({buffer}));",
                Argument = "ref *" + buffer
            };
            m.Parameters.Add(new NativeParameter { CType = Prefix + "buffer*", CsType = Cs(p.Type) + "*", Name = buffer });
            return null;
        }
        if (p.RefKind == RefKind.In && _structs.TryGetValue(p.Type, out var st))
        {
            Dependencies.Add(st.Name);
            var n0 = Identifier(rawName);
            m = new Marshalled { Argument = "v__" + n0 };
            m.Parameters.Add(new NativeParameter { CType = "const " + st.Name + "*", CsType = Cs(p.Type) + "*", Name = n0 });
            // Sized structs start with their own size, so old callers keep working when fields are appended.
            m.Before = st.Sized
                ? "var v__" + n0 + " = global::Rowles.NativeABI.Runtime.NativeMarshal.ReadSized<" + Cs(p.Type) + ">(" + n0 + Boundaries(p.Type) + ");"
                : "if (" + n0 + " == null) throw new global::System.ArgumentNullException(\"" + n0 + "\"); var v__" + n0 + " = *" + n0 + ";";
            return null;
        }
        var name = Identifier(rawName);
        if ((p.RefKind == RefKind.Ref || p.RefKind == RefKind.Out) && TryPlain(p.Type, out var c, out var cs)
            && p.Type.SpecialType != SpecialType.System_IntPtr)
        {
            bool input = p.RefKind == RefKind.Ref;
            if (p.Has("NativeProgressAttribute"))
            {
                if (p.Type.TypeKind == TypeKind.Enum) return "enum progress";
                if (input) return "progress must be an out parameter";
                m = new Marshalled
                {
                    First = $"if ({name} == null) throw new global::System.ArgumentNullException(nameof({name})); *{name} = default; {Cs(p.Type)} v__{name} = default;",
                    Argument = "out v__" + name,
                    Always = "*" + name + " = " + FromManaged(p.Type, "v__" + name) + "; "
                };
                m.Parameters.Add(new NativeParameter { CType = c + "*", CsType = cs + "*", Name = name });
                return null;
            }
            var local = "v__" + name;
            m = new Marshalled
            {
                Before = $"if ({name} == null) throw new global::System.ArgumentNullException(nameof({name})); "
                    + Cs(p.Type) + " " + local + (input ? " = " + ToManaged(p.Type, "(*" + name + ")") : "") + ";",
                Argument = (input ? "ref " : "out ") + local,
                Prepare = "var converted__" + name + " = " + FromManaged(p.Type, local) + "; ",
                After = "*" + name + " = converted__" + name + "; "
            };
            m.Parameters.Add(new NativeParameter { CType = c + "*", CsType = cs + "*", Name = name });
            return null;
        }
        if (p.RefKind == RefKind.None && p.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
            && p.Has("NativeSynchronousAttribute"))
        {
            var native = new List<string> { "nint" };
            var cTypes = new List<string> { "void*" };
            var arguments = new List<string>();
            var values = new List<string> { name + "_context" };
            foreach (var item in invoke.Parameters)
            {
                if (item.RefKind != RefKind.None || !TryPlain(item.Type, out c, out cs)) return "callback parameter";
                native.Add(cs);
                cTypes.Add(c);
                var local = "callback__" + arguments.Count;
                arguments.Add(local);
                values.Add(FromManaged(item.Type, local));
            }
            c = cs = "void";
            if (invoke.RefKind != RefKind.None || !invoke.ReturnsVoid && !TryPlain(invoke.ReturnType, out c, out cs))
                return "callback result";
            native.Add(cs);
            var call = name + "(" + string.Join(", ", values) + ")";
            m = new Marshalled
            {
                Before = $"if ({name} == null) throw new global::System.ArgumentNullException(nameof({name}));",
                Argument = "(" + string.Join(", ", arguments) + ") => " + ToManaged(invoke.ReturnType, call)
            };
            m.Parameters.Add(new NativeParameter { CType = c + " (*$)(" + string.Join(", ", cTypes) + ")", CsType = "delegate* unmanaged[Cdecl]<" + string.Join(", ", native) + ">", Name = name });
            m.Parameters.Add(new NativeParameter { CType = "void*", CsType = "nint", Name = name + "_context" });
            return null;
        }
        if (p.RefKind != RefKind.None) return "passed by reference";
        return TryParameter(p.Type, rawName, p.Optional, out m);
    }

    public string TryParameter(ITypeSymbol t, string rawName, bool nullable, out Marshalled m)
    {
        var name = Identifier(rawName);
        m = new Marshalled();
        if (TryPlain(t, out var c, out var cs))
        {
            m.Parameters.Add(new NativeParameter { Value = t.SpecialType == SpecialType.System_Int32 ? NativeValue.Int32 : null, CType = c, CsType = cs, Name = name });
            m.Argument = ToManaged(t, name);
            return null;
        }
        if (t.SpecialType == SpecialType.System_String)
        {
            m.Parameters.Add(new NativeParameter { CType = "const char*", CsType = "byte*", Name = name });
            m.Parameters.Add(new NativeParameter { CType = "size_t", CsType = "nuint", Name = name + "_len" });
            m.Argument = "global::Rowles.NativeABI.Runtime.NativeMarshal." + (nullable ? "OptionalString" : "String") + "(" + name + ", " + name + "_len, \"" + name + "\")";
            return null;
        }
        var display = t.ToDisplayString();
        if (display is "System.ReadOnlySpan<char>" or "System.ReadOnlyMemory<char>")
        {
            m.Parameters.Add(new NativeParameter { CType = "const char*", CsType = "byte*", Name = name });
            m.Parameters.Add(new NativeParameter { CType = "size_t", CsType = "nuint", Name = name + "_len" });
            m.Argument = "global::System.MemoryExtensions.As" + (display.StartsWith("System.ReadOnlySpan", StringComparison.Ordinal) ? "Span" : "Memory") + "(global::Rowles.NativeABI.Runtime.NativeMarshal.String(" + name + ", " + name + "_len, \"" + name + "\"))";
            return null;
        }
        if (display == "System.Guid")
        {
            Dependencies.Add(Prefix + "guid");
            m.Parameters.Add(new NativeParameter { CType = "const " + Prefix + "guid*", CsType = "global::Rowles.NativeABI.Runtime.NativeGuid*", Name = name });
            m.Argument = "global::Rowles.NativeABI.Runtime.NativeGuid.Read(" + name + ")";
            return null;
        }
        if (display == "System.TimeSpan")
        {
            m.Parameters.Add(new NativeParameter { CType = "int64_t", CsType = "long", Name = name + "_us" });
            m.Argument = "global::System.TimeSpan.FromTicks(checked(" + name + "_us * 10L))";
            return null;
        }
        if (display == "System.Threading.CancellationToken")
        {
            m.Parameters.Add(new NativeParameter { CType = Prefix + "cancel*", CsType = "nint", Name = name });
            m.Argument = "global::Rowles.NativeABI.Runtime.NativeMarshal.Token(" + name + ")";
            UseHandle(Prefix + "cancel");
            return null;
        }
        if (t is INamedTypeSymbol nt && nt.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            var inner = nt.TypeArguments[0];
            if (inner.ToDisplayString() == "System.TimeSpan")
            {
                m.Parameters.Add(new NativeParameter { CType = "const int64_t*", CsType = "long*", Name = name + "_us" });
                m.Argument = "(" + name + "_us == null ? null : global::System.TimeSpan.FromTicks(checked(*" + name + "_us * 10L)))";
                return null;
            }
            if (inner.ToDisplayString() == "System.Guid")
            {
                TryParameter(inner, rawName, false, out m);
                m.Argument = "(" + name + " == null ? default(global::System.Guid?) : " + m.Argument + ")";
                return null;
            }
            if (_structs.TryGetValue(inner, out var fields) && !fields.Sized)
            {
                Dependencies.Add(fields.Name);
                m.Parameters.Add(new NativeParameter { CType = "const " + fields.Name + "*", CsType = Cs(inner) + "*", Name = name });
                m.Argument = "(" + name + " == null ? default(" + Cs(inner) + "?) : *" + name + ")";
                return null;
            }
            if (!TryPlain(inner, out c, out cs)) return "optional " + inner.ToDisplayString();
            m.Parameters.Add(new NativeParameter { CType = "const " + c + "*", CsType = cs + "*", Name = name });
            m.Argument = "(" + name + " == null ? default(" + Cs(inner) + "?) : " + ToManaged(inner, "(*" + name + ")") + ")";
            return null;
        }
        if (!_handles.ContainsKey(t) && TryElement(t, out var element, out var shape))
        {
            string elementCs, elementC, helper;
            bool optional = HasOptionalItems(t);
            if (_structs.TryGetValue(element, out var es)) { if (es.Sized) return "array of a sized struct, which could never grow"; Dependencies.Add(es.Name); elementC = es.Name; elementCs = Cs(element); helper = "Values"; }
            else if ((element.TypeKind == TypeKind.Enum || element.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char) && TryPlain(element, out elementC, out elementCs)) helper = "Convert";
            else if (TryPlain(element, out elementC, out elementCs)) { elementCs = Cs(element); helper = "Values"; }
            else if (element.SpecialType == SpecialType.System_String) { elementC = Prefix + "str"; Dependencies.Add(elementC); elementCs = "global::Rowles.NativeABI.Runtime.NativeString"; helper = optional ? "OptionalStrings" : "Strings"; }
            else if (TryHandle(element, out elementC)) { elementC += "* const"; elementCs = "nint"; helper = optional ? "OptionalHandles" : "Handles"; }
            else return "collection of " + element.ToDisplayString();
            bool writable = shape == "span";
            m.Parameters.Add(new NativeParameter { CType = (writable || helper.EndsWith("Handles", StringComparison.Ordinal) ? "" : "const ") + elementC + "*", CsType = elementCs + "*", Name = name });
            m.Parameters.Add(new NativeParameter { CType = "size_t", CsType = "nuint", Name = name + "_count" });
            var arguments = "(" + name + ", " + name + "_count, \"" + name + "\")";
            if (helper == "Values" && (shape == "span" || shape == "rospan"))
                m.Argument = "global::Rowles.NativeABI.Runtime.NativeMarshal.Span<" + Cs(element) + ">" + arguments;
            else if (writable) return "writable span of " + element.ToDisplayString();
            else
            {
                m.Copied = true;
                var array = "global::Rowles.NativeABI.Runtime.NativeMarshal." + helper + (helper.EndsWith("Strings", StringComparison.Ordinal) ? "" : "<" + Cs(element) + ">") + arguments;
                if (helper == "Convert")
                    array = "global::System.Array.ConvertAll(global::Rowles.NativeABI.Runtime.NativeMarshal.Values<" + elementCs + ">" + arguments + ", static item__ => " + ToManaged(element, "item__") + ")";
                m.Argument = shape == "list" ? "new global::System.Collections.Generic.List<" + Cs(element) + ">(" + array + ")"
                    : shape == "set" ? "new global::System.Collections.Generic.HashSet<" + Cs(element) + ">(" + array + ")" : array;
                if (nullable) m.Argument = "(" + name + " == null && " + name + "_count == 0 ? null : " + m.Argument + ")";
            }
            return null;
        }
        if (TryHandle(t, out c))
        {
            m.Parameters.Add(new NativeParameter { Value = new NativeValue(NativeKind.Handle, 1, c), CType = c + "*", CsType = "nint", Name = name });
            m.Argument = "global::Rowles.NativeABI.Runtime.NativeHandles." + (nullable && t.IsReferenceType ? "GetOptional" : "Get") + "<" + Cs(t) + ">(" + name + ", \"" + name + "\")";
            return null;
        }
        return Unsupported(t);
    }

    public string TryReturn(ITypeSymbol t, bool owns, ICollection<string> taken, out MarshalledReturn r)
    {
        string Free(string name) => taken.Contains(name) ? "result_" + name : name;
        r = new MarshalledReturn();
        if (t == null) return null;
        if (t.IsTupleType && t is INamedTypeSymbol tuple)
        {
            // Each part of a tuple becomes a result of its own, under its own name.
            var parts = r;
            foreach (var part in tuple.TupleElements)
            {
                for (int copy = 1; ; copy++)
                {
                    var one = new MarshalledReturn();
                    var name = Free(Identifier(part.Name));
                    var reason = TryOut(part.Type, owns, copy == 1 ? name : name.TrimEnd('_') + "_" + copy, "returned__.@" + part.Name, one);
                    if (reason != null) return "tuple with " + reason;
                    if (part.Type.IsReferenceType)
                    {
                        var described = (part.Type.NullableAnnotation == NullableAnnotation.Annotated ? "nullable " : "required ") + one.Parameters[0].Name;
                        if (one.Elements.Count == 0) one.Elements.Add(described);
                        else one.Elements[0] = described + one.Elements[0].Substring(one.Parameters[0].Name.Length);
                    }
                    if (one.Parameters.Any(x => taken.Contains(x.Name) || parts.Parameters.Any(y => y.Name == x.Name))) continue;
                    parts.Add(one);
                    break;
                }
            }
            return null;
        }
        return TryOut(t, owns, taken.Contains("result") ? "result_value" : "result", "returned__", r);
    }

    public string TryOut(ITypeSymbol t, bool owns, string name, string value, MarshalledReturn made)
    {
        void Out(string cType, string csType, string n, string store, NativeValue type = null)
        {
            if (cType == Prefix + "buffer") Dependencies.Add(cType);
            made.Parameters.Add(new NativeParameter { Value = type, CType = cType + "*", CsType = csType + "*", Name = n });
            made.Check += "if (" + n + " == null) throw new global::System.ArgumentNullException(\"" + n + "\"); ";
            var staged = "staged__" + n;
            made.Declare += csType + " " + staged + " = default; ";
            made.Prepare += staged + " = " + store + "; ";
            made.Store += "*" + n + " = " + staged + "; ";
            if (csType == "global::Rowles.NativeABI.Runtime.NativeBuffer")
                made.Cleanup += "global::Rowles.NativeABI.Runtime.NativeCommon.FreeBuffer(ref " + staged + "); ";
            else if (csType == "nint" && cType.EndsWith("*", StringComparison.Ordinal) && cType != "void*")
                made.Cleanup += "global::Rowles.NativeABI.Runtime.NativeHandles.Rollback(" + staged + "); ";
        }
        if (IsUtf16(t)) made.Elements.Add(name + " UTF-16 unit");
        if (TryPlain(t, out var c, out var cs)) { Out(c, cs, name, FromManaged(t, value), t.SpecialType == SpecialType.System_Int32 ? NativeValue.Int32Output : null); return null; }
        if (_structs.TryGetValue(t, out var st))
        {
            Dependencies.Add(st.Name);
            if (!st.Sized) { Out(st.Name, Cs(t), name, value); return null; }
            made.Parameters.Add(new NativeParameter { CType = st.Name + "*", CsType = Cs(t) + "*", Name = name });
            made.Check += "global::Rowles.NativeABI.Runtime.NativeMarshal.CheckSized(" + name + ", \"" + name + "\"" + Boundaries(t) + "); ";
            made.Store += "global::Rowles.NativeABI.Runtime.NativeMarshal.WriteSized(" + name + ", " + value + "); ";
            return null;
        }
        if (t.SpecialType == SpecialType.System_String || t is IArrayTypeSymbol { IsSZArray: true } bytes && bytes.ElementType.SpecialType == SpecialType.System_Byte)
        {
            made.Elements.Add(name + (t.SpecialType == SpecialType.System_String ? " text" : " bytes"));
            Out(Prefix + "buffer", "global::Rowles.NativeABI.Runtime.NativeBuffer", name, "global::Rowles.NativeABI.Runtime.NativeBuffer.From(" + value + ")",
                t.SpecialType == SpecialType.System_String ? new NativeValue(NativeKind.Utf8Buffer, 1, Prefix + "buffer", Prefix + "buffer_free") : null);
            return null;
        }
        if (t.ToDisplayString() == "System.Guid")
        {
            Dependencies.Add(Prefix + "guid");
            Out(Prefix + "guid", "global::Rowles.NativeABI.Runtime.NativeGuid", name, "global::Rowles.NativeABI.Runtime.NativeGuid.From(" + value + ")");
            return null;
        }
        if (t.ToDisplayString() == "System.TimeSpan") { Out("int64_t", "long", name + "_us", value + ".Ticks / 10"); return null; }
        if (t is INamedTypeSymbol nt && nt.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            var inner = nt.TypeArguments[0];
            string present = value + ".HasValue ? ", missing = " : default";
            if (inner.ToDisplayString() == "System.TimeSpan") Out("int64_t", "long", name + "_us", present + value + ".Value.Ticks / 10" + missing);
            else if (inner.ToDisplayString() == "System.Guid")
            {
                Dependencies.Add(Prefix + "guid");
                Out(Prefix + "guid", "global::Rowles.NativeABI.Runtime.NativeGuid", name, present + "global::Rowles.NativeABI.Runtime.NativeGuid.From(" + value + ".Value)" + missing);
            }
            else if (_structs.TryGetValue(inner, out var fields) && !fields.Sized)
            {
                Dependencies.Add(fields.Name);
                Out(fields.Name, Cs(inner), name, present + value + ".Value" + missing);
            }
            else if (TryPlain(inner, out c, out cs)) Out(c, cs, name, present + FromManaged(inner, value + ".Value") + missing);
            else return "optional " + inner.ToDisplayString();
            Out("bool", "byte", "has_" + name, "(byte)(" + value + ".HasValue ? 1 : 0)");
            return null;
        }
        if (!_handles.ContainsKey(t) && TryElement(t, out var element, out var shape))
        {
            if (shape == "span" || shape == "rospan" || t is INamedTypeSymbol mem && mem.Name.EndsWith("Memory", StringComparison.Ordinal))
            {
                if (!TryPlain(element, out var bufferType, out _) || element.TypeKind == TypeKind.Enum || element.SpecialType == SpecialType.System_IntPtr)
                    return "unsupported buffer element";
                made.Elements.Add(name + " bytes of " + Item(element, bufferType));
                var span = value + (shape == "array" ? ".Span" : "");
                Out(Prefix + "buffer", "global::Rowles.NativeABI.Runtime.NativeBuffer", name,
                    "global::Rowles.NativeABI.Runtime.NativeBuffer.From(global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(" + span + "))");
                return null;
            }
            if (element.TypeKind == TypeKind.Enum && t is IArrayTypeSymbol && TryPlain(element, out _, out _))
                value = "(" + value + " == null ? null : global::System.Array.ConvertAll(" + value + ", static item__ => " + FromManaged(element, "item__") + "))";
            else if (element.TypeKind == TypeKind.Enum || element.SpecialType == SpecialType.System_IntPtr || !(TryPlain(element, out _, out _) || element.SpecialType == SpecialType.System_String || TryHandle(element, out _)))
                return "collection of " + element.ToDisplayString();
            if (!TryPlain(element, out var itemType, out _)) TryHandle(element, out itemType);
            made.Elements.Add(name + " list of " + Item(element, itemType));
            Out(Prefix + "list*", "nint", name, "global::Rowles.NativeABI.Runtime.NativeHandles.AddList(" + value + ")");
            UseHandle(Prefix + "list");
            return null;
        }
        if (TryHandle(t, out c))
        {
            made.Handle = true;
            if (owns)
            {
                made.Declare += "bool attempted__" + name + " = false; ";
                made.Prepare += "attempted__" + name + " = true; ";
                made.Cleanup += "if (!attempted__" + name + ") global::Rowles.NativeABI.Runtime.NativeHandles.Discard(" + value + "); ";
            }
            Out(c + "*", "nint", name, "global::Rowles.NativeABI.Runtime.NativeHandles.Add(" + value + ", " + (owns ? "true" : "false") + ")");
            return null;
        }
        return Unsupported(t);
    }

    private static string Unsupported(ITypeSymbol t)
    {
        var d = t.ToDisplayString();
        if (t is IArrayTypeSymbol { IsSZArray: false }) return "expected a one-dimensional array, got " + d;
        if (t.TypeKind == TypeKind.TypeParameter) return "generic";
        if (t.TypeKind == TypeKind.Delegate) return "callback";
        if (d.StartsWith("System.Threading.Tasks.", StringComparison.Ordinal) || d.StartsWith("System.Collections.Generic.IAsync", StringComparison.Ordinal)) return "async";
        if (d.StartsWith("System.Collections.", StringComparison.Ordinal)) return "dictionary or other collection";
        if (d.StartsWith("(", StringComparison.Ordinal)) return "tuple";
        if (t.TypeKind == TypeKind.Enum) return "another type has the C name of the enum " + d;
        if (t.IsRefLikeType) return "ref struct or span";
        if (t is INamedTypeSymbol n && n.IsGenericType) return "generic";
        return "type outside the ABI: " + d;
    }

    public static bool Valid(string name) => !string.IsNullOrEmpty(name) && !IsKeyword(name)
        && IsLetter(name[0]) && name.All(c => IsLetter(c) || c is >= '0' and <= '9' or '_');

    private static bool IsLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    /// <summary>A C name for a parameter, result or field. It never has two underscores in a row, so the generated C# uses those for its own names.</summary>
    public string Identifier(string raw)
    {
        var name = string.Concat(Snake(raw).Select(c => c < 128 ? c.ToString() : "u" + ((int)c).ToString("x4")));
        if (name.Length == 0 || name == "_") return "unused";
        if (!IsLetter(name[0])) name = "n" + name;
        // Inside a declaration, a parameter with the name of a type hides that type from the parameters after it.
        return IsKeyword(name) || s_standardNames.IsMatch(name) || name.StartsWith(Prefix, StringComparison.Ordinal) ? name + (name.EndsWith("_", StringComparison.Ordinal) ? "2" : "_") : name;
    }

    private static readonly Regex s_standardNames = new Regex("^(u?int((_least|_fast)?(8|16|32|64)|ptr|max)|s?size|ptrdiff|wchar|wint|max_align|nullptr|char(8|16|32))_t$", RegexOptions.CultureInvariant);

    // Keywords of C and C++, words that this library uses, and lowercase macros from system headers.
    private static readonly HashSet<string> s_words = new HashSet<string>((
        "alignas alignof and and_eq asm auto bitand bitor bool break case catch char class co_await co_return co_yield compl concept const const_cast consteval constexpr " +
        "constinit continue decltype default delete do double dynamic_cast else enum explicit export extern false float for friend goto if inline int long mutable namespace new " +
        "noexcept not not_eq nullptr operator or or_eq private protected public register reinterpret_cast requires restrict return short signed sizeof static static_assert " +
        "static_cast struct switch template this thread_local throw true try typedef typeid typename typeof typeof_unqual union unsigned using virtual void volatile while xor xor_eq " +
        "result error self checked ref out in is as params object string event lock base null internal implicit fixed byte " +
        "assert cdecl complex errno far hyper imaginary interface linux near noreturn null offsetof pascal small stderr stdin stdout unix").Split(' '), StringComparer.Ordinal);

    private static bool IsKeyword(string n) => Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(n) != Microsoft.CodeAnalysis.CSharp.SyntaxKind.None || s_words.Contains(n);
}
