using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.Build.Framework;
using Task = Microsoft.Build.Utilities.Task;

namespace Rowles.NativeABI.Tasks;

/// <summary>Writes the C header that the generator stored in a library. The library is read and not loaded.</summary>
public sealed class WriteNativeHeader : Task
{
    [Required]
    public string Assembly { get; set; } = "";

    [Required]
    public string Header { get; set; } = "";

    public override bool Execute()
    {
        try
        {
            string path = Path.GetFullPath(Header);
            string? text = Read(Assembly);
            if (text == null)
            {
                Log.LogError($"{Assembly} has no C API, so there is no header to write.");
                return false;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // An unchanged header keeps its date, so C programs that include it are not built again.
            if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text);
            Log.LogMessage(MessageImportance.High, $"{Path.GetFileNameWithoutExtension(Assembly)} -> {path}");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            Log.LogErrorFromException(error);
            return false;
        }
    }

    private static string? Read(string assembly)
    {
        using var stream = File.OpenRead(assembly);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();
        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            if (!metadata.StringComparer.Equals(type.Name, "NativeABIText") || !metadata.StringComparer.Equals(type.Namespace, "Rowles.NativeABI.Runtime")) continue;
            foreach (var member in type.GetFields())
            {
                var field = metadata.GetFieldDefinition(member);
                if (!metadata.StringComparer.Equals(field.Name, "Header")) continue;
                var value = metadata.GetBlobReader(metadata.GetConstant(field.GetDefaultValue()).Value);
                return value.ReadUTF16(value.Length);
            }
        }
        return null;
    }
}
