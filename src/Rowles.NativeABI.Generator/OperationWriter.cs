using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Rowles.NativeABI.Generator.Model;

namespace Rowles.NativeABI.Generator;

/// <summary>Turns a method that returns a Task into a function that starts it and one that takes its result.</summary>
internal static class OperationWriter
{
    public const string StartSuffix = "_start", FinishSuffix = "_finish";
    private const string Handles = "global::Rowles.NativeABI.Runtime.NativeHandles.";
    private const string Operation = "global::Rowles.NativeABI.Runtime.NativeOperation";

    internal static bool IsTask(ITypeSymbol t) => TypeMapper.IsFramework(t.ContainingAssembly)
        && t.OriginalDefinition.ToDisplayString() is "System.Threading.Tasks.Task" or "System.Threading.Tasks.Task<TResult>";

    /// <returns>Why there can be no functions, or null after adding both.</returns>
    internal static string Build(TypeMapper mapper, IMethodSymbol method, string symbol, string target, List<Export> exports)
    {
        mapper.Begin();
        string start = symbol + StartSuffix, finish = symbol + FinishSuffix;
        Export second = null;
        var reason = WriteStart(mapper, method, start, finish, target, out var first) ?? WriteFinish(mapper, method, start, finish, out second);
        if (reason != null)
        {
            mapper.Reject();
            return reason;
        }
        // Neither can be selected without the other, and both need the types of both.
        foreach (var (export, other) in new[] { (first, finish), (second, start) })
        {
            export.Dependencies = mapper.Dependencies.Concat(new[] { other }).ToArray();
            exports.Add(export);
        }
        return null;
    }

    private static string WriteStart(TypeMapper mapper, IMethodSymbol method, string start, string finish, string target, out Export export)
    {
        export = null;
        if (!TypeMapper.Valid(start)) return "invalid C symbol";
        if (!IsTask(method.ReturnType)) return "Async needs a method that returns Task or Task<T>";
        if (mapper.Closers.ContainsKey(start) || mapper.Closers.ContainsKey(finish)) return "ClosedBy needs a function that is done when it returns";
        if (mapper.Contracts.ContainsKey(start)) return "NativeContract describes a result, so use it with " + finish;
        var native = new List<NativeParameter>();
        var body = new StringBuilder("        int mark__ = " + Handles + "Mark();\n        if (result == null) throw new global::System.ArgumentNullException(\"result\");\n");
        var arguments = new List<string>();
        var terms = new List<string> { "finished by " + finish };
        foreach (var p in method.Parameters)
        {
            if (p.RefKind != RefKind.None) return "'" + p.Name + "' is passed by reference, and the caller's memory may be gone before the operation is done";
            bool token = p.Type.ToDisplayString() == "System.Threading.CancellationToken";
            bool handle = !token && !mapper.IsPlainValue(p.Type);
            if (handle && !mapper.IsHandle(p.Type)) return "'" + p.Name + "' is not a value, text, a handle or a cancellation token, which are all that an operation can take";
            if (handle && mapper.Closers.Values.SelectMany(types => types).Any(type => ManifestBuilder.IsOrInherits(p.Type, type)))
                return "'" + p.Name + "' has a close function, which could close it before the operation is done";
            Marshalled m = null;
            for (int copy = 1; m == null || m.Parameters.Any(made => native.Any(other => other.Name == made.Name)); copy++)
            {
                var reason = mapper.TryParameter(p, copy == 1 ? p.Name : p.Name.TrimEnd('_') + "_" + copy, out m);
                if (reason != null) return reason;
            }
            if (handle)
                m.Argument = Handles + (p.NullableAnnotation == NullableAnnotation.Annotated ? "GetOptionalForOperation" : "GetForOperation") + "<" + TypeMapper.Cs(p.Type) + ">(" + m.Parameters[0].Name + ", \"" + m.Parameters[0].Name + "\")";
            // The call happens in a lambda, which must not read the caller's memory.
            var local = "argument__" + arguments.Count;
            body.Append("        var " + local + " = (" + TypeMapper.Cs(p.Type) + ")(" + m.Argument + ");\n");
            arguments.Add(local);
            native.AddRange(m.Parameters);
            terms.AddRange(ExportWriter.Terms(p, receiver: false));
        }
        native.Add(new NativeParameter { CType = mapper.Operation() + "*", CsType = "nint*", Name = "result" });
        body.Append("        *result = " + Operation + ".Start(\"" + finish + "\", mark__, () => " + target + "(" + string.Join(", ", arguments) + ")).Handle;\n");
        export = ExportWriter.Made(mapper, method, start, "X:" + start, "written", native, body.ToString(), terms, HeaderWriter.Summary(method, mapper.Documentation));
        return null;
    }

    private static string WriteFinish(TypeMapper mapper, IMethodSymbol method, string start, string finish, out Export export)
    {
        export = null;
        var native = new List<NativeParameter> { new NativeParameter { CType = mapper.Operation(), CsType = "nint", Name = "operation" } };
        var terms = new List<string> { "finishes " + start };
        mapper.Contracts.TryGetValue(finish, out var contract);
        if (contract.Owns.HasValue) return "ownership applies only to handles, and an operation cannot have one as its result";
        if (contract.Meaning != null) terms.Add("meaning=" + Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(contract.Meaning, true));

        var claim = Handles + "Get<" + Operation + ">(operation, \"operation\").Finish";
        string body;
        if (method.ReturnType is INamedTypeSymbol { IsGenericType: true } task)
        {
            var type = task.TypeArguments[0];
            if (!mapper.IsPlainValue(type)) return "an operation cannot have the result " + type.ToDisplayString() + ", only a value or text";
            var reason = mapper.TryReturn(type, true, native.Select(n => n.Name).ToList(), out var r);
            if (reason != null) return reason;
            if (type.IsReferenceType) terms.Add(task.TypeArgumentNullableAnnotations[0] == NullableAnnotation.Annotated ? "nullable result" : "required result");
            terms.AddRange(r.Elements);
            native.AddRange(r.Parameters);
            // The results are checked first, so a mistake there does not use up the result.
            body = "        " + r.Check + "\n        var returned__ = " + claim + "<" + TypeMapper.Cs(type) + ">(\"" + finish + "\");\n        " + r.Declare
                + "try { " + r.Prepare + r.Store + "} catch { " + r.Cleanup + "throw; }\n";
        }
        else body = "        " + claim + "(\"" + finish + "\");\n";
        export = ExportWriter.Made(mapper, method, finish, "X:" + finish, "written", native, body, terms,
            "/** Takes the result of " + start + ", once. Fails if the operation is still running. Free the operation afterwards. */\n");
        return null;
    }
}
