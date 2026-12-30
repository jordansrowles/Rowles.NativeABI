namespace Parks.Inheritance
{
    /// <summary>Can be fed.</summary>
    public interface IFeeds
    {
        /// <summary>Gives it food and returns how much it has had.</summary>
        int Feed(int portions);
    }

    public abstract class Animal(string name) : IFeeds
    {
        private int _food;

        public string Name => name;
        public virtual int Legs => 4;
        public abstract string Sound(int times = 1);
        public int Feed(int portions) => _food += portions;
        public string Kind() => "animal";
    }

    /// <summary>A dog.</summary>
    public class Dog(string name) : Animal(name)
    {
        public override string Sound(int times = 1) => string.Join(' ', Enumerable.Repeat("woof", times));
        public new string Kind() => "dog";
    }

    public sealed class Puppy(string name) : Dog(name)
    {
        public override string Sound(int times = 1) => "yip";
        public override int Legs => 3;
    }

    /// <summary>Has functions that share a name.</summary>
    public sealed class Overloads
    {
        public Overloads() => Made = "nothing";
        public Overloads(int number) => Made = "number " + number;
        public Overloads(string text) => Made = "text " + text;

        public string Made { get; }
        public string Open(int number) => "int " + number;
        public string Open(string number) => "string " + number;
        public string Open(int number, bool fast) => $"int {number} {(fast ? "fast" : "slow")}";
        public string Open(long number, bool fast) => $"long {number} {(fast ? "fast" : "slow")}";
        public string Close() => "none";
        public string Close(string reason) => reason;
    }

    /// <summary>A record brings members of its own that C does not need.</summary>
    public record Ticket(string Holder, int Price)
    {
        public int Doubled => Price * 2;
    }

    public readonly record struct Spot(int X, int Y)
    {
        public int Distance => Math.Abs(X) + Math.Abs(Y);
    }

    public sealed class Bench
    {
        public sealed class Leg
        {
            public int Length { get; set; } = 40;
        }

        public Leg First { get; } = new();

        [Obsolete("Use First.")]
        public Leg Old => First;
    }

    public sealed class Box<T>(T value)
    {
        public T Value => value;
        public bool Same(T other) => Equals(value, other);
    }
}

namespace Parks.Inheritance.North
{
    public sealed class Map
    {
        public string Side => "north";
    }

    /// <summary>Has nothing for C, so it must not use up the name.</summary>
    public static class Path
    {
        internal static int Hidden() => 1;
    }
}

namespace Parks.Inheritance.South
{
    public sealed class Map
    {
        public string Side => "south";
    }

    public sealed class Path
    {
        public int Length => 12;
    }
}
