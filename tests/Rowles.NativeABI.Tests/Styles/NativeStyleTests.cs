namespace Rowles.NativeABI.Tests.Styles;

/// <summary>Publishes both styles of every set and runs the same programs with them.</summary>
public sealed class NativeStyleTests
{
    public static TheoryData<string> Sets => TwinSets.All;

    [Theory(Explicit = true)]
    [MemberData(nameof(Sets))]
    public async Task ProgramsWorkWithEitherLibrary(string set)
    {
        string folder = Path.Combine(TwinSets.Root, set), contract = Path.Combine(folder, "native-abi.lock");
        string[] libraries = await Task.WhenAll(new[] { "Inside", "Outside" }.Select(style =>
            NativeBuild.Publish(Path.Combine(folder, style, $"{set}.{style}.csproj"), $"{set}.{style}", contract)));
        string header = Path.Combine(Path.GetDirectoryName(libraries[0])!, set + ".Inside.h");
        Assert.Equal(await Read(header), await Read(Path.Combine(Path.GetDirectoryName(libraries[1])!, set + ".Outside.h")));

        await NativeBuild.Run(NativeBuild.Output, NativeBuild.Python, Path.Combine(TwinSets.Root, "check.py"), libraries[0], libraries[1], header, contract);

        string prefix = (await Read(contract)).Split('_')[0];
        File.Copy(header, Path.Combine(Path.GetDirectoryName(header)!, prefix + ".h"));
        string swapped = Directory.CreateDirectory(Path.Combine(NativeBuild.Output, set + ".Swapped")).FullName;
        File.Copy(libraries[1], Path.Combine(swapped, Path.GetFileName(libraries[0])));
        foreach (bool cpp in new[] { false, true })
        {
            string program = await NativeBuild.Compile(libraries[0], Path.Combine(folder, "client.c"), cpp, TwinSets.Root);
            string expected = await NativeBuild.Run(Path.GetDirectoryName(program)!, program);
            Assert.Contains("checks passed", expected);

            // The same program, beside the library that was made outside. It is not built again.
            string moved = Path.Combine(swapped, Path.GetFileName(program));
            File.Copy(program, moved);
            Assert.Equal(expected, await NativeBuild.Run(swapped, moved));
        }
    }

    private static Task<string> Read(string path) => File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
}
