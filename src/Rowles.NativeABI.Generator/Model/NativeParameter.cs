namespace Rowles.NativeABI.Generator.Model;

/// <summary>One C parameter produced from (part of) a managed parameter.</summary>
internal sealed class NativeParameter
{
    public NativeValue Value;
    public string CType;      // type in the header
    public string CsType;     // blittable type in the export
    public string Name;
}
