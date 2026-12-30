using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rowles.NativeABI.Generator.Model;

namespace Rowles.NativeABI.Generator;

internal static class ExportWriter
{
    private static bool HasRequired(INamedTypeSymbol t) => t != null && (t.GetMembers().Any(m => m is IPropertySymbol { IsRequired: true } || m is IFieldSymbol { IsRequired: true }) || HasRequired(t.BaseType));

    internal static string Project(TypeMapper mapper, INamedTypeSymbol type, ISymbol member, Callable callable, string symbol, string identity, List<Export> exports)
    {
        if (callable.IsGeneric) return "generic";
        if (callable.IsConstructor && HasRequired(type) && !callable.Symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "SetsRequiredMembersAttribute")) return "required members";
        return Build(mapper, callable, callable.IsStatic || callable.IsConstructor ? null : type, symbol, identity, "projected", exports, member);
    }

    internal static string Build(TypeMapper mapper, Callable callable, INamedTypeSymbol self, string symbol, string identity, string origin, List<Export> exports, ISymbol documented = null)
    {
        mapper.Begin();
        var reason = Write(mapper, callable, self, symbol, identity, origin, exports, documented);
        if (reason != null) mapper.Reject();
        return reason;
    }

    /// <summary>What comes before the dot in C#.</summary>
    internal static string Target(Callable callable)
    {
        var declaring = TypeMapper.Cs(callable.Symbol.ContainingType);
        return callable.IsStatic ? declaring : "((" + declaring + ")receiver__)";
    }

    private static string Write(TypeMapper mapper, Callable callable, INamedTypeSymbol self, string symbol, string identity, string origin, List<Export> exports, ISymbol documented)
    {
        if (!TypeMapper.Valid(symbol)) return "invalid C symbol";
        // It returns before it is done, and an exception in it ends the program. A compiled library only has the attribute.
        if (callable.Symbol is IMethodSymbol { ReturnsVoid: true } method && (method.IsAsync || method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.AsyncStateMachineAttribute")))
            return "async void";
        var native = new List<NativeParameter>();
        var before = new StringBuilder();
        bool closing = mapper.Closers.TryGetValue(symbol, out var closes);
        if (self != null)
        {
            var reason = mapper.TryParameter(self, "handle", false, out var s);
            if (reason != null) return reason;
            s.Parameters[0].Name = "self";
            native.AddRange(s.Parameters);
            if (!closing) before.Append("        var receiver__ = global::Rowles.NativeABI.Runtime.NativeHandles.Get<" + TypeMapper.Cs(self) + ">(self, \"self\");\n");
        }
        var prepare = new StringBuilder();
        var after = new StringBuilder();
        var first = "";
        var always = "";
        var arguments = new List<string>();
        var copied = new List<string>();
        bool owns = callable.Owns;
        bool Receiver(Input p) => origin == "written" && identity.StartsWith("global::", StringComparison.Ordinal)
            && p == callable.Inputs[0] && p.Name == "self" && p.RefKind == RefKind.None && mapper.IsHandle(p.Type) && !p.Optional;
        mapper.Contracts.TryGetValue(symbol, out var contract);
        if (contract.Owns.HasValue) owns = contract.Owns.Value;
        // Everything that C gets: what the method returns, and the parameters that are results as well.
        var results = new List<ITypeSymbol>(Handles(callable.IsConstructor ? null : callable.Result));
        var outs = new MarshalledReturn();
        foreach (var p in callable.Inputs)
        {
            bool Meets(NativeParameter made) => native.Any(other => other.Name == made.Name);
            if (TypeMapper.IsResult(p))
            {
                string place = "out" + arguments.Count + "__", name = mapper.Identifier(p.Name);
                MarshalledReturn made;
                int copy = 1;
                do
                {
                    made = new MarshalledReturn();
                    var cannot = mapper.TryOut(p.Type, owns, copy == 1 ? name : name.TrimEnd('_') + "_" + copy, place, made);
                    if (cannot != null) return cannot;
                    copy++;
                } while (made.Parameters.Any(Meets));
                native.AddRange(made.Parameters);
                outs.Add(made);
                before.Append("        " + TypeMapper.Cs(p.Type) + " " + place + " = default;\n");
                arguments.Add("out " + place);
                results.Add(p.Type);
                continue;
            }
            var reason = mapper.TryParameter(p, p.Name, out var m);
            for (int copy = 2; reason == null && !Receiver(p) && m.Parameters.Any(Meets); copy++)
                reason = mapper.TryParameter(p, p.Name.TrimEnd('_') + "_" + copy, out m);
            if (reason == null && Receiver(p))
            {
                m.Parameters[0].Name = "self";
                m.Argument = "global::Rowles.NativeABI.Runtime.NativeHandles.Get<" + TypeMapper.Cs(p.Type) + ">(self, nameof(self))";
            }
            if (reason != null) return reason;
            if (m.Copied) copied.Add(m.Parameters[0].Name);
            native.AddRange(m.Parameters);
            if (m.Before.Length > 0) before.Append("        " + m.Before + "\n");
            prepare.Append(m.Prepare);
            after.Append(m.After);
            first += m.First.Length == 0 ? "" : "        " + m.First + "\n";
            always += m.Always;
            arguments.Add(p.RefKind == RefKind.None ? "(" + TypeMapper.Cs(p.Type) + ")(" + m.Argument + ")" : p.RefKind == RefKind.In ? "in " + m.Argument : m.Argument);
        }
        // A close function that takes the object releases its handle afterwards. One that takes a raw handle does that itself.
        INamedTypeSymbol closed = null;
        if (closing)
        {
            var target = self ?? callable.Inputs.FirstOrDefault()?.Type as INamedTypeSymbol;
            if (ManifestBuilder.Kind(callable.Symbol) == "runtime" || target == null) return "ClosedBy needs a function that takes the handle first";
            if (origin != "written" || target.SpecialType != SpecialType.System_IntPtr)
            {
                foreach (var type in closes)
                    if (!mapper.IsHandle(target) || !ManifestBuilder.IsOrInherits(type, target))
                        return "ClosedBy needs a function that takes a handle to " + type.ToDisplayString() + " first";
                closed = target;
                if (self == null) arguments[0] = "receiver__";
            }
        }
        var why = mapper.TryReturn(callable.Result, owns, new HashSet<string>(native.Select(n => n.Name)), out var r);
        if (why != null) return why;
        bool isVoid = r.Parameters.Count == 0, handle = r.Handle && !callable.IsConstructor || outs.Handle;
        // Only ask where the answer matters. If the type becomes disposable later, this fails until someone decides.
        bool undecided = handle && !contract.Owns.HasValue;
        if (undecided && results.Any(t => mapper.IsHandle(t) && mapper.CanDispose(t))) return "declare handle ownership";
        bool disposableItems = results.Any(mapper.IsListOfDisposables);
        if (disposableItems && !contract.Owns.HasValue) return "declare who owns the disposable items of the list";
        if (disposableItems && owns) return "a list cannot own its disposable items";
        if (contract.Owns.HasValue && !handle && !disposableItems)
            return "ownership applies only to non-constructor handle results";
        var terms = new List<string>();
        if ((handle || r.Handle) && !undecided) terms.Add(owns ? "owned" : "borrowed");
        if (disposableItems) terms.Add("borrowed items");
        if (contract.Meaning != null) terms.Add("meaning=" + SymbolDisplay.FormatLiteral(contract.Meaning, true));
        foreach (var p in callable.Inputs)
        {
            terms.AddRange(Terms(p, Receiver(p)));
            if (p.RefKind == RefKind.Ref || p.RefKind == RefKind.Out) terms.Add(p.Name + "=" + p.RefKind + (p.Has("NativeProgressAttribute") ? ", stored on failure too" : ""));
            if (p.Type.TypeKind == TypeKind.Delegate) terms.Add(p.Name + "=synchronous");
        }
        if (closed != null) terms.Add("closes " + (self == null ? callable.Inputs[0].Name : "self"));
        if (!callable.IsConstructor && callable.Result is { IsReferenceType: true } result) terms.Add(result.NullableAnnotation == NullableAnnotation.Annotated ? "nullable result" : "required result");
        terms.AddRange(r.Elements);
        terms.AddRange(outs.Elements);
        var seen = new HashSet<string>();
        foreach (var parameter in native.Concat(r.Parameters))
            if (!seen.Add(parameter.Name)) return "parameter name clash";
        native.AddRange(r.Parameters);
        outs.Parameters.Clear();
        r.Add(outs);

        var expression = callable.Call(Target(callable), arguments);
        var commit = r.Prepare + prepare + r.Store + after;
        if (r.Cleanup.Length > 0)
            commit = "try { " + commit + "} catch { " + r.Cleanup + "throw; }";
        var work = "        " + (isVoid ? "" : "var returned__ = ") + expression + ";\n        " + r.Declare + commit + "\n";
        if (always.Length > 0) work = "        try\n        {\n" + work + "        }\n        finally { " + always + "}\n";
        if (closed != null)
            work = "        var receiver__ = global::Rowles.NativeABI.Runtime.NativeHandles.BeginClose<" + TypeMapper.Cs(closed) + ">(" + native[0].Name + ", \"" + native[0].Name + "\");\n        bool closed__ = false;\n        try\n        {\n"
                + before + work + "        closed__ = true;\n        }\n        finally { global::Rowles.NativeABI.Runtime.NativeHandles.EndClose(" + native[0].Name + ", closed__); }\n";
        else work = before + work;
        var export = Made(mapper, callable.Symbol, symbol, identity, origin, native, first + (r.Check.Length > 0 ? "        " + r.Check + "\n" : "") + work, terms, HeaderWriter.Summary(documented ?? callable.Symbol, mapper.Documentation));
        export.CopiedInputs = string.Join(", ", copied);
        exports.Add(export);
        return null;
    }

    internal static IEnumerable<string> Terms(Input p, bool receiver)
    {
        if (TypeMapper.IsResult(p))
        {
            if (p.Type.IsReferenceType) yield return (p.Optional ? "nullable " : "required ") + p.Name;
            yield break;
        }
        if (p.Type.IsReferenceType && !receiver) yield return p.Name + (p.Optional ? "=optional" : "=required");
        if (TypeMapper.HasOptionalItems(p.Type)) yield return p.Name + " items=optional";
        if (TypeMapper.IsUtf16Input(p.Type)) yield return p.Name + "=UTF-16 units";
        if (TypeMapper.IsUtf16(p.Type)) yield return p.Name + "=UTF-16 unit";
        if (p.HasDefault)
            yield return p.Name + "=" + (p.Default == null ? "default" : SymbolDisplay.FormatPrimitive(p.Default, true, false));
    }

    /// <summary>Puts the body in the frame that every export has, and describes it for the header and the lock.</summary>
    internal static Export Made(TypeMapper mapper, ISymbol member, string symbol, string identity, string origin, List<NativeParameter> native, string body, List<string> terms, string summary)
    {
        var detail = string.Join(", ", terms);
        var csParameters = string.Join(", ", native.Select(n => n.CsType + " " + n.Name));
        var forward = string.Join(", ", native.Select(n => n.Name));
        // Handles read by the body are held until it returns, so freeing one on another thread cannot dispose it mid-call.
        var holds = native.Any(n => n.CsType == "nint" || n.CsType == "nint*");
        // The export frame holds no buffers and never inlines the body: dotnet/runtime #136201 aborts the
        // process when the first call into the library lands in a frame with a stack cookie.
        var cs = "    [global::System.Runtime.InteropServices.UnmanagedCallersOnly(EntryPoint = \"" + symbol + "\", CallConvs = [typeof(global::System.Runtime.CompilerServices.CallConvCdecl)])]\n"
            + "    public static int " + symbol + "(" + csParameters + (native.Count > 0 ? ", " : "") + "nint* error)\n    {\n"
            + "        if (error != null) *error = 0;\n        try { if (global::Rowles.NativeABI.Runtime.NativeProcess.Forked) return 14; } catch (global::System.Exception) { return 99; }\n        " + (holds ? "int mark__ = global::Rowles.NativeABI.Runtime.NativeHandles.Mark();\n        " : "") + "try { body_" + symbol + "(" + forward + "); return 0; }\n"
            + "        catch (global::System.Exception exception__) { return global::Rowles.NativeABI.Runtime.NativeErrors.Capture(exception__, error); }\n" + (holds ? "        finally { global::Rowles.NativeABI.Runtime.NativeHandles.Unpin(mark__); }\n" : "") + "    }\n"
            + "    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]\n"
            + "    private static void body_" + symbol + "(" + csParameters + ")\n    {\n"
            + body + "    }\n";
        var signature = "int32_t " + symbol + "(" + string.Concat(native.Select(n => (n.CType.Contains("$") ? n.CType.Replace("$", n.Name) : n.CType + " " + n.Name) + ", ")) + mapper.Prefix + "error** error)";
        var function = NativeFunction.Describe(symbol, mapper.Prefix, native);
        if (function != null && function.Prototype() != signature)
            throw new System.IO.InvalidDataException("Native declaration differs for " + symbol);
        return new Export { Function = function, Symbol = symbol, Identity = identity, CSignature = signature + (detail.Length == 0 ? "" : " | " + detail),
            Target = ManifestBuilder.Target(member), Kind = origin == "written" ? ManifestBuilder.Kind(member) : "projection",
            Dependencies = mapper.Dependencies.ToArray(), CsCode = cs, Origin = origin, Header = summary
            + (detail.Length == 0 ? "" : "/* " + detail.Replace("*/", "* /") + " */\n") + (mapper.Prefix + "api ").ToUpperInvariant() + signature + ";\n" };
    }

    private static IEnumerable<ITypeSymbol> Handles(ITypeSymbol t) => t == null ? Array.Empty<ITypeSymbol>() : t is INamedTypeSymbol { IsTupleType: true } tuple ? tuple.TupleElements.Select(e => e.Type) : new[] { t };
}
