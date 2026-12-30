using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Rowles.NativeABI.Generator.Model;

namespace Rowles.NativeABI.Generator;

/// <summary>
/// Turns a C# constant into a C one. Both compilers copy the value into the program that uses it, so the lock file has
/// the value too.
/// </summary>
internal static class ConstantWriter
{
    // C11 promises no more than this for one piece of text.
    private const int Longest = 4095;

    /// <summary>Adds the enum of a constant to the header, if it has one.</summary>
    internal static void Prepare(TypeMapper mapper, IFieldSymbol field)
    {
        if (field.Type.TypeKind != TypeKind.Enum) return;
        mapper.Begin();
        if (!mapper.TryPlain(field.Type, out var type, out _) || Member(type, field) == null) mapper.Reject();
    }

    internal static string Write(TypeMapper mapper, IFieldSymbol field, string name, string identity, List<Export> exports)
    {
        if (!TypeMapper.Valid(name)) return "invalid C symbol";
        mapper.Begin();
        string type, value;
        if (field.Type.SpecialType == SpecialType.System_String)
        {
            if (!(field.ConstantValue is string text)) return "constant without a value";
            if (text.Contains('\0')) return "constant text with a zero byte, where C would end it";
            var bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > Longest) return "constant text that is too long for some C compilers";
            type = "text";
            value = Quote(bytes);
        }
        else if (mapper.TryPlain(field.Type, out type, out _))
        {
            value = field.Type.TypeKind == TypeKind.Enum ? Member(type, field) : Number(field.ConstantValue);
            if (value == null)
            {
                mapper.Reject();
                return "constant that C cannot write";
            }
        }
        else return "type outside the ABI: " + field.Type.ToDisplayString();
        exports.Add(new Export
        {
            Symbol = name, Identity = identity, CSignature = "const " + type + " " + value, Target = ManifestBuilder.Target(field), Kind = "constant",
            Dependencies = mapper.Dependencies.ToArray(), CsCode = "", Origin = "projected",
            Header = HeaderWriter.Summary(field, mapper.Documentation) + "#define " + name + " " + value + "\n"
        });
        return null;
    }

    /// <summary>The C name of the enum member. Its number can be another one in C.</summary>
    private static string Member(string type, IFieldSymbol field)
    {
        var member = field.Type.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(m => m.HasConstantValue && Equals(m.ConstantValue, field.ConstantValue));
        return member == null ? null : (type + "_" + TypeMapper.Snake(member.Name)).ToUpperInvariant();
    }

    /// <summary>Without a cast, so that it works in #if as well.</summary>
    private static string Number(object value)
    {
        string Text(IFormattable number, string format) => number.ToString(format, CultureInfo.InvariantCulture).TrimStart('-');
        string Signed(string digits, bool negative) => negative ? "(-" + digits + ")" : digits;
        switch (value)
        {
            case bool on: return on ? "true" : "false";
            case char unit: return ((int)unit).ToString(CultureInfo.InvariantCulture);
            case long.MinValue: return "INT64_MIN";
            case int.MinValue: return "INT32_MIN";
            case long whole: return Signed("INT64_C(" + Text(Math.Abs(whole), null) + ")", whole < 0);
            case ulong large: return "UINT64_C(" + Text(large, null) + ")";
            case uint whole: return Text(whole, null) + "U";
            case sbyte or byte or short or ushort or int: return Signed(Text((IFormattable)value, null), Convert.ToInt32(value, CultureInfo.InvariantCulture) < 0);
            case float single when float.IsNaN(single) || float.IsInfinity(single): return null;
            case double number when double.IsNaN(number) || double.IsInfinity(number): return null;
            case float single: return "(" + Real(Shortest(single, 6, 9, digits => float.Parse(digits, CultureInfo.InvariantCulture) == single)) + "f)";
            case double number: return "(" + Real(Shortest(number, 15, 17, digits => double.Parse(digits, CultureInfo.InvariantCulture) == number)) + ")";
            default: return null;
        }
    }

    /// <summary>The compiler can run on .NET or .NET Framework, and only fixed precisions look the same on both.</summary>
    private static string Shortest(IFormattable number, int least, int most, Func<string, bool> same)
    {
        for (int precision = least; ; precision++)
        {
            var digits = number.ToString("G" + precision, CultureInfo.InvariantCulture);
            if (precision == most || same(digits)) return digits;
        }
    }

    // 1 is a whole number in C, and 1f is a mistake.
    private static string Real(string digits) => digits.IndexOfAny(new[] { '.', 'E', 'e' }) < 0 ? digits + ".0" : digits;

    private static string Quote(byte[] bytes)
    {
        var text = new StringBuilder("\"");
        bool octal = false;
        foreach (byte b in bytes)
        {
            // Three digits always end the escape, but the Windows compiler warns about a digit after it.
            if (octal && b is >= (byte)'0' and <= (byte)'9') text.Append("\" \"");
            octal = b < 32 || b > 126;
            if (octal) text.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            // A question mark can start a trigraph.
            else if (b is (byte)'"' or (byte)'\\' or (byte)'?') text.Append('\\').Append((char)b);
            else text.Append((char)b);
        }
        return text.Append('"').ToString();
    }
}
