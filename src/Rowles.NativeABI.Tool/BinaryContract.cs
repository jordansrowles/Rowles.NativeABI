using System.Diagnostics;
using Rowles.NativeABI.Contracts;

namespace Rowles.NativeABI.Tool;

public static class BinaryContract
{
    /// <param name="target">The system and processor of the library, such as win-x64.</param>
    public static string[] Verify(string path, string target, string header, string contract)
    {
        string tool = OperatingSystem.IsWindows() ? "dumpbin" : "nm";
        var command = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        if (OperatingSystem.IsWindows()) command.ArgumentList.Add("/exports");
        else if (OperatingSystem.IsMacOS()) command.ArgumentList.Add("-gU");
        else
        {
            command.ArgumentList.Add("-D");
            command.ArgumentList.Add("--defined-only");
        }
        command.ArgumentList.Add(Path.GetFullPath(path));
        using var process = Start(command, tool);
        var names = new List<string>();
        while (process.StandardOutput.ReadLine() is { } line)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (OperatingSystem.IsWindows())
            {
                if (parts.Length >= 4 && int.TryParse(parts[0], out _) && parts[2].Length == 8)
                    names.Add(parts[3]);
            }
            else if (parts.Length >= 3 && parts[^2] != "A")
            {
                var name = parts[^1].Split('@')[0];
                names.Add(OperatingSystem.IsMacOS() && name.StartsWith('_') ? name[1..] : name);
            }
        }
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidDataException("Cannot read native exports.");
        return Compare(names, header, contract, target.StartsWith("win-", StringComparison.Ordinal));
    }

    private static Process Start(ProcessStartInfo command, string tool)
    {
        try { return Process.Start(command)!; }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new InvalidDataException(tool + " lists the exports of a library, and it was not found. " + (OperatingSystem.IsWindows()
                ? "Install Visual Studio with the C++ tools, and use its developer command prompt." : "Install binutils, or the command line tools on macOS."), error);
        }
    }

    public static string[] Compare(IEnumerable<string> symbols, string header, string contract, bool windows = false)
    {
        if (contract.StartsWith(Manifest.Marker, StringComparison.Ordinal))
            contract = string.Concat(Manifest.Parse(contract).Entries.Values.Select(e => e.Legacy));
        var expected = contract.Split('\n').Select(line => line.Split('\t'))
            .Where(row => row.Length == 3 && row[2].StartsWith("int32_t ", StringComparison.Ordinal))
            .ToDictionary(row => row[0], row => row[2].Split(" | ")[0], StringComparer.Ordinal);
        if (expected.Count == 0) throw new InvalidDataException("No exports in contract.");
        var declarations = header.Split('\n').Where(line => line.Contains("_API int32_t ", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf(' ') + 1)..].TrimEnd('\r', ';')).ToHashSet(StringComparer.Ordinal);
        var actual = symbols.Where(name => expected.ContainsKey(name) || !FromDotNet(name, windows)).ToHashSet(StringComparer.Ordinal);
        return expected.Keys.Except(actual).Select(name => "Missing symbol " + name)
            .Concat(actual.Except(expected.Keys).Select(name => "Unexpected symbol " + name))
            .Concat(expected.Values.Except(declarations).Select(name => "Missing declaration " + name))
            .Concat(declarations.Except(expected.Values).Select(name => "Unexpected declaration " + name))
            .Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Whether .NET itself exports the symbol. On Windows, a library that uses compression also exports the
    /// functions of the Brotli library that .NET links into it.
    /// </summary>
    private static bool FromDotNet(string name, bool windows) => name is "DotNetRuntimeDebugHeader" or "DotNetRuntimeContractDescriptor"
        || windows && (name.StartsWith("Brotli", StringComparison.Ordinal) || name.StartsWith("_kBrotli", StringComparison.Ordinal));
}
