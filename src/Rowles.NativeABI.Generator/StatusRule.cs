using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Rowles.NativeABI.Generator;

/// <summary>An exception type that has a status of its own, from [assembly: NativeStatusMap].</summary>
internal sealed class StatusRule
{
    internal const int FirstCustom = 100;

    internal StatusRule(AttributeData attribute, Location at)
    {
        Type = (INamedTypeSymbol)attribute.ConstructorArguments[0].Value;
        Status = (int)attribute.ConstructorArguments[1].Value;
        Name = (string)attribute.ConstructorArguments[2].Value;
        At = at;
    }

    internal INamedTypeSymbol Type { get; }
    internal int Status { get; }
    internal string Name { get; }
    internal Location At { get; }

    /// <summary>Says why the rule cannot be used, or returns null.</summary>
    /// <param name="general">The enum with the statuses that every library has.</param>
    internal string Problem(IEnumerable<StatusRule> earlier, INamedTypeSymbol general)
    {
        bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        var others = earlier.ToList();
        var known = general.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue)
            .ToDictionary(f => Convert.ToInt32(f.ConstantValue, CultureInfo.InvariantCulture), f => TypeMapper.Snake(f.Name));
        var type = Type;
        while (type != null && type.ToDisplayString() != "System.Exception") type = type.BaseType;
        if (type == null) return "it is not an exception";
        if (others.Any(rule => SymbolEqualityComparer.Default.Equals(rule.Type, Type))) return "it already has a status";
        if (Status < FirstCustom)
        {
            if (Status == 0 || !known.ContainsKey(Status)) return "there is no general status " + Status + ". Your own start at " + FirstCustom;
            return Name == null ? null : "status " + Status + " is already called '" + known[Status] + "'. Leave out the name, or use " + FirstCustom + " or more";
        }
        if (Name == null)
            return "status " + Status + " needs a name, such as NativeStatusMap(typeof(" + Type.Name + "), " + Status + ", \"" + TypeMapper.Snake(Type.Name).Replace("_exception", "") + "\")";
        if (!TypeMapper.Valid(Name)) return "'" + Name + "' is not a name in C";
        foreach (var pair in known.Where(pair => Same(pair.Value, Name))) return "'" + Name + "' is already the name of status " + pair.Key;
        foreach (var rule in others.Where(rule => rule.Name != null))
        {
            if (rule.Status == Status && !Same(rule.Name, Name)) return "status " + Status + " is already called '" + rule.Name + "'";
            if (rule.Status != Status && Same(rule.Name, Name)) return "'" + Name + "' is already the name of status " + rule.Status;
        }
        return null;
    }
}
