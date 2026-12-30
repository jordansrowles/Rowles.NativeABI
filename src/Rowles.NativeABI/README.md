# Rowles.NativeABI

Give a .NET library a C API. You choose the types with attributes, a source generator writes the C functions, and
Native AOT builds a shared library that C, C++, Python or anything else with a C interface can load. A tool in the
package writes the matching header and stops you breaking programs that already use it.

It needs .NET 10 or 11 and a 64-bit platform. The version is still 0.x, so expect changes.

## Try it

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

Build it, write the header, accept the API and publish. On Linux x64:

```sh
dotnet build -c Release
tool="$HOME/.nuget/packages/rowles.nativeabi/0.1.0/tools/net10.0/Rowles.NativeABI.Tool.dll"
dotnet "$tool" header bin/Release/net10.0/Park.dll park.h
dotnet "$tool" accept bin/Release/net10.0/Park.dll native-abi.lock
dotnet publish -c Release -r linux-x64 -o out
```

And call it from C:

```c
#include "park.h"
#include <stdio.h>

int main(void) {
    int32_t seconds;
    if (park_feed_duration(3, &seconds, NULL) != PARK_STATUS_OK) return 1;
    printf("%d seconds\n", seconds);
    return 0;
}
```

```sh
cc -I. main.c -Lout -l:Park.so '-Wl,-rpath,$ORIGIN/out' -o main && ./main
```

With .NET 11 the library is called `libPark.so`, so use `-lPark` instead of `-l:Park.so`.

Commit `native-abi.lock`. Later builds compare themselves with it and fail if a change would break a program that
uses the library.

## Read next

- [The guide](https://github.com/jordansrowles/Rowles.NativeABI/blob/main/docs/guide.md) covers ownership, errors,
  callbacks, structs, wrapping a library you cannot change, and freezing an API.
- [Line index](https://github.com/jordansrowles/Rowles.NativeABI/tree/main/examples/LineIndex) is a complete example
  with a C program.

## Licence

Apache 2.0 with the LLVM exception. Part of this package is compiled into your library. The exception means you can
ship that library under any licence, without including the notice for this one.
