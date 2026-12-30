using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rowles.NativeABI.Tool;

/// <summary>A native library, read without loading it, so it can be for another system.</summary>
public sealed partial class LibraryFile
{
    private readonly byte[] _bytes;

    public LibraryFile(string path)
    {
        Path = path;
        _bytes = File.ReadAllBytes(path);
    }

    public string Path { get; }

    /// <summary>The system and processor that the library is for, such as linux-x64.</summary>
    public string Target
    {
        get
        {
            ReadOnlySpan<byte> bytes = _bytes;
            if (bytes.Length > 64 && bytes.StartsWith("\u007fELF"u8))
                return "linux-" + Processor(BinaryPrimitives.ReadUInt16LittleEndian(bytes[18..]));
            if (bytes.Length > 64 && bytes.StartsWith("MZ"u8) && BinaryPrimitives.ReadInt32LittleEndian(bytes[60..]) is var at and > 0 && at < bytes.Length - 6)
                return "win-" + Processor(BinaryPrimitives.ReadUInt16LittleEndian(bytes[(at + 4)..]));
            if (bytes.Length > 64 && BinaryPrimitives.ReadUInt32LittleEndian(bytes) == 0xFEEDFACF)
                return "osx-" + Processor(BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]));
            throw new InvalidDataException(Path + " is not a 64-bit native library. Use the file that dotnet publish made.");
        }
    }

    // The numbers of the ELF, PE and Mach-O formats.
    private static string Processor(uint machine) => machine switch
    {
        0x3E or 0x8664 or 0x01000007 => "x64",
        0xB7 or 0xAA64 or 0x0100000C => "arm64",
        _ => "unknown"
    };

    /// <summary>The identities that the generator put in the library. There is one, unless it links another library made in the same way.</summary>
    public string[] Identities() =>
        [.. Identity().Matches(Encoding.Latin1.GetString(_bytes)).Select(match => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(match.Value))).Distinct()];

    public static string Sha256(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    [GeneratedRegex(@"C API [a-z0-9]{64}, library version [^\0-\x1f]*")]
    private static partial Regex Identity();
}
