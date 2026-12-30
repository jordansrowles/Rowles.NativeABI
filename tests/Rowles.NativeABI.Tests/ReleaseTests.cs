using System.Reflection;
using System.Text;
using Rowles.NativeABI.Tests.Infrastructure;
using Rowles.NativeABI.Tool;
using static Rowles.NativeABI.Tests.Infrastructure.GeneratedCode;

namespace Rowles.NativeABI.Tests;

/// <summary>Telling libraries apart without running them. The native tests swap the files of real releases.</summary>
public sealed class ReleaseTests
{
    private static byte[] Image(int start, byte[] magic, int machineAt, ushort machine, string text)
    {
        var bytes = new byte[256];
        magic.CopyTo(bytes, 0);
        if (start != 0) bytes[60] = (byte)start;
        BitConverter.TryWriteBytes(bytes.AsSpan(machineAt), machine);
        return [.. bytes, .. Encoding.UTF8.GetBytes(text), 0, 1, 2];
    }

    [Theory]
    [InlineData("\u007fELF", 0, 18, 0x3E, "linux-x64")]
    [InlineData("\u007fELF", 0, 18, 0xB7, "linux-arm64")]
    [InlineData("MZ", 128, 132, 0x8664, "win-x64")]
    [InlineData("MZ", 128, 132, 0xAA64, "win-arm64")]
    public void ALibrarySaysWhatItIsFor(string magic, int start, int machineAt, int machine, string target)
    {
        using var folder = new TemporaryFolder();
        string path = Path.Combine(folder.Path, "park"), identity = $"C API {new string('a', 64)}, library version 1.2.0-größe";
        File.WriteAllBytes(path, Image(start, Encoding.Latin1.GetBytes(magic), machineAt, (ushort)machine, identity));
        var library = new LibraryFile(path);
        Assert.Equal(target, library.Target);
        Assert.Equal([identity], library.Identities());
    }

    [Fact]
    public void AManagedFileIsNotANativeLibrary()
    {
        using var folder = new TemporaryFolder();
        string path = Path.Combine(folder.Path, "text.so");
        File.WriteAllText(path, "Not a library.");
        Assert.Throws<InvalidDataException>(() => new LibraryFile(path).Target);
        Assert.Empty(new LibraryFile(path).Identities());
    }

    [Fact]
    public void TheIdentityChangesWithTheApi()
    {
        string Identity(string code) => Text(Generate(code), "Identity");
        string first = Identity(Api);
        Assert.Matches("^C API [0-9a-f]{64}, library version ", first);
        Assert.Equal(first, Identity(Api.Replace("* 60", "* 61")));
        Assert.NotEqual(first, Identity(Api.Replace("Plants, Meat", "Plants, Fish, Meat")));

        // Bug reports have it too.
        var library = Load(Generate(Api));
        var failure = Activator.CreateInstance(library.GetType("Rowles.NativeABI.Runtime.NativeError")!, new InvalidOperationException("The gate is stuck."))!;
        string detail = (string)library.GetType("Rowles.NativeABI.Runtime.NativeCommon")!.GetMethod("ErrorDetail")!.Invoke(null, [failure])!;
        Assert.StartsWith("System.InvalidOperationException: The gate is stuck.", detail);
        Assert.EndsWith("\n" + first, detail);
    }

    [Fact]
    public void TheToolExplainsLibrariesItCannotRead()
    {
        using var folder = new TemporaryFolder();
        string path = Path.Combine(folder.Path, "Other.dll");
        File.Copy(typeof(FactAttribute).Assembly.Location, path);
        var error = Assert.Throws<InvalidDataException>(() => GeneratedText.Load(path));
        Assert.Contains("Other.dll has no C API", error.Message);
        Assert.Equal(typeof(Generator.NativeABIGenerator).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0], GeneratedText.ToolVersion);
    }
}
