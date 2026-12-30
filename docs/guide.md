# Guide

Start with a small library, then read the parts you need. The examples use the prefix `park`.

- [Start here](#start-here)
- [Choose what to export](#choose-what-to-export)
- [What each member becomes](#what-each-member-becomes)
- [Inside or outside the library](#inside-or-outside-the-library)
- [Get the header](#get-the-header)
- [Call it from C](#call-it-from-c)
- [Handles and ownership](#handles-and-ownership)
- [How values cross](#how-values-cross)
- [Errors](#errors)
- [Callbacks and cancellation](#callbacks-and-cancellation)
- [Asynchronous methods](#asynchronous-methods)
- [Change the API safely](#change-the-api-safely)
- [Freeze the API](#freeze-the-api)
- [Check a release](#check-a-release)
- [Limits](#limits)

## Start here

You need .NET 10 or 11 and a 64-bit platform.

Make a class library called `Park` with these settings:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <PublishAot>true</PublishAot>
    <NativeLib>Shared</NativeLib>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Rowles.NativeABI" Version="0.1.0" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

Then say what C programs may call:

```csharp
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("park")]
[assembly: NativeProject(typeof(Feeding), "park_feed")]

/// <summary>Feeding times.</summary>
public static class Feeding
{
    /// <summary>How long it takes to feed the ducks, in seconds.</summary>
    public static int Duration(int portions) => checked(portions * 60);
}
```

Build it, accept the API and publish. On Linux x64:

```sh
dotnet tool install --global Rowles.NativeABI.Tool
dotnet build -c Release
nativeabi accept bin/Release/net10.0/Park.dll native-abi.lock
dotnet publish -c Release -r linux-x64 -o out
```

And call it from C:

```c
#include "Park.h"
#include <stdio.h>

int main(void) {
    int32_t seconds;
    if (park_feed_duration(3, &seconds, NULL) != PARK_STATUS_OK) return 1;
    printf("%d seconds\n", seconds);
    return 0;
}
```

```sh
cc -Iout main.c -Lout -l:Park.so '-Wl,-rpath,$ORIGIN/out' -o main && ./main
```

With .NET 11 the library is called `libPark.so`, so use `-lPark` instead of `-l:Park.so`.

Commit `native-abi.lock`. Later builds compare themselves with it and fail if a change would break a program that
uses the library.

## Choose what to export

| Attribute | On | What it does |
| --- | --- | --- |
| `NativeLibrary("park")` | assembly | Sets the prefix of every C name. Required |
| `NativeProject(typeof(Gate), "park_gate")` | assembly | Exports the public members of one type. `Only` picks some of them, and `"new"` means constructors. `Async = true` adds methods that return a `Task` |
| `NativeProjectAssembly(typeof(Gate))` | assembly | Exports every public type of the library that has `Gate`. `Except` leaves out namespaces. `Async = true` works here too |
| `NativeExport("park_water")` | static method | Exports a method with exactly this name |
| `NativeHandle("park_can")` | class | Names a class that only exists for C |
| `NativeStruct("park_spot")` | struct | Passes a struct by its fields. See [structs](#structs) |
| `NativeContract("park_open")` | assembly | Says who owns a result with `Owns`, and notes units with `Meaning` |
| `NativeStatusMap(typeof(ParkException), 100, "park")` | assembly | Gives an exception a status of its own |
| `NativeSynchronous` | parameter | Allows a callback |
| `NativeProgress` | `out` parameter | Stores the value even if the call fails |

You can use `NativeProjectAssembly` once per assembly. Each has its own `Except`, `Async` and `SkipUndecided`
settings. A named projection takes precedence over namespace exclusions. Its `Only` filter still applies.
A name selects all overloads. To pick one, use its XML documentation ID, such as
`"M:System.Text.StringBuilder.Append(System.String)"`. A missing selection fails the build.
Frozen builds replay the manifest.

Use `Only = []` to pass an object between calls without exporting its members. Framework types also default to
this behaviour. Name individual framework members explicitly if C needs them. For example, these adapters let
C create a stream, write to it, take a snapshot and read from the current position.

```csharp
[assembly: NativeProject(typeof(Stream), "park_stream", Only = [])]
[assembly: NativeContract("park_stream_open", Owns = true)]

internal static class Streams
{
    [NativeExport("park_stream_open")]
    public static Stream Open(byte[] bytes)
    {
        var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        return stream;
    }

    [NativeExport("park_stream_read")]
    public static int Read(Stream stream, Span<byte> destination) => stream.Read(destination);

    [NativeExport("park_stream_write")]
    public static void Write(Stream stream, ReadOnlySpan<byte> bytes) => stream.Write(bytes);

    [NativeExport("park_stream_snapshot")]
    public static byte[] Snapshot(Stream stream) => stream is MemoryStream memory
        ? memory.ToArray() : throw new NotSupportedException("Expected a memory stream.");
}
```

Read and write advance the position and leave the stream open. Neither requires seeking. Read may fill only
part of the destination. With a non-empty destination, zero means end of stream. Snapshot copies the whole
memory stream without moving it. Free the snapshot with `park_buffer_free` and the stream with `park_free`.
The report groups missing handle types by their inputs and results. Check that C has a way to get the handle
and decide which results it owns before adding a suggested declaration.

Most members need no code from you. Use `NativeExport` to write a small adapter when a method does not fit C, or to choose
its exact name. For example, an adapter can turn a dictionary into a list, or close something with a timeout. Members
that cannot cross are left out, and the build fails if you named one. `report` lists every public type and member that
was left out, and why. [Limits](#limits) says what to do about each kind.

Your XML comments become comments in the header if `GenerateDocumentationFile` is on in the library's project.

If you build for more than one version of .NET, do not export one of .NET's own enums. A newer version can add a
value, and then one lock file cannot match both builds. Write an adapter with an enum of your own.

## What each member becomes

With `NativeProject(typeof(Garden), "park_garden")`:

| In C# | In C |
| --- | --- |
| `new Garden(1759)` | `park_garden_new` |
| `new Garden(otherGarden)` | `park_garden_new_copy` |
| `garden.Water(3)` | `park_garden_water` |
| `garden.Benches`, a property or a field | `park_garden_get_benches`, and `park_garden_set_benches` if it can change |
| `garden[3]` | `park_garden_get_item` and `park_garden_set_item` |
| `garden + 4` | `park_garden_op_addition`. Other operators have their .NET names too |
| `(int)garden`, `(Garden)1759` | `park_garden_to_int32`, `park_garden_from_int32` |
| `garden.ToString()`, `Equals` and `GetHashCode` | `park_garden_to_string` and so on, if the library has its own version |
| `const int MostBeds = 12` | `#define PARK_GARDEN_MOST_BEDS 12` |
| `garden.PlantAsync()`, with `Async = true` | `park_garden_plant_start` and `park_garden_plant_finish` |

Overloads get longer names, such as `park_garden_water_with_litres`. Once a name is in the lock file it stays the same.

C copies a constant into the program when it is compiled. A new value is therefore a change to the API, and the build
says so.

## Inside or outside the library

The attributes can go in either of two places:

- **Inside**: in the library itself, as in the [line index example](../examples/LineIndex). Choose this if the library
  exists to be called from C.
- **Outside**: in a separate project that references the library. Choose this if .NET programs use the library too, or
  if you cannot change it. .NET users then do not download exports that they cannot call.
  [LeanCorpus](https://github.com/jordansrowles/LeanCorpus/tree/vnext/src/native/Rowles.LeanCorpus.Native) does this for
  a whole search engine.

Both give the same header, the same lock file and the same behaviour. [The tests](testing.md) build several libraries
both ways and run one C program against each pair. Only a few things differ:

| | Inside | Outside |
| --- | --- | --- |
| Internal types and members | Can be exported | The compiler refuses them |
| Callbacks on the library's own methods | Mark the parameter with `NativeSynchronous` | Write an adapter |
| Your changes are checked against the lock | In every build of the library | When the separate project is built |

You can move from one to the other later. C programs keep working without a rebuild. A frozen manifest has to be
selected again, because the functions now live in another assembly.

Always publish the project that has the attributes. Native AOT does not export the functions of a project or package
that is only referenced.

## Get the header

Publishing writes the header beside the library, named after the assembly, such as `Park.h`. You can change that in the
project:

```xml
<NativeABIHeaderPath>include/park.h</NativeABIHeaderPath>   <!-- Somewhere else, from the project's folder -->
<NativeABIWriteHeader>false</NativeABIWriteHeader>          <!-- Or not at all -->
```

The tool writes the same header from any build, so you do not have to publish first:

```sh
nativeabi header bin/Release/net10.0/Park.dll park.h
```

| | Publishing | `nativeabi header` |
| --- | --- | --- |
| Needs the tool | No | Yes |
| When | Every publish | When you run it, after any build |
| Loads your library | No | Yes, to check that .NET lays out its structs as the header says |

`nativeabi verify` makes the same struct check, so [run it before a release](#check-a-release) if publishing writes your
header.

## Call it from C

Every function returns a status, and zero means success. Results go through pointers. The last parameter receives an
error, and may be `NULL`.

```c
park_gate *gate = NULL;
park_error *error = NULL;
if (park_gate_open("north", 5, &gate, &error) != PARK_STATUS_OK) {
    park_buffer text;
    if (park_error_message(error, &text, NULL) == PARK_STATUS_OK) {
        fprintf(stderr, "%.*s\n", (int)text.len, text.data);
        park_buffer_free(&text, NULL);
    }
    park_free(error, NULL);
}
```

Pointers and lengths must be valid. The library cannot check them, and a bad one can crash the program.

Keep the library loaded until the program ends. If the program forks, load the library in the child, or start a new
process. After a fork on Linux, a library that was already used returns `PARK_STATUS_FORKED`.

On Windows, publishing puts the import library (`Park.lib`) beside the DLL. On Linux, .NET 10 calls the library
`Park.so` and .NET 11 calls it `libPark.so`. Set `UseNativeLibPrefix` to `false` in the project to keep the old name.

## Handles and ownership

An object crosses as a handle. Free each one once with `park_free`. Freeing `NULL` does nothing. A handle that was
freed, or that has the wrong type, gives `PARK_STATUS_INVALID_HANDLE`.

If a result can be disposed, the build asks who owns it:

```csharp
[assembly: NativeContract("park_open_gate", Owns = true)]      // Freeing the handle disposes the gate.
[assembly: NativeContract("park_get_main_gate", Owns = false)] // The park keeps the gate.
```

- Free borrowed handles too. That only lets go of the handle. Do not use one after its owner has gone.
- Freeing a handle during a call on another thread closes it to new calls. The object is disposed when the last call
  ends, so a failure to dispose it then cannot be reported.
- `ClosedBy = "park_shed_close"` on `NativeProject` makes one function the only way to release a type. Use it when
  closing can fail or needs an argument. See [close functions](#close-functions).
- A list holds a copy of the items and never disposes them. A list of disposable items needs `Owns = false` and
  something else that owns them.
- A type that only has `DisposeAsync` is released by waiting for it.
- Each library has handles of its own. Two libraries can use the same numbers, so never pass a handle from one to the
  other.

`park_live_handles` counts what is still open, which is useful in tests.

### Close functions

`ClosedBy` can name a method of the type, or an adapter that takes the object first:

```csharp
[assembly: NativeProject(typeof(Shed), "park_shed", ClosedBy = "park_shed_close")]

public sealed class Shed : IDisposable
{
    public int Rakes { get; set; }
    public void Close() { if (Rakes > 0) throw new InvalidOperationException("Take the rakes out first."); }
    public void Dispose() { }
}
```

`park_free` refuses a shed that the caller owns, and names the function to use. `park_shed_close` runs the method and
then releases the handle. If the method throws, the handle stays open and the caller can try again. A borrowed shed is
the other way round: `park_free` lets go of it and `park_shed_close` refuses.

A close attempt during a call on the same handle returns `PARK_STATUS_INVALID_STATE`. Retry after the call ends.
Calls during close also fail, including calls from callbacks. Separate handles to one object cannot coordinate this.
An adapter taking an `nint` must arrange its own synchronisation and release the handle itself with
`NativeHandles.Release(handle, dispose: true)`.

## How values cross

| .NET | C |
| --- | --- |
| Numbers, `bool`, `char` | The type of the same size. `char` is `uint16_t`, `nuint` is `size_t` |
| `string`, and `ReadOnlySpan<char>` as input | UTF-8 and a length, or `PARK_NTS` for text that ends with a zero byte. Invalid UTF-8 is an error. A result is a buffer to free with `park_buffer_free` |
| `Guid` | 16 bytes in network order |
| `TimeSpan` | `int64_t` microseconds. Smaller parts are dropped, and too large a value is an error |
| Enum | Its integer type, with a constant for each value |
| Nullable number, enum, `Guid`, `TimeSpan` or struct | A pointer that may be `NULL`. A result has a `has_result` flag |
| Array or list as input | A pointer and a count of items |
| Array or list as a result | A list handle |
| `byte[]`, or a span or memory of numbers, as a result | A buffer in native byte order. Its length is in bytes |
| Tuple, or an `out` parameter | One result for each |
| Class or interface | A handle. A handle for a type also works where its base type or interface is expected |

Arrays, lists and `Memory<T>` inputs are copies. Changes to the copy stay in .NET, even when the call succeeds.
For a synchronous read into caller storage use a writable `Span<T>` or an adapter like `Read` above.
A `bool[]` takes C booleans and a `char[]` takes UTF-16 code units, counted individually. Use a vector for bytes.
Rectangular and jagged byte arrays need an adapter.

Pass the original writable buffer to `park_buffer_free`. It clears the pointer and length, so you can call it again
on that struct. Copies still contain the old pointer. Never free a copy or free the same allocation concurrently.

A comment above each function in the header says what the C types cannot, such as `result text`, `result list of int32_t`
or `name=optional`. The lock file records the same words, so turning text into bytes fails the build.

A missing value is not the same as an empty one. A result that is `null` in C# is a buffer with a `NULL` pointer or a
`NULL` handle. Empty text has a pointer and a length of zero. Items of a list can be missing if the C# type says so, as
in `string?[]`: pass a `NULL` pointer with a length of zero, or a `NULL` handle. Otherwise a missing item is an error.

Results are stored together, and only if the call succeeds. `NativeProgress` is the exception. So is a `Span<T>`
parameter: the method writes straight into the caller's memory, so it can change part of it and then fail.

To copy a list of numbers at once, call `park_list_count`, make room, then call the copy function for its type, such as
`park_list_copy_int`. If there is not enough room, it stores nothing.

### Structs

The layout of a struct is part of the API, so a published struct cannot change. If you may need more fields, set
`Sized = true` and start with `uint StructSize`. The caller sets it to `sizeof` the struct that it was built with, and
later versions can add fields at the end.

## Errors

| Status | Meaning |
| --- | --- |
| 0 | Success |
| 1 | An argument is invalid |
| 2 | The handle is not open or has the wrong type |
| 3 | Not found |
| 4 | Input or output failed |
| 5 | The data is corrupt |
| 8 | Cancelled |
| 9 | Already closed |
| 10 | Timed out |
| 11 | Not supported |
| 12 | Not possible in the current state |
| 13 | Out of memory |
| 14 | The process was forked after the library was used |
| 99 | Any other exception |
| 100 and up | Yours, with `NativeStatusMap` |

`NativeStatusMap(typeof(ParkException), 100, "park")` gives C programs `PARK_STATUS_PARK`. Several exceptions can share a
status if they use the same name. To use one of the general statuses, leave out the name:
`NativeStatusMap(typeof(GateStuckException), 12)`. Types that derive from the exception get the same status, unless they
have a rule of their own.

`park_error_message` gives the message and `park_error_detail` gives the full exception.

## Callbacks and cancellation

A callback is a function pointer with a context pointer. The library may only call it before the function returns, on
the same thread, and must not keep it. The callback must return normally: do not use `longjmp` or throw a C++
exception through it.

A method with a `CancellationToken` takes a `park_cancel`. Make one with `park_cancel_new`, and call
`park_cancel_trigger` from any thread. Pass `NULL` if you do not need it.

## Asynchronous methods

Methods that return a `Task` or a `ValueTask` are left out unless you ask for them. To get all of those that a type has:

```csharp
[assembly: NativeProject(typeof(Weather), "park_weather", Async = true)]
```

`NativeProjectAssembly` has the same setting. You can also write an adapter:

```csharp
[NativeExport("park_forecast", Async = true)]
internal static Task<string> Forecast(string place, CancellationToken cancel) => Weather.ForecastAsync(place, cancel);
```

C gets one function that starts the work and one that takes the result. In between, it can do something else:

```c
static int32_t forecast(void)
{
    park_operation *work = NULL;
    park_buffer text = {NULL, 0};
    bool ready = false;
    int32_t status = park_forecast_start("Kew", PARK_NTS, NULL, &work, NULL);
    if (status != PARK_STATUS_OK) return status;

    while (!ready && status == PARK_STATUS_OK)
        status = park_operation_wait(work, 100, &ready, NULL);
    if (ready) status = park_forecast_finish(work, &text, NULL);
    if (text.data) printf("%.*s\n", (int)text.len, (const char *)text.data);
    park_buffer_free(&text, NULL);
    park_free(work, NULL);
    return status;
}
```

`park_operation_wait` waits for a number of milliseconds, and zero only looks. It says whether the work is done, not how
it ended. Any thread can wait.

The finish function works once. Before the work is done it returns `PARK_STATUS_INVALID_STATE`, and you can try again.
This is also where you get the exception if the work failed. Cancelled work always has `PARK_STATUS_CANCELLED`.

The start function runs the method until its first `await` that has to wait, so a slow beginning keeps the caller waiting
too. If the method throws before it returns a task, the start function fails and there is no operation.

You can free what you passed as soon as the start function returns. Text is copied, and objects stay open until the work
is done. You can also free the operation early, which means that you do not want the result. The work goes on, so trigger
its `park_cancel` first if it should stop. Work that never ends keeps its objects for ever, so give it a time limit.

An operation takes values, text, handles and a `CancellationToken`, and results in a value, text or nothing. It refuses an
object held by a borrowed handle or with a `ClosedBy` rule, even through a base type, interface or `object`.
A frozen selection must retain the close rule if the selected handle can refer to that type.

## Change the API safely

`native-abi.lock` is the API you have published. Commit it. A build fails if a function would disappear, or change its
parameters, name or ownership. It warns about functions that are new. Rebuild and accept those:

```sh
nativeabi accept "$dll" native-abi.lock
```

`$dll` is the managed DLL from the build. The tool loads it, so only use the tool on libraries that you trust. Run
`nativeabi` on its own to see every command.

Use the same version of the tool and the package. To keep the version with your code, install the tool without
`--global`. That adds it to a manifest that you can commit, and the command is then `dotnet nativeabi`.

- A new overload does not change the names that are already in the lock.
- Enum constants keep their C values if you renumber them in C#.
- To replace a method with an adapter, give `NativeExport` the old C name and `Replaces = "Park.Feeding.Duration"`.
  Keep the parameters and ownership. An adapter for an instance method takes the object first, as `self`.

The lock cannot see a change of behaviour, such as seconds becoming milliseconds. `review` compares the code behind
each function with the last version you approved:

```sh
nativeabi review "$dll" candidate.tsv -             # the first time
nativeabi accept-review candidate.tsv reviewed.tsv
nativeabi review "$dll" candidate.tsv reviewed.tsv  # after a change
```

Add paths of other DLLs to include them. It compares compiled code, so keep the SDK and settings the same. It can miss
changes in data, virtual calls and native code. Test the behaviour from C too.

## Freeze the API

Normally, new public members join the C API. Once other people depend on it, you may prefer to choose each one. Select
what to publish:

```sh
nativeabi select "$dll" candidate.lock 1.0.0 park_feed_duration 'park_gate_*'
```

Name functions, use a prefix with `*`, or use `--all`. The functions and types that they need come with them. Check the
file, save it as `native-abi.lock`, and set this in the project:

```xml
<NativeABIMode>Frozen</NativeABIMode>
```

New members now stay out of the C API, and the build fails if anything in the file no longer matches. To change the
API, build with `-p:NativeABIMode=Discovery`, select everything again into a new file, and compare the two:

```sh
nativeabi diff native-abi.lock candidate.lock --strict
```

It fails if a program could break. With `--strict` it also fails for changes that need a look: another method behind
the same C function, new enum values, and structs with new fields.

A frozen library also has `park_abi_contract_hash` and `park_library_version`. The hash covers the C declarations, so it
stays the same if only the .NET side changes.

## Check a release

```sh
dotnet publish -c Release -r linux-x64 -p:NativeABIRequireLock=true
nativeabi verify "$dll" "$library" Park.h native-abi.lock
nativeabi review "$dll" candidate.tsv reviewed.tsv --strict
```

`NativeABIRequireLock` fails the build if the lock file is missing or has changes that are not committed.

`verify` checks that the four files belong together. The header and the lock file must be the ones from the managed DLL,
the structs must match the header, and the library must export exactly what the header says. It uses `nm`, or `dumpbin`
on Windows. Each library also contains a line such as `C API 3f9a…, library version 1.2.0`, so `verify` notices a
library from another build if its C API or version differs. It can do that without loading the library, so you can check
one for another system. The details of every error end with the same line, which helps with bug reports.

Add `--run` to load the library as well, in a process of its own, and ask it what it is. That needs the system that the
library is for.

`verify` cannot see that a method behaves differently if the C API and the version are the same. Give every release a
version of its own. The output of `--json` has the SHA-256 of each file, so you can keep it with the release and see
later whether a file has changed. `report`, `review` and `diff` can write `--json` too.

`review` compares the code behind each function. It reads your library and the DLLs that you add to the command, and
says which others it left out.

You can also pin a frozen release with `NativeABIExpectedVersion`, `NativeABIExpectedHash` and
`NativeABIExpectedLibraryVersion`. To keep the lock file somewhere else, set `NativeABIContractPath`.

## Limits

- 64-bit only. Linux x64, Linux ARM64 and Windows x64 are tested. macOS is not.
- .NET can change how the process handles signals when it loads.

These need a decision from you. An adapter is a static method with `NativeExport`:

| In C# | What to do |
| --- | --- |
| Generic types and methods | Export a closed type such as `Box<int>`, or write an adapter for the types you need |
| `decimal`, `DateTime`, `Uri`, `Stream` and other .NET types | Pass a number or text, or a class of your own that holds one |
| Dictionaries and other collections | Return an array or a list |
| Events, and callbacks that are kept | Write an adapter that C calls to ask for news. A callback only lasts as long as the call, and takes and returns numbers, `bool` and enums |
| `IAsyncEnumerable<T>` | Write an adapter that gets one item at a time |
| `async void` | Return a `Task` instead. Nobody can tell when `async void` is done, or whether it failed |
| Init-only setters, `required` members | Use a constructor or a factory. A constructor with `SetsRequiredMembers` is exported |
| Members inherited from .NET, such as `Exception.Message` or those of `List<T>` | Write an adapter for each one you need |
| Structs that can change, and setters of structs | Mark the struct with `NativeStruct`, or write an adapter |
| `++`, `--`, `true`, `false` and `checked` operators | Write an adapter, or export the method that does the same |
| Members marked `Obsolete` or `Experimental` | Write an adapter if C needs them |
