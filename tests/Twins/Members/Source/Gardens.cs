using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Parks.Members;

public enum Soil { Clay = 1, Sand = 2 }

/// <summary>Values that a C program needs when it is compiled.</summary>
public static class Limits
{
    /// <summary>How many beds a garden can have.</summary>
    public const int MostBeds = 12;
    public const long Deepest = long.MinValue;
    public const ulong Widest = ulong.MaxValue;
    public const byte Paths = 200;
    public const sbyte Coldest = -128;
    public const bool Fenced = true;
    public const char Marker = 'é';
    public const double Slope = 1;
    public const double Tiny = 5e-324;
    public const float Shade = 0.1f;
    public const string Motto = "Dig \"deep\"\\ ??/ £5";
    public const string Nothing = "";
    public const Soil Usual = Soil.Sand;
}

/// <summary>Has every kind of member that is not simply a method or a property.</summary>
public sealed class Garden : IDisposable, IEquatable<Garden>
{
    private readonly Dictionary<string, int> _plants = new(StringComparer.Ordinal);
    private readonly int[] _rows = new int[Limits.MostBeds];

    public static int Visitors { get; set; }
    public static string Town = "Kew";
    /// <summary>The year it opened.</summary>
    public readonly int Opened;
    public int Benches;
    public string? Sign;
    public Soil Ground = Soil.Clay;
    public Garden? Next;
    public Guid Id;

    public Garden(int opened) => Opened = opened;
    public Garden(Garden other) : this(other.Opened) => Benches = other.Benches;

    public int this[int row] { get => _rows[row]; set => _rows[row] = value; }
    public int this[string plant] { get => _plants.TryGetValue(plant, out int count) ? count : 0; set => _plants[plant] = value; }

    public override string ToString() => $"Garden of {Opened} with {Benches} benches";
    public string ToString(string format) => Opened.ToString(format, CultureInfo.InvariantCulture);
    public bool Equals(Garden? other) => other is not null && other.Opened == Opened && other.Benches == Benches;
    public override bool Equals(object? obj) => Equals(obj as Garden);
    public override int GetHashCode() => Opened;
    public void Deconstruct(out int opened, out int benches) => (opened, benches) = (Opened, Benches);
    public void Dispose() { }

    public static Garden operator +(Garden garden, int benches) => new(garden.Opened) { Benches = garden.Benches + benches };
    public static int operator -(Garden left, Garden right) => left.Opened - right.Opened;
    public static int operator -(Garden garden) => -garden.Opened;
    public static int operator ~(Garden garden) => ~garden.Opened;
    public static bool operator <(Garden left, Garden right) => left.Opened < right.Opened;
    public static bool operator >(Garden left, Garden right) => left.Opened > right.Opened;
    public static bool operator ==(Garden? left, Garden? right) => Equals(left, right);
    public static bool operator !=(Garden? left, Garden? right) => !Equals(left, right);
    public static explicit operator int(Garden garden) => garden.Opened;
    public static explicit operator Garden(int opened) => new(opened);

    public static int CountWords(ReadOnlySpan<char> text)
    {
        int count = 0;
        foreach (var _ in text.Split(' ')) count++;
        return count;
    }

    /// <summary>Finds what a plant is called on its label.</summary>
    public bool TryLabel(string plant, [MaybeNullWhen(false)] out string label, out int? count)
    {
        bool known = _plants.TryGetValue(plant, out int number);
        label = known ? plant.ToUpperInvariant() : null;
        count = known ? number : null;
        return known;
    }

    public bool TryNext(out Garden? garden) => (garden = Next) is not null;
    public void Plan(out Guid id, out TimeSpan open) => (id, open) = (Id, TimeSpan.FromHours(8));
    public int Replant(out Garden garden) => throw new InvalidOperationException("The ground is frozen.") { Data = { ["garden"] = garden = this } };

    public static TimeSpan? Double(TimeSpan? time) => time * 2;
    public static Guid? Same(Guid? id) => id;
}

/// <summary>The compiler writes most of a record, and only what a person wrote is worth a function.</summary>
public record Plant(string Name)
{
    public virtual int Height => 1;
    public override string ToString() => "Plant " + Name;
}

public sealed record Tree(string Name) : Plant(Name)
{
    public override int Height => 30;
    public override string ToString() => "Tree " + Name;
}

/// <summary>Work that needs no adapter.</summary>
public sealed class Pump
{
    private int _litres;

    public async Task<int> FillAsync(int litres, CancellationToken cancel = default)
    {
        await Task.Delay(1, cancel);
        return Interlocked.Add(ref _litres, litres);
    }

    public ValueTask<string> NameAsync() => new("Pump");
    public async ValueTask Drain() { await Task.Yield(); Interlocked.Exchange(ref _litres, 0); }
    public static Task Rest() => Task.CompletedTask;
    public int Litres => Volatile.Read(ref _litres);
}
