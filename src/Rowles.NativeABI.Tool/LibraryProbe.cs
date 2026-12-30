using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace Rowles.NativeABI.Tool;

/// <summary>Loads a published library and asks it what it is. That happens in another process, so a broken library cannot end the tool.</summary>
[SuppressMessage("Security", "S6640:Unsafe code blocks should not be used", Justification = "Calls the library through the C types in its header. Every pointer is to a local.")]
internal static unsafe class LibraryProbe
{
    /// <summary>The hidden command that the other process runs.</summary>
    public const string Command = "probe";

    private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(1);

    public static string ThisSystem => (OperatingSystem.IsWindows() ? "win-" : OperatingSystem.IsMacOS() ? "osx-" : "linux-") + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    public static string[] Check(string library, string prefix, Version abi, string identity)
    {
        // The tool is a program of its own when it is installed, and a DLL that dotnet runs otherwise.
        string host = Environment.ProcessPath!;
        var start = new ProcessStartInfo(host) { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) start.ArgumentList.Add(typeof(LibraryProbe).Assembly.Location);
        foreach (string argument in new[] { Command, Path.GetFullPath(library), prefix }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(s_timeout))
        {
            process.Kill(entireProcessTree: true);
            return ["The library did not answer in a minute."];
        }
        if (process.ExitCode != 0) return [$"Loading or calling the library failed with exit code {process.ExitCode}. {errors.Result.Trim()}"];
        string expected = abi + " " + identity, actual = output.Result.Trim();
        return actual == expected ? [] : [$"Expected {expected} The library says {actual}"];
    }

    /// <summary>Runs in the other process. Uses only functions that every library has.</summary>
    public static string Ask(string path, string prefix)
    {
        nint library = NativeLibrary.Load(path);
        nint Function(string name) => NativeLibrary.GetExport(library, prefix + "_" + name);
        static void Succeed(int status, string name)
        {
            if (status != 0) throw new InvalidDataException($"{name} returned {status}.");
        }

        int major, minor, patch, live;
        Succeed(((delegate* unmanaged[Cdecl]<int*, int*, int*, nint*, int>)Function("abi_version"))(&major, &minor, &patch, null), "abi_version");

        // No handle has this number. The details of the error end with the identity of the library.
        nint error = 0;
        var free = (delegate* unmanaged[Cdecl]<nint, nint*, int>)Function("free");
        if (free(nint.MaxValue, &error) == 0 || error == 0) throw new InvalidDataException("free accepted a handle that does not exist.");
        Text text = default;
        Succeed(((delegate* unmanaged[Cdecl]<nint, Text*, nint*, int>)Function("error_detail"))(error, &text, null), "error_detail");
        string detail = Encoding.UTF8.GetString(text.Data, checked((int)text.Length));
        Succeed(((delegate* unmanaged[Cdecl]<Text*, nint*, int>)Function("buffer_free"))(&text, null), "buffer_free");
        Succeed(free(error, null), "free");
        Succeed(((delegate* unmanaged[Cdecl]<int*, nint*, int>)Function("live_handles"))(&live, null), "live_handles");
        if (live != 0) throw new InvalidDataException($"{live} handles are still open.");
        return $"{major}.{minor}.{patch} {detail.Split('\n')[^1]}";
    }

    private struct Text
    {
        public byte* Data;
        public nuint Length;
    }
}
