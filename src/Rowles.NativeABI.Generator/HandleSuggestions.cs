using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Rowles.NativeABI.Generator.Model;

namespace Rowles.NativeABI.Generator;

/// <summary>Groups missing reference types without reserving names or changing the selected API.</summary>
internal sealed class HandleSuggestions
{
    private readonly Dictionary<ITypeSymbol, SortedSet<string>> _uses = new Dictionary<ITypeSymbol, SortedSet<string>>(SymbolEqualityComparer.Default);
    private readonly HashSet<ITypeSymbol> _results = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);

    internal void Record(Callable call, string symbol, TypeMapper mapper, bool exported)
    {
        if (exported)
        {
            if (call.Result != null && mapper.IsHandle(call.Result)) _results.Add(call.Result);
            return;
        }
        if (call.IsGeneric || call.Result != null && OperationWriter.IsTask(call.Result)) return;
        void Add(ITypeSymbol type, string position)
        {
            if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Interface } named || named.IsGenericType ||
                named.SpecialType != SpecialType.None || mapper.IsHandle(type) || !Candidates.CanBeArgument(named) ||
                named.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable)) return;
            if (!_uses.TryGetValue(type, out var uses)) _uses[type] = uses = new SortedSet<string>(StringComparer.Ordinal);
            uses.Add(symbol + " " + position);
        }
        Add(call.Result, "result (decide Owns)");
        foreach (var input in call.Inputs.Where(p => p.RefKind is RefKind.None or RefKind.Out))
            Add(input.Type, input.RefKind == RefKind.Out ? "out " + input.Name + " (decide Owns)" : (input.Optional ? "optional " : "input ") + input.Name);
    }

    internal string Report(string prefix) => string.Concat(_uses.OrderBy(pair => TypeMapper.Cs(pair.Key), StringComparer.Ordinal).Select(pair =>
        "[assembly: NativeProject(typeof(" + TypeMapper.Cs(pair.Key) + "), \"" + prefix + TypeMapper.Snake(TypeMapper.Nested((INamedTypeSymbol)pair.Key))
        + "\", Only = [])] " + (_results.Any(r => ManifestBuilder.IsOrInherits(r, pair.Key)) ? "existing compatible result" : "no exported producer")
        + "\n  " + string.Join("\n  ", pair.Value) + "\n"));
}
