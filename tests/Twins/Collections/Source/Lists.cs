namespace Parks.Collections;

public enum Season { Spring, Summer, Autumn, Winter }

/// <summary>A tree with a height in metres.</summary>
public sealed class Tree(string name, double height)
{
    public string Name => name;
    public double Height => height;
}

/// <summary>Takes and returns every kind of list that C can hold.</summary>
public sealed class Lists
{
    public int Sum(ReadOnlySpan<int> numbers)
    {
        int total = 0;
        foreach (int number in numbers) total = checked(total + number);
        return total;
    }

    public int[] Sorted(int[] numbers) => [.. numbers.Order()];
    public List<double> Halves(IReadOnlyList<int> numbers) => [.. numbers.Select(number => number / 2.0)];
    public IReadOnlyList<string> Upper(IEnumerable<string> names) => [.. names.Select(name => name.ToUpperInvariant())];
    public IReadOnlyCollection<string> Unique(HashSet<string> names) => [.. names.Order(StringComparer.Ordinal)];
    public int Remember(List<long> numbers) => numbers.Capacity >= numbers.Count ? numbers.Count : -1;
    public int[]? Maybe(int[]? numbers) => numbers;

    public bool TrySplit(string words, out string[] parts, out int[] lengths)
    {
        parts = words.Split(' ');
        lengths = [.. parts.Select(part => part.Length)];
        return parts.Length > 1;
    }

    /// <summary>Writes squares into the caller's memory.</summary>
    public void Fill(Span<int> destination)
    {
        for (int i = 0; i < destination.Length; i++) destination[i] = i * i;
    }

    public Season[] Next(Season[] seasons) => [.. seasons.Select(season => (Season)(((int)season + 1) % 4))];
    public bool[] Flags(int count) => [.. Enumerable.Range(0, count).Select(i => i % 2 == 0)];
    public char[] Letters(string text) => [.. text];
    public IEnumerable<Tree> Tallest(IEnumerable<Tree> trees, int count) => trees.OrderByDescending(tree => tree.Height).Take(count);

    public Dictionary<string, int> Unsupported() => [];
    public int[][] Nested() => [];
}
