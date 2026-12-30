# Line index

A small .NET library that finds any line of a large text file, and a C program that uses it. It shows how to
give a library of your own a C API with [Rowles.NativeABI](../../src/Rowles.NativeABI/README.md), with the
attributes in the library's own source files.

| File | What it shows |
| --- | --- |
| [LineFile.cs](LineFile.cs) | A class whose public members become C functions, who closes it, and a callback |
| [LineSummary.cs](LineSummary.cs) | A struct that can gain fields without breaking programs built earlier |
| [LineEnding.cs](LineEnding.cs) | An enum, which needs no attribute |
| [InvalidTextException.cs](InvalidTextException.cs) | An exception with a status code of its own |
| [lines.c](lines.c) | A C program that checks every status, prints errors and frees what it was given |
| [native-abi.lock](native-abi.lock) | The accepted C API. The build fails if a change would break it |

C# has no place on a class for the attributes that describe it to C, so they are assembly attributes at the top of
the file that declares it. A single function, struct or callback parameter has its attribute directly on it.

If you cannot or do not want to change a library, [put the attributes in a separate project](../../docs/guide.md#inside-or-outside-the-library).

## Run it

You need the .NET SDK, the Native AOT prerequisites and a C compiler. On Linux x64:

```sh
cd examples/LineIndex
bin=../../artifacts/bin
out=../../artifacts/lines
dotnet publish -c Release -f net10.0 -r linux-x64 -o $out
dotnet build ../../src/Rowles.NativeABI.Tool -c Release -f net10.0
dotnet $bin/Rowles.NativeABI.Tool/release_net10.0/Rowles.NativeABI.Tool.dll header \
  $bin/LineIndex/release_net10.0_linux-x64/lines.dll $out/lines.h
cc -std=c11 -I$out lines.c -L$out -l:lines.so '-Wl,-rpath,$ORIGIN' -o $out/lines
$out/lines README.md
$out/lines README.md find "Run it"
```

If you change `net10.0` to `net11.0`, the library is called `liblines.so`.

The [native tests](../../docs/testing.md) build and run the same program on Linux and Windows.
