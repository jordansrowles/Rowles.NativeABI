# Testing

You need the .NET 11 SDK and the .NET 10 runtime. This takes a minute or two:

```sh
dotnet test -c Release
```

The native tests publish real libraries and call them from C, C++ and Python, which takes several minutes:

```sh
dotnet test -c Release --explicit only
```

They need what [Native AOT needs](https://learn.microsoft.com/dotnet/core/deploying/native-aot/), a C and a C++
compiler, Git and Python 3. On Windows, install Visual Studio with the C++ tools. The tests find it. The libraries and a
log of every command go in `artifacts/native`.

## Both styles

Attributes can go inside a library or in a separate project, and both must give the same C API. Each folder in
`tests/Twins` is one library with a project for each style. They share their source files and one lock file.

| Folder | What it covers |
| --- | --- |
| `Values` | Numbers, text, durations, nullable values, tuples, `ref` and `out` |
| `Handles` | Who owns and closes an object |
| `Collections` | Arrays, lists and lists of objects |
| `Shapes` | Structs and enums |
| `Errors` | Every kind of exception |
| `Callbacks` | Callbacks, progress and cancellation |
| `Operations` | Methods that return a `Task` |
| `Members` | Fields, constants, indexers, operators, records, and projected tasks |
| `Inheritance` | Base types, interfaces, overloads, records and generic types |

The quick tests compare the header, lock, contract hash and errors of both styles, for these libraries and for 200 that
are made up from a seed. The native tests then:

- build `client.c` with the inside library, and run the same program with the outside one, without a rebuild
- load both libraries in one process, call every function with good and bad values, and compare the answers
- make, share and free handles from many threads, and check that none are left

To add a function, put it in `Source`, export it in `Contract`, call it in `client.c`, and update the lock with the tool's
`accept`.

## Measure calls

Publish the line index example, then point `ABI_LINES_LIBRARY` at the library:

```sh
dotnet build tests/Rowles.NativeABI.Tests -c Release -p:NativeABIBenchmarks=true
dotnet artifacts/native/benchmarks/net10.0/Rowles.NativeABI.Tests.dll
```
