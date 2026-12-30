namespace Parks.Shapes;

public enum Tiny : sbyte { Low = sbyte.MinValue, None = 0, High = sbyte.MaxValue }
public enum Small : byte { None, All = byte.MaxValue }
public enum Medium : short { Low = short.MinValue, High = short.MaxValue }
public enum MediumPlain : ushort { None, All = ushort.MaxValue }
public enum Plain : uint { None, All = uint.MaxValue }
public enum Large : long { Low = long.MinValue, High = long.MaxValue }
public enum LargePlain : ulong { None, All = ulong.MaxValue }

/// <summary>What visitors may do.</summary>
[Flags]
public enum Access { None = 0, Walk = 1, Cycle = 2, Both = Walk | Cycle, Default = Walk }

/// <summary>An area of a park.</summary>
public sealed class Area
{
    /// <summary>An enum inside a class.</summary>
    public enum Ground { Grass, Gravel = 5 }

    public Area(int width, int height) => (Width, Height) = (width, height);

    public int Width { get; }
    public int Height { get; }
    public Access Allowed { get; set; } = Access.Default;
    public Ground Surface { get; set; }

    public static Tiny EchoTiny(Tiny value) => value;
    public static Small EchoSmall(Small value) => value;
    public static Medium EchoMedium(Medium value) => value;
    public static MediumPlain EchoMediumPlain(MediumPlain value) => value;
    public static Plain EchoPlain(Plain value) => value;
    public static Large EchoLarge(Large value) => value;
    public static LargePlain EchoLargePlain(LargePlain value) => value;
}

/// <summary>The compiler makes hidden types for the blocks, which must not be taken for types of the library.</summary>
public static class AreaExtras
{
    extension(Area area)
    {
        /// <summary>Adds up two lengths.</summary>
        public int Around(int width, int depth) => area is null ? 0 : 2 * (width + depth);
        public bool IsThere => area is not null;
    }

    extension(Area)
    {
        public static int Corners => 4;
    }
}
