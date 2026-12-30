using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Rowles.NativeABI.Tool;

/// <summary>What the generator stored in a managed library: its header, its lock and how it was made.</summary>
internal sealed class GeneratedText
{
    /// <summary>Changes when the tool could no longer read what an older or newer generator stored.</summary>
    private const int SupportedFormat = 1;

    private readonly Type _type;

    private GeneratedText(Assembly library, Type type)
    {
        Library = library;
        _type = type;
    }

    public Assembly Library { get; }

    public static string ToolVersion { get; } = typeof(GeneratedText).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    public static GeneratedText Load(string path)
    {
        string name = Path.GetFileName(path);
        using var stream = File.OpenRead(path);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();
        if (!metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Any(t =>
            metadata.StringComparer.Equals(t.Name, "NativeABIText") && metadata.StringComparer.Equals(t.Namespace, "Rowles.NativeABI.Runtime")))
            throw new InvalidDataException($"{name} has no C API. Use the managed DLL of the project that has the attributes.");
        var runtime = metadata.AssemblyReferences.Select(metadata.GetAssemblyReference)
            .Where(r => metadata.StringComparer.Equals(r.Name, "System.Runtime")).Select(r => r.Version.Major).FirstOrDefault();
        if (runtime > Environment.Version.Major)
            throw new InvalidDataException($"{name} needs .NET {runtime}. Run nativeabi with that runtime or later. This process uses .NET {Environment.Version}.");
        var library = Assembly.LoadFrom(Path.GetFullPath(path));
        if (library.GetType("Rowles.NativeABI.Runtime.NativeABIText") is not { } type)
            throw new InvalidDataException($"{name} contains a C API but .NET {Environment.Version} could not load it. Check the runtime and dependencies.");
        if (type.GetField("Format")?.GetRawConstantValue() is not SupportedFormat)
            throw new InvalidDataException($"{name} was made with Rowles.NativeABI {type.GetField("Generator")?.GetRawConstantValue() ?? "of an unknown version"}, " +
                $"and this is nativeabi {ToolVersion}. Use the same version of both.");
        return new(library, type);
    }

    public string this[string field] => (string)_type.GetField(field)!.GetRawConstantValue()!;

    /// <summary>Compares the struct layouts in the header with the ones .NET uses here. Empty when they agree.</summary>
    public string LayoutErrors()
    {
        try { return (string)_type.GetMethod("VerifyLayouts")!.Invoke(null, null)!; }
        catch (TargetInvocationException error) when (error.InnerException is FileNotFoundException missing)
        {
            throw new InvalidDataException($"The library needs {missing.FileName?.Split(',')[0]}, which .NET {Environment.Version} does not have. Run the tool with the .NET version of the library.", error);
        }
    }
}
