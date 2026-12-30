namespace Parks.Errors;

/// <summary>Something is wrong with the park.</summary>
public class ParkException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The park is shut.</summary>
public class ShutException(string message) : ParkException(message);

/// <summary>The park is shut for good. It has no status of its own.</summary>
public sealed class GoneException(string message) : ShutException(message);

public enum Failure
{
    Argument, Null, Range, Overflow, Format, Index, Missing, NoFolder, NoKey, Data, Io, Access,
    State, Closed, Unsupported, Timeout, Cancelled, Memory, Unknown, Park, Shut, Gone
}

public static class Failures
{
    /// <summary>Fails in the chosen way.</summary>
    public static void Fail(Failure failure, string message) => throw (failure switch
    {
        Failure.Argument => new ArgumentException(message),
        Failure.Null => new ArgumentNullException(null, message),
        Failure.Range => new ArgumentOutOfRangeException(null, message),
        Failure.Overflow => new OverflowException(message),
        Failure.Format => new FormatException(message),
        Failure.Index => new IndexOutOfRangeException(message),
        Failure.Missing => new FileNotFoundException(message),
        Failure.NoFolder => new DirectoryNotFoundException(message),
        Failure.NoKey => new KeyNotFoundException(message),
        Failure.Data => new InvalidDataException(message),
        Failure.Io => new IOException(message),
        Failure.Access => new UnauthorizedAccessException(message),
        Failure.State => new InvalidOperationException(message),
        Failure.Closed => new ObjectDisposedException(null, message),
        Failure.Unsupported => new NotSupportedException(message),
        Failure.Timeout => new TimeoutException(message),
        Failure.Cancelled => new OperationCanceledException(message),
        Failure.Memory => new OutOfMemoryException(message),
        Failure.Park => new ParkException(message, new InvalidOperationException("inner")),
        Failure.Shut => new ShutException(message),
        Failure.Gone => new GoneException(message),
        _ => new ApplicationException(message)
    });

    /// <summary>Is left out of the C API, because nobody could tell when it is done or that it failed.</summary>
    public static async void Scatter() => await Task.Yield();

    /// <summary>Works until it is asked for a negative number.</summary>
    public static int Root(int value) => value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (int)Math.Sqrt(value);
}
