using System.Diagnostics;
using System.Runtime.InteropServices;
using Rowles.NativeABI.Tests.Infrastructure;

namespace Rowles.NativeABI.Tests;

/// <summary>Packs the library, then publishes and checks native libraries that use the package.</summary>
/// <remarks>Everything goes below artifacts/native, in a folder for each framework, so both frameworks can be tested at the same time.</remarks>
internal sealed class NativeBuild
{
    public static readonly string Framework = $"net{Environment.Version.Major}.0";
    public static readonly string Rid = RuntimeInformation.RuntimeIdentifier;
    private static readonly string s_tools = Path.Combine(Output, "tools");
    private static readonly string s_tool = Path.Combine(s_tools, OperatingSystem.IsWindows() ? "nativeabi.exe" : "nativeabi");
    private static readonly Lock s_log = new();
    private static readonly Lazy<Task> s_package = new(Pack);
    private static readonly string[] s_settings = ["-c", "Release", "-m:2", "-p:NuGetAudit=false", "-p:ArtifactsPath=" + Path.Combine(Output, "build")];

    // Each publish runs a compiler that can use a gigabyte.
    private static readonly SemaphoreSlim s_publishing = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));

    static NativeBuild() => WindowsCompiler.Prepare();

    public static string Python => OperatingSystem.IsWindows() ? "python" : "python3";
    public static string Output => Path.Combine(Repository.Root, "artifacts", "native", Framework);
    /// <summary>The settings that find the packed library. Packs it first.</summary>
    public static async Task<string> Feed()
    {
        await s_package.Value;
        return Path.Combine(Output, "nuget.config");
    }

    public static string Packages => Path.Combine(Output, "packages");

    private static async Task Pack()
    {
        // A package that keeps its version would otherwise come from the copy that the last run unpacked.
        if (Directory.Exists(Output)) Directory.Delete(Output, recursive: true);
        string feed = Directory.CreateDirectory(Path.Combine(Output, "feed")).FullName;
        await File.WriteAllTextAsync(Path.Combine(Output, "nuget.config"), $"""
            <configuration>
              <packageSources><clear /><add key="local" value="{feed}" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
              <packageSourceMapping>
                <packageSource key="local"><package pattern="Rowles.NativeABI" /><package pattern="Rowles.NativeABI.*" /></packageSource>
                <packageSource key="nuget.org"><package pattern="*" /></packageSource>
              </packageSourceMapping>
            </configuration>
            """);
        foreach (string project in new[] { "src/Rowles.NativeABI", "src/Rowles.NativeABI.Tool" })
            await Run(Repository.Root, "dotnet", ["pack", project, .. s_settings, "-o", feed]);
        await Run(Output, "dotnet", "tool", "install", "Rowles.NativeABI.Tool", "--prerelease", "--framework", Framework,
            "--tool-path", s_tools, "--configfile", Path.Combine(Output, "nuget.config"));
    }

    /// <summary>Runs a program and requires it to succeed.</summary>
    public static Task<string> Run(string directory, string command, params string[] arguments) => Run(directory, 0, command, arguments);

    private static async Task<string> Run(string directory, int exitCode, string command, string[] arguments)
    {
        var start = new ProcessStartInfo(command, arguments)
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        // An installed tool does not find .NET if it is in a folder of the user's own.
        start.Environment["DOTNET_ROOT"] = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        using var process = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(command == "dotnet" ? TimeSpan.FromMinutes(15) : TimeSpan.FromMinutes(5));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
        string log = await stdout + await stderr;
        lock (s_log) File.AppendAllText(Path.Combine(Output, "commands.log"), $"{command} {string.Join(" ", arguments)}\n{log}\n");
        Assert.True(process.ExitCode == exitCode, $"{command} {string.Join(" ", arguments)}\nexited with {process.ExitCode}\n{log}");
        return log;
    }

    /// <summary>Publishes a project and checks the result against its header and lock file.</summary>
    /// <param name="project">The project file, from the root of the repository or as a full path.</param>
    /// <param name="contract">The lock file.</param>
    /// <param name="committed">Whether the lock file must also match the last commit, as a release should require.</param>
    /// <returns>The path of the native library. Its header is beside it, named after the assembly.</returns>
    public static async Task<string> Publish(string project, string assembly, string contract, bool committed = false)
    {
        string library = await Publish(project, assembly, committed ? ["-p:NativeABIRequireLock=true"] : []);
        string directory = Path.GetDirectoryName(library)!, managed = Managed(project, assembly);
        await Tool("verify", managed, library, Path.Combine(directory, assembly + ".h"), contract, "--run", "--json");
        await Tool("report", managed, "--json");
        string candidate = Path.Combine(directory, "review.tsv"), baseline = Path.Combine(directory, "reviewed.tsv");
        await Tool("review", managed, candidate, "-");
        await Tool("accept-review", candidate, baseline);
        await Tool("review", managed, candidate, baseline, "--strict", "--json");
        if (OperatingSystem.IsLinux()) Assert.Contains("NODELETE", await Run(Output, "readelf", "-d", library));
        return library;
    }

    /// <summary>Selects some operations and publishes them as a frozen API.</summary>
    /// <returns>The paths of the native library and its manifest.</returns>
    public static async Task<(string Library, string Manifest)> PublishFrozen(string project, string assembly, string name, params string[] selection)
    {
        await Dotnet("build", project);
        string manifest = Path.Combine(Output, name + ".lock");
        await Tool(["select", Managed(project, assembly), manifest, "0.2.0", .. selection]);
        string library = await Publish(project, assembly,
            ["-p:NativeABIMode=Frozen", "-p:NativeABIContractPath=" + manifest, "-p:NativeABIExpectedVersion=0.2.0"], name);
        await Tool("verify", Managed(project, assembly), library, Path.Combine(Path.GetDirectoryName(library)!, assembly + ".h"), manifest, "--run", "--json");
        return (library, manifest);
    }

    private static async Task<string> Publish(string project, string assembly, string[] options, string? name = null)
    {
        string directory = Path.Combine(Output, name ?? Path.GetFileNameWithoutExtension(project));
        await Dotnet("publish", project, [.. options, "-o", directory]);
        // Publishing writes the header. The tool can write it too, and both must be the same.
        string header = Path.Combine(Output, "tool-" + Path.GetFileName(directory) + ".h");
        await Tool("header", Managed(project, assembly), header);
        Assert.Equal(await File.ReadAllTextAsync(header, TestContext.Current.CancellationToken),
            await File.ReadAllTextAsync(Path.Combine(directory, assembly + ".h"), TestContext.Current.CancellationToken));
        return Library(directory, assembly);
    }

    /// <summary>Finds a published library. Since .NET 11 its name starts with lib, except on Windows.</summary>
    public static string Library(string directory, string assembly)
    {
        string extension = OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
        return Assert.Single(new[] { "", "lib" }.Select(prefix => Path.Combine(directory, prefix + assembly + extension)), File.Exists);
    }

    private static async Task Dotnet(string command, string project, params string[] options)
    {
        await s_package.Value;
        string fallback = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        await s_publishing.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            await Run(Repository.Root, "dotnet", [command, project, .. s_settings, "-f", Framework, "-r", Rid,
                "-p:UseNativePackage=true", "-p:IlcSingleThreaded=true", "-p:RestorePackagesPath=" + Packages,
                "-p:RestoreFallbackFolders=" + fallback, "-p:RestoreConfigFile=" + Path.Combine(Output, "nuget.config"), .. options]);
        }
        finally { s_publishing.Release(); }
    }

    /// <summary>Compiles a client beside the library, with warnings as errors.</summary>
    /// <param name="headers">Another folder with headers.</param>
    /// <returns>The path of the program.</returns>
    public static async Task<string> Compile(string library, string source, bool cpp, string headers = ".")
    {
        string directory = Path.GetDirectoryName(library)!;
        string client = Path.GetFileNameWithoutExtension(source) + (cpp ? "-cpp" : "-c");
        if (OperatingSystem.IsWindows())
        {
            // Both languages can compile at the same time, so each has its own object file.
            string compiled = client + ".obj";
            client += ".exe";
            await Run(directory, "cl", "/nologo", "/W4", "/WX", "/I.", "/I" + headers, cpp ? "/std:c++17" : "/std:c11",
                (cpp ? "/Tp" : "/Tc") + source, Path.ChangeExtension(library, ".lib"), "/Fo" + compiled, "/Fe:" + client);
        }
        else
        {
            bool mac = OperatingSystem.IsMacOS();
            await Run(directory, cpp ? "c++" : "cc", cpp ? "-std=c++17" : "-std=c11",
                "-Wall", "-Wextra", "-Werror", "-pedantic", "-I.", "-I" + headers, "-x", cpp ? "c++" : "c", source,
                "-x", "none", "-L.", mac ? library : "-l:" + Path.GetFileName(library),
                mac ? "-Wl,-rpath,@loader_path" : "-Wl,-rpath,$ORIGIN", "-o", client);
        }
        return Path.Combine(directory, client);
    }

    public static string Managed(string project, string assembly) =>
        Path.Combine(Output, "build", "bin", Path.GetFileNameWithoutExtension(project), $"release_{Framework}_{Rid}", assembly + ".dll");

    /// <summary>Runs the tool that was installed from its package.</summary>
    public static Task<string> Tool(params string[] arguments) => Run(Output, 0, s_tool, arguments);

    /// <summary>Runs the tool and requires it to find a problem.</summary>
    public static Task<string> ToolFails(params string[] arguments) => Run(Output, 1, s_tool, arguments);
}
