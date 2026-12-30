using System.Text.RegularExpressions;
using Rowles.NativeABI.Tests.Infrastructure;

namespace Rowles.NativeABI.Tests;

/// <summary>Follows the README of the package in a new project, away from the settings of this repository.</summary>
public sealed class PackageTests
{
    [Fact(Explicit = true)]
    public async Task TheReadmeWorks()
    {
        var cancel = TestContext.Current.CancellationToken;
        string readme = (await File.ReadAllTextAsync(Path.Combine(Repository.Root, "src", "Rowles.NativeABI", "README.md"), cancel)).ReplaceLineEndings("\n");
        string Code(string language) => Regex.Match(readme, $"```{language}\n(.*?)```", RegexOptions.Singleline).Groups[1].Value;

        string feed = await NativeBuild.Feed();
        using var folder = new TemporaryFolder();
        string Local(string name) => Path.Combine(folder.Path, name);
        // MSBuild stops at the first of these that it finds, so the ones for this repository do not apply.
        foreach (string name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
            await File.WriteAllTextAsync(Local(name), "<Project />", cancel);
        File.Copy(feed, Local("nuget.config"));
        await File.WriteAllTextAsync(Local("Park.csproj"), Code("xml").Replace("net10.0", NativeBuild.Framework, StringComparison.Ordinal), cancel);
        await File.WriteAllTextAsync(Local("Feeding.cs"), Code("csharp"), cancel);
        await File.WriteAllTextAsync(Local("main.c"), Code("c"), cancel);

        string packages = "-p:RestorePackagesPath=" + NativeBuild.Packages, managed = Local($"bin/Release/{NativeBuild.Framework}/Park.dll");
        await NativeBuild.Run(folder.Path, "dotnet", "build", "-c", "Release", packages);
        await NativeBuild.Tool("accept", managed, Local("native-abi.lock"));
        await NativeBuild.Run(folder.Path, "dotnet", "publish", "-c", "Release", "-r", NativeBuild.Rid, "-o", "out", packages);
        await NativeBuild.Tool("header", managed, Local("out/park.h"));
        Assert.Contains("/** How long it takes to feed the ducks, in seconds. */", await File.ReadAllTextAsync(Local("out/park.h"), cancel));

        string program = await NativeBuild.Compile(Local("out/Park" + NativeBuild.Extension), Local("main.c"), cpp: false);
        Assert.Equal("180 seconds", (await NativeBuild.Run(folder.Path, program)).Trim());
    }
}
