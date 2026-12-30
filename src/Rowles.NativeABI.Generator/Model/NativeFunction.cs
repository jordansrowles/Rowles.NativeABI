using System.Collections.Generic;
using System.Linq;

namespace Rowles.NativeABI.Generator.Model;

internal enum NativeKind { Int32, Handle, Utf8Buffer }

internal sealed class NativeValue(NativeKind kind, int pointers, string type = null, string release = null)
{
    internal static readonly NativeValue Int32 = new NativeValue(NativeKind.Int32, 0);
    internal static readonly NativeValue Int32Output = new NativeValue(NativeKind.Int32, 1);

    internal NativeKind Kind => kind;
    internal int Pointers => pointers;
    internal string Release => release;
    internal string C => (kind == NativeKind.Int32 ? "int32_t" : type) + new string('*', pointers);
}

/// <summary>Only calls for which every argument has a known representation enter the trial.</summary>
internal sealed class NativeFunction
{
    internal string Symbol { get; }
    internal NativeValue Status => NativeValue.Int32;
    internal IReadOnlyList<(string Name, NativeValue Value)> Arguments { get; }

    private NativeFunction(string symbol, string prefix, IEnumerable<NativeParameter> arguments)
    {
        Symbol = symbol;
        Arguments = arguments.Select(p => (p.Name, p.Value))
            .Append(("error", new NativeValue(NativeKind.Handle, 2, prefix + "error", prefix + "free"))).ToArray();
    }

    internal static NativeFunction Describe(string symbol, string prefix, List<NativeParameter> arguments) =>
        arguments.All(p => p.Value != null) ? new NativeFunction(symbol, prefix, arguments) : null;

    internal string Prototype() => Status.C + " " + Symbol + "(" +
        string.Join(", ", Arguments.Select(p => p.Value.C + " " + p.Name)) + ")";
}
