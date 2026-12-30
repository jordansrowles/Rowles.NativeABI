namespace Parks.Collections;

/// <summary>A list of each type of number, which counts up from one.</summary>
public static class Rows
{
    public static List<byte> Bytes(int count) => [.. Make(count, value => (byte)value)];
    public static sbyte[] SmallNumbers(int count) => Make(count, value => (sbyte)-value);
    public static short[] Shorts(int count) => Make(count, value => (short)-value);
    public static ushort[] UnsignedShorts(int count) => Make(count, value => (ushort)value);
    public static uint[] UnsignedNumbers(int count) => Make(count, value => (uint)value);
    public static long[] LargeNumbers(int count) => Make(count, value => -(long)value);
    public static ulong[] UnsignedLargeNumbers(int count) => Make(count, value => (ulong)value);
    public static float[] Shares(int count) => Make(count, value => value / 2f);
    public static nuint[] Sizes(int count) => Make(count, value => (nuint)value);

    private static T[] Make<T>(int count, Func<int, T> convert) => [.. Enumerable.Range(1, count).Select(convert)];
}
