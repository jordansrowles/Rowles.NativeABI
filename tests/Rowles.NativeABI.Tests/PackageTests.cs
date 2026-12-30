using System.Text.RegularExpressions;
using Rowles.NativeABI.Tests.Infrastructure;

namespace Rowles.NativeABI.Tests;

/// <summary>Follows the start of the guide in a new project, away from the settings of this repository.</summary>
public sealed class PackageTests
{
    [Fact(Explicit = true)]
    public async Task TheGuideWorks()
    {
        var cancel = TestContext.Current.CancellationToken;
        string guide = (await File.ReadAllTextAsync(Path.Combine(Repository.Root, "docs", "guide.md"), cancel)).ReplaceLineEndings("\n");
        string Code(string language) => Regex.Match(guide, $"```{language}\n(.*?)```", RegexOptions.Singleline).Groups[1].Value;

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
        Assert.Contains("/** How long it takes to feed the ducks, in seconds. */", await File.ReadAllTextAsync(Local("out/Park.h"), cancel));

        string program = await NativeBuild.Compile(NativeBuild.Library(Local("out"), "Park"), Local("main.c"), cpp: false);
        Assert.Equal("180 seconds", (await NativeBuild.Run(folder.Path, program)).Trim());

        // The header can go somewhere else, or nowhere.
        await NativeBuild.Run(folder.Path, "dotnet", "publish", "-c", "Release", "-r", NativeBuild.Rid, "-o", "moved", packages, "-p:NativeABIHeaderPath=include/park.h");
        Assert.Equal(await File.ReadAllTextAsync(Local("out/Park.h"), cancel), await File.ReadAllTextAsync(Local("include/park.h"), cancel));
        Assert.Empty(Directory.GetFiles(Local("moved"), "*.h"));
        await NativeBuild.Run(folder.Path, "dotnet", "publish", "-c", "Release", "-r", NativeBuild.Rid, "-o", "without", packages, "-p:NativeABIWriteHeader=false");
        Assert.Empty(Directory.GetFiles(Local("without"), "*.h"));
    }
}
