namespace Parks.Values;

/// <summary>How a park feels.</summary>
public enum Mood : byte
{
    Calm,
    Busy = 7
}

/// <summary>Gives back what it was given, for each kind of value.</summary>
public static class Echo
{
    /// <summary>Gives back a truth value.</summary>
    public static bool Flag(bool value) => value;
    public static sbyte Int8(sbyte value) => value;
    public static byte UInt8(byte value) => value;
    public static short Int16(short value) => value;
    public static ushort UInt16(ushort value) => value;
    public static int Int32(int value) => value;
    public static uint UInt32(uint value) => value;
    public static long Int64(long value) => value;
    public static ulong UInt64(ulong value) => value;
    public static float Single(float value) => value;
    public static double Double(double value) => value;
    public static char Letter(char value) => value;
    public static nuint Size(nuint value) => value;
    public static nint Address(nint value) => value;
    public static Mood Mood(Mood value) => value;
    public static string Text(string value) => value;
    public static string? MaybeText(string? value) => value;
    public static Guid Id(Guid value) => value;
    public static TimeSpan Wait(TimeSpan value) => value;
    public static int? MaybeNumber(int? value) => value;
    public static Mood? MaybeMood(Mood? value) => value;
    public static long MaybeWait(TimeSpan? value) => value?.Ticks ?? -1;
    public static byte[] Bytes(ReadOnlySpan<byte> value) => value.ToArray();
    public static ReadOnlyMemory<float> Heat(ReadOnlySpan<float> value) => value.ToArray();

    /// <summary>Joins values that all have a default.</summary>
    public static string Defaults(int count = 3, string name = "Kew \"Gardens\"", double area = 1.5, Mood mood = Values.Mood.Busy, char letter = 'k', string? note = null) =>
        $"{count}|{name}|{area.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{mood}|{letter}|{note ?? "none"}";

    /// <summary>Adds parameters whose names mean something in C or C++.</summary>
    public static int Keywords(int register, int @delete, int @class, int union) => register + @delete + @class + union;

    public static (int Count, string Name) Pair(int count, string name) => (count, name);
    public static void Swap(ref int left, ref int right) => (left, right) = (right, left);

    public static bool TryHalve(int value, out int half)
    {
        half = value / 2;
        return value % 2 == 0;
    }

    /// <summary>C has no type for this, so it is left out.</summary>
    public static decimal Price(decimal value) => value;
    public static DateTime Opened(DateTime value) => value;
}
