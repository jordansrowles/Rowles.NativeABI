# Rowles.NativeABI

Rowles.NativeABI grew out of [LeanCorpus](https://github.com/jordansrowles/LeanCorpus). It lets you call .NET code from C or C++ without writing a wrapper for every method.

You pick the types and methods you want to expose with C# attributes. A source generator writes the C entry points, and Native AOT builds the shared library with a matching header beside it. There's also a small command-line tool for checking changes and releases.

## In the library itself

Here's a cut-down version of the [line index example](https://github.com/jordansrowles/Rowles.NativeABI/blob/main/examples/LineIndex/README.md). If you're writing the library for C callers, you can put the attributes at the top of [LineFile.cs](https://github.com/jordansrowles/Rowles.NativeABI/blob/main/examples/LineIndex/LineFile.cs).

```csharp
using Rowles.NativeABI.Attributes;
using TextFiles;

[assembly: NativeLibrary("lines")]
[assembly: NativeProject(typeof(LineFile), "lines_file")]

namespace TextFiles;

public sealed class LineFile
{
    private readonly string[] lines;

    public LineFile(string path) => lines = System.IO.File.ReadAllLines(path);
    public string GetLine(int line) => lines[line - 1];
}
```

## In a separate project

If you already use `TextFiles` from .NET, leave the class as it is and keep the attributes in a small wrapper project that references `TextFiles`. This is the whole wrapper.

```csharp
using Rowles.NativeABI.Attributes;
using TextFiles;

[assembly: NativeLibrary("lines")]
[assembly: NativeProject(typeof(LineFile), "lines_file")]
```

In either case, publish the project that contains the attributes.

## Calling it from C

Once you have a file handle, `file.GetLine(42)` looks the same [in C](https://github.com/jordansrowles/Rowles.NativeABI/blob/main/examples/LineIndex/lines.c) either way.

```c
lines_buffer text;
if (lines_file_get_line(file, 42, &text, NULL) == 0) {
    fwrite(text.data, 1, text.len, stdout);
    lines_buffer_free(&text, NULL);
}
```

Once other people depend on that API, you can freeze it so new public methods stay out of the C API until you choose to export them.

The [guide](https://github.com/jordansrowles/Rowles.NativeABI/blob/main/docs/guide.md) walks through setup and publishing, then covers ownership, errors, callbacks, `Task` methods and checking for breaking changes. If you want to hack on it, start with [how the tests work](https://github.com/jordansrowles/Rowles.NativeABI/blob/main/docs/testing.md). Rowles.NativeABI is still at 0.x and targets .NET 10 and 11 on 64-bit platforms.

The licence is [Apache 2.0 with the LLVM exception](https://github.com/jordansrowles/Rowles.NativeABI/blob/main/LICENCE), so you can ship what you build with it under any licence you like.
