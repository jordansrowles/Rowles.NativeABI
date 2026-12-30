using System.Text;

namespace Rowles.NativeABI.Tests.Styles;

/// <summary>Writes a small library with a mixture of everything the generator accepts, refuses or has to name.</summary>
/// <remarks>The same seed always gives the same library, so a failure can be repeated.</remarks>
internal sealed class RandomApi
{
    private static readonly string[] s_plain =
        ["int", "int", "string", "string?", "bool", "byte", "long", "double", "char", "nuint", "float", "int?", "Guid", "TimeSpan", "Season", "Pace", "Season?"];

    private static readonly string[] s_lists =
        ["int[]", "int[]?", "string[]", "List<int>", "IReadOnlyList<string>", "IEnumerable<double>", "HashSet<string>", "Season[]", "byte[]", "ReadOnlyMemory<byte>"];

    private static readonly string[] s_odd = ["decimal", "DateTime", "Dictionary<string, int>", "Func<int>", "Task", "Task<int>", "ValueTask<string?>", "ValueTask", "int[][]", "object?", "Version"];
    private static readonly string[] s_constants =
        ["int Most = 5", "string Motto = \"\\\"Mind\\\" the ducks??/ \\u00a3\"", "double Slope = 0.1", "float Shade = 1e-30f", "long Deepest = long.MinValue", "Season Best = Season.Fall", "Pace Usual = (Pace)9",
         "decimal Rate = 1.5m", "double Nowhere = double.NaN", "bool Fenced = true", "string? Nobody = null", "char Marker = '\\n'", "int MOST = 6", "int SpringSpring = 7"];
    private static readonly string[] s_operators =
        ["int operator +({0} left, int right)", "{0} operator +({0} left, {0} right)", "int operator -({0} garden)", "bool operator !({0}? garden)", "{0} operator ++({0} garden)", "explicit operator int({0} garden)",
         "implicit operator {0}(string name)", "explicit operator Season({0} garden)", "long operator <<({0} garden, int by)", "bool operator true({0} garden) => true; public static bool operator false({0} garden)"];
    private static readonly string[] s_methods = ["Open", "Close", "Count", "Get", "Feed", "GetName", "New", "Free", "ListCount", "Default"];
    private static readonly string[] s_parameters = ["value", "name", "count", "register", "@class", "result", "self", "handle", "error", "longName", "mark", "exception"];
    private static readonly string[] s_types = ["Park", "Gate", "Tree", "Bench", "Park", "Systems", "Error"];

    private readonly Random _random;
    private readonly List<string> _classes = [];

    private RandomApi(int seed) => _random = new Random(seed);

    public static (string Library, string Contract) Create(int seed) => new RandomApi(seed).Write();

    private bool Chance(int percent) => _random.Next(100) < percent;
    private string Pick(IReadOnlyList<string> items) => items[_random.Next(items.Count)];

    private string Type(bool result) => _random.Next(20) switch
    {
        < 10 => Pick(s_plain),
        < 14 => Pick(s_lists),
        < 17 when _classes.Count > 0 => Pick(_classes) + (Chance(30) ? "?" : ""),
        < 18 when _classes.Count > 0 => $"IReadOnlyList<{Pick(_classes)}>",
        18 when result => $"(int Count, {Pick(s_plain)} Other)",
        18 => "ReadOnlySpan<int>",
        _ => Pick(s_odd)
    };

    private string Default(string type) => Chance(70) ? "" : type switch
    {
        "int" => " = 3", "string" => " = \"tea \\\"and\\\" cake\"", "string?" or "int?" or "Season?" => " = null", "bool" => " = true",
        "double" => " = 0.1", "float" => " = 1.5f", "char" => " = '\\n'", "Season" => " = Season.Autumn", "long" => " = -1", _ => ""
    };

    private (string Written, string Key) Parameters(bool extension = false)
    {
        var names = s_parameters.OrderBy(_ => _random.Next()).Take(_random.Next(4)).ToArray();
        var written = new List<string>();
        var types = new List<string>();
        bool optional = false;
        foreach (string name in names)
        {
            string type = Type(result: false);
            string reference = !optional && !extension && Chance(8) && type is "int" or "Season" or "double" ? Pick(["ref ", "out ", "in "]) : !optional && !extension && type != "ReadOnlySpan<int>" && Chance(12) ? "out " : "";
            string value = reference.Length == 0 ? Default(type) : "";
            if (optional && value.Length == 0) continue;
            optional |= value.Length != 0;
            written.Add(reference + type + " " + name + value);
            types.Add((reference.Length == 0 ? "" : "&") + type.TrimEnd('?'));
        }
        return (string.Join(", ", written), string.Join(",", types));
    }

    private string Comment() => Chance(40) ? $"/// <summary>Uses <see cref=\"Season\"/> &amp; {Pick(s_methods)}  */ twice.</summary>\n" : "";

    private void Members(StringBuilder code, string name, bool isStatic, bool isRecord)
    {
        var used = new HashSet<string> { "GetName()" };
        string modifier = isStatic ? "static " : "";
        if (!isStatic && !isRecord)
            for (int i = _random.Next(3); i > 0; i--)
            {
                var (parameters, key) = Parameters();
                if (used.Add("new(" + key + ")")) code.Append($"{Comment()}public {name}({parameters}) => throw null!;\n");
            }
        for (int i = _random.Next(3); i > 0; i--)
        {
            string property = Pick(["Size", "Label", "Owner", "First"]);
            if (used.Add(property)) code.Append($"{Comment()}public {modifier}{Type(result: true)} {property} {{ get => throw null!; {Pick(["", "set {}", "internal set {}", isStatic ? "" : "init {}"])} }}\n");
        }
        for (int i = _random.Next(3); i > 0; i--)
        {
            string field = Pick(["Size", "Label", "Owner", "Depth", "size"]), type = Type(result: true);
            if (type != "ReadOnlySpan<int>" && used.Add(field)) code.Append($"{Comment()}public {modifier}{Pick(["", "readonly ", "volatile "]).Replace("volatile ", type is "int" or "string" ? "volatile " : "")}{type} {field} = default!;\n");
        }
        for (int i = _random.Next(3); i > 0; i--)
        {
            string constant = Pick(s_constants);
            if (used.Add(constant.Split(' ')[1])) code.Append($"{Comment()}public const {constant};\n");
        }
        if (!isStatic)
        {
            for (int i = _random.Next(3); i > 0; i--)
            {
                string made = Pick(s_operators);
                if (used.Add(made)) code.Append($"{Comment()}public static {string.Format(made, name)} => throw null!;\n");
            }
            foreach (string key in new[] { "int", "string", "Season" }.Where(_ => Chance(15)))
                code.Append($"{Comment()}public {Pick(s_plain)} this[{key} at] {{ get => throw null!; {Pick(["", "set {}"])} }}\n");
            if (Chance(20)) code.Append("public override string ToString() => \"\";\n");
            if (Chance(20) && !isRecord && used.Add("new(copy)")) code.Append($"public {name}({name} other) => throw null!;\n");
            if (Chance(10) && used.Add("Deconstruct")) code.Append("public void Deconstruct(out int size, out string? label) => throw null!;\n");
        }
        for (int i = _random.Next(1, 7); i > 0; i--)
        {
            string method = Pick(s_methods);
            var (parameters, key) = Parameters();
            if (!used.Add(method + "(" + key + ")")) continue;
            if (Chance(5)) code.Append("[Obsolete]\n");
            string access = Chance(12) ? "internal" : Chance(5) ? "private" : "public";
            code.Append($"{Comment()}{access} {(isStatic || Chance(15) ? "static " : "")}{(Chance(25) ? "void" : Type(result: true))} {method}{(Chance(4) ? "<T>" : "")}({parameters}) => throw null!;\n");
        }
    }

    private (string, string) Write()
    {
        var code = new StringBuilder();
        var contract = new StringBuilder("using Rowles.NativeABI.Attributes;\n[assembly: NativeLibrary(\"park\"" + (Chance(30) ? ", Strip = \"Park\"" : "") + ")]\n");
        code.Append("namespace Parks;\npublic enum Season { Spring, Summer = 5, Autumn = 2, Fall = 2 }\npublic enum Pace : short { Slow = -1, Fast }\npublic sealed class Anchor { }\n");
        var projected = new List<string>();
        int count = _random.Next(2, 6);
        var made = new HashSet<string>();
        var open = new List<string>();
        for (int i = 0; i < count; i++)
        {
            string space = Chance(75) ? "" : Pick(["North", "South"]);
            string name = Pick(s_types), full = "global::Parks." + (space.Length == 0 ? "" : space + ".") + name;
            if (!made.Add(full)) continue;
            bool isStatic = Chance(20), isRecord = !isStatic && Chance(15), isDisposable = !isStatic && Chance(30), isSealed = !isStatic && Chance(50);
            string parent = !isStatic && !isRecord && open.Count > 0 && Chance(40) ? Pick(open) : "";
            string bases = string.Join(", ", new[] { parent, isDisposable ? "IDisposable" : "" }.Where(text => text.Length != 0));
            if (space.Length != 0) code.Append($"public static partial class {space}Marker {{ }}\n");
            var body = new StringBuilder();
            Members(body, name, isStatic, isRecord);
            if (isDisposable) body.Append("public void Dispose() {}\n");
            // Something to derive from always has a constructor that a derived type can use.
            if (!isStatic && !isRecord) body.Append($"protected internal {name}(Anchor a, Anchor b, Anchor c, Anchor d, Anchor e) {{}}\n");
            string text = $"{Comment()}public {(isStatic ? "static " : isSealed ? "sealed " : "")}{(isRecord ? "record" : "class")} {name}{(bases.Length == 0 ? "" : " : " + bases)}\n{{\n{body}}}\n";
            if (parent.Length != 0)
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(public|protected internal) " + name + @"\((.*)\) (=> throw null!;|\{\})", match => $"{match.Groups[1]} {name}({match.Groups[2]}) : base(null!, null!, null!, null!, null!) {(match.Groups[3].Value == "{}" ? "{}" : "=> throw null!;")}");
            _spaces.TryAdd(space, new());
            _spaces[space].Append(text);
            if (!isStatic) _classes.Add(full);
            if (!isStatic && !isRecord && !isSealed) open.Add(full);
            projected.Add(full);
        }
        if (_spaces.TryGetValue("", out var top)) code.Append(top);
        foreach (var (space, text) in _spaces.Where(pair => pair.Key.Length != 0))
            code = new StringBuilder(code.ToString()).Append("\n}\nnamespace Parks." + space + "\n{\n").Append(text);
        string library = code.ToString().Replace("namespace Parks;", "namespace Parks\n{") + "\n}\n";

        string tasks = Chance(50) ? ", Async = true" : "";
        if (Chance(70))
            contract.Append($"[assembly: NativeProjectAssembly(typeof(global::Parks.Anchor){(Chance(75) ? ", SkipUndecided = true" : "")}{(Chance(15) ? ", Except = new[] { \"Parks.North\" }" : "")}{tasks})]\n");
        else
            for (int i = 0; i < projected.Count; i++)
                contract.Append($"[assembly: NativeProject(typeof({projected[i]}), \"park_item{i}\"{tasks})]\n");
        return (library, contract.ToString());
    }

    private readonly SortedDictionary<string, StringBuilder> _spaces = new(StringComparer.Ordinal);
}
