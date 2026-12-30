# Rowles.NativeABI 0.1.0

## Works with

- **.NET Support:** .NET 10 and .NET 11 on 64-bit targets

## Changed

- `buffer_free` takes a writable pointer and clears the struct. Update old headers and locks before using it.
- Custom close refuses a busy handle. Operations reject borrowed handles and check the actual object's release rule.
- Honour `Only` alongside assembly discovery. An existing lock will flag any functions this removes.
- Skip rectangular byte arrays with a diagnostic. Report copied inputs, suggest typed handles and explain runtime mismatches in the tool.

## Added

- Select framework members and individual overloads, project several assemblies and pass boolean and UTF-16 arrays.

- Generate a C header and Native AOT exports for selected .NET 10 and 11 APIs. The package includes handle and buffer support, ABI compatibility checks and a tool for reviewing behaviour changes. ([3313e4dab](https://github.com/jordansrowles/LeanCorpus/commit/3313e4dab))
- Use `select` to write a manifest of approved operations, supporting types and release functions. Set `NativeABIMode=Frozen` to exclude new managed members and fail the build if a selected binding or contract changes. Discovery remains the default.
- Choose the manifest with `NativeABIContractPath` or keep `native-abi.lock` in the project directory. Release builds can check the expected ABI version, native hash and wrapper version.
- Compare two manifests with `diff`. It reports changes to C declarations separately from changes to the managed targets. Use `--strict` to flag rebindings, new enum values and extensions to sized structs for review.
- Read the contract hash and wrapper version from a frozen library with `<prefix>_abi_contract_hash` and `<prefix>_library_version`. Free each UTF-8 buffer with `<prefix>_buffer_free`.
- Check committed ABI locks and published exports, inspect projection reports and review implementation or reachability changes in CI. ([4a52f16cd](https://github.com/jordansrowles/LeanCorpus/commit/4a52f16cd))
- Query the ABI version, copy typed lists in bulk and pass primitive callbacks, GUIDs, enum arrays and exact microsecond durations. ([1b32383e7](https://github.com/jordansrowles/LeanCorpus/commit/1b32383e7))
- The LineIndex example shows how to expose a .NET library to C, read UTF-8 text by line number and copy search results into a caller's buffer. ([cecec5fd4](https://github.com/jordansrowles/LeanCorpus/commit/cecec5fd4b272007c85956985878b427c49a62d1))
- Publishing writes the C header beside the library. Set `NativeABIHeaderPath` to put it somewhere else, or `NativeABIWriteHeader` to `false` to write it with the tool instead.
- Install the tool with `dotnet tool install --global Rowles.NativeABI.Tool` and run it as `nativeabi`. It writes the header, keeps the lock file and checks published libraries. Use the same version as the package.
- Put the attributes inside the library or in a separate project and get the same C API. The header now has the library's comments either way. Turn on `GenerateDocumentationFile` in the library to include them.
- On Windows, publishing places the import library beside the DLL for C and C++ clients. ([e9793bc07](https://github.com/jordansrowles/LeanCorpus/commit/e9793bc077f833210c524e43cfb877a765c72fec))
- The lock file and the header say what each buffer and list holds, such as text, bytes or `int32_t`, and whether it can be missing. Changing one of these fails the build.
- Lists with nullable items, such as `string?[]`, accept missing items.
- `verify` notices a library from another build, lists every problem at once, says what it checked, and gives the SHA-256 of each file with `--json`. With `--run` it loads the library and asks it what it is.
- The details of an error end with the C API and version of the library.
- `report --json` lists each function and each left-out member as a record.
- `review` says which libraries it did not compare.
- Export fields, indexers, operators, conversions, copy constructors, static setters, `Deconstruct`, and a library's own `ToString`, `Equals` and `GetHashCode`. They need no adapters any more.
- Constants become macros in the header, and their values are in the lock file.
- Set `Async = true` on `NativeProject` or `NativeProjectAssembly` to export every method that returns a `Task` or a `ValueTask`.
- An `out` parameter can be anything that a method can return, such as text, an object or a list. `bool TryGet(string key, out string value)` needs no adapter.
- Pass text to a `ReadOnlySpan<char>`, and take or return a `Guid`, a `TimeSpan` or a struct that can be missing.
- Set `Async = true` on a `NativeExport` that returns a `Task` or a `ValueTask`. C gets a function that starts it and one that takes the result, and can wait, cancel or walk away in between. Libraries without such a method do not change.

## Fixed

- Whole-assembly mode works with libraries that have extension blocks, an enum and a method that want the same C name, or a type that another library has too. Comments on the members of an extension block reach the header.
- `report` lists every public type and member that has no C function. Events, obsolete members, generic types and others were missing without a word. Naming one of them in `Only` now says what is wrong with it.
- Release async-only resources, roll back failed result conversions and reject incomplete struct fields and unsupported explicit selections. Init-only properties expose getters only. ([4e18bb619](https://github.com/jordansrowles/LeanCorpus/commit/4e18bb619))
- `verify` accepts the Brotli functions that .NET exports from Windows libraries that use compression.
- A result with a list of disposable items needs `Owns = false`, because the list never disposes them. Before, objects made for the list were never released. ([a641b7456](https://github.com/jordansrowles/LeanCorpus/commit/a641b74565df3b87ee981338608d373b2a75a7f8))
- A frozen contract that only selects a derived type keeps the `ClosedBy` function of its base type. Before, the ordinary free function skipped it. ([a641b7456](https://github.com/jordansrowles/LeanCorpus/commit/a641b74565df3b87ee981338608d373b2a75a7f8))
- Methods can have parameters called `self`, `mark` or `exception`. Before, the generated code did not compile.
- Libraries and namespaces with names that start with `System` or `Microsoft` are treated like any other. Before, ownership was not checked and members could go missing.
- A public class of `NativeExport` adapters is no longer exported a second time by `NativeProjectAssembly`, and neither are types that have `NativeHandle` or `NativeStruct`.
- A static class with nothing public no longer takes a C name from another type.
- Enums that share a name in different namespaces each get a C name of their own, and keep it once it is in the lock. Before, three of them could share one conversion, which refused valid values.
- `ClosedBy` can name a method of the type or an adapter that takes the object, and the handle is released after it succeeds. A function that cannot take the handle fails the build. Before, it was accepted and nothing could release the object.
- A method that is left out no longer adds the types of its parameters to the header. `report` lists every member that is left out, including name clashes.
- Parameters, results and fields can have any C# name. Names such as `sizeT` or `concept` no longer break the header in C or C++20, and a method whose parameters would share a C name is exported instead of left out.
- A mistake in `NativeStatusMap` is explained where it is, and no longer comes with errors about missing partial methods. Exceptions can share a status.
- A library with a public class called `Error`, `Buffer`, `List` or another name that every C API has can be exported with `NativeProjectAssembly`. The class gets a longer C name. Before, the build failed.
- A publish that is interrupted no longer leaves half a header, and on Windows it warns if it cannot find the import library.
- An `async void` method is left out. Before, C was told that it had succeeded while it still ran, and an exception in it ended the program.
