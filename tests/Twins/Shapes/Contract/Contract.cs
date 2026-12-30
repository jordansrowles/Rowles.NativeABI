using Parks.Shapes;
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("shp")]
[assembly: NativeProject(typeof(Area), "shp_area")]
[assembly: NativeProject(typeof(AreaExtras), "shp_area_extras")]

/// <summary>A position in metres.</summary>
[NativeStruct("shp_point")]
internal struct Point
{
    public int X;
    public int Y;
}

/// <summary>Has holes between its fields, which C must agree about.</summary>
[NativeStruct("shp_mixed")]
internal struct Mixed
{
    public byte Tag;
    public long Total;
    public short Count;
    public double Share;
}

/// <summary>Can gain fields later.</summary>
[NativeStruct("shp_summary", Sized = true)]
internal struct Summary
{
    public uint StructSize;
    public int Square;
    public long Edge;
}

internal static class Adapters
{
    [NativeExport("shp_point_move")]
    internal static Point Move(in Point from, int x, int y) => new() { X = from.X + x, Y = from.Y + y };

    [NativeExport("shp_mixed_echo")]
    internal static Mixed Echo(in Mixed value) => value;

    [NativeExport("shp_area_summarise")]
    internal static Summary Summarise(Area area) => new() { Square = area.Width * area.Height, Edge = 2L * (area.Width + area.Height) };

    [NativeExport("shp_summary_total")]
    internal static long Total(in Summary summary) => summary.Square + summary.Edge;

    [NativeExport("shp_points_centre")]
    internal static Point Centre(ReadOnlySpan<Point> points)
    {
        if (points.IsEmpty) throw new ArgumentException("There are no points.", nameof(points));
        long x = 0, y = 0;
        foreach (var point in points) (x, y) = (x + point.X, y + point.Y);
        return new() { X = (int)(x / points.Length), Y = (int)(y / points.Length) };
    }
}
