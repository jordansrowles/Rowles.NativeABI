using System.Diagnostics;

namespace Rowles.NativeABI.Tests.Infrastructure;

/// <summary>Checks headers with the C and C++ compilers of this machine, without building anything.</summary>
internal static class ClientCompiler
{
    /// <summary>Whether this is a Linux machine that also has Clang. On macOS it is the only compiler.</summary>
    private static readonly bool s_clang = OperatingSystem.IsLinux() && (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(folder => File.Exists(Path.Combine(folder, "clang++")));

    /// <summary>Fails if any header gives an error or a warning in any version of C and C++ that programs use.</summary>
    /// <remarks>Each header is included alone, so it must not need another one.</remarks>
    public static void Check(params string[] headers)
    {
        using var folder = new TemporaryFolder();
        for (int i = 0; i < headers.Length; i++)
        {
            File.WriteAllText(Path.Combine(folder.Path, $"header{i}.h"), headers[i]);
            foreach (string extension in new[] { ".c", ".cpp" })
                File.WriteAllText(Path.Combine(folder.Path, $"check{i}{extension}"), $"#include \"header{i}.h\"\nint used{i};\n");
        }
        WindowsCompiler.Prepare();
        // The GNU versions define macros such as linux and unix.
        string[] versions = OperatingSystem.IsWindows() ? ["c11", "c17", "c++17", "c++20"] : ["c11", "gnu17", "c++17", "gnu++20"];
        Parallel.ForEach(versions, version =>
        {
            bool cpp = version.Contains("++", StringComparison.Ordinal);
            string[] files = [.. Enumerable.Range(0, headers.Length).Select(i => $"check{i}{(cpp ? ".cpp" : ".c")}")];
            if (OperatingSystem.IsWindows()) Run(folder.Path, "cl", ["/nologo", "/std:" + version, "/W4", "/WX", "/Zs", .. files]);
            else
                foreach (string compiler in s_clang ? new[] { cpp ? "c++" : "cc", cpp ? "clang++" : "clang" } : [cpp ? "c++" : "cc"])
                    Run(folder.Path, compiler, ["-std=" + version, "-Wall", "-Wextra", "-pedantic-errors", "-Werror", "-fsyntax-only", .. files]);
        });
    }

    private static void Run(string folder, string compiler, string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(compiler, arguments) // NOSONAR: S4036, the developer environment decides which compiler this is.
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        // cl writes its errors to the standard output.
        var output = process.StandardOutput.ReadToEndAsync();
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{compiler} {string.Join(" ", arguments.Take(6))}\n{output.Result}{errors}");
    }
}
