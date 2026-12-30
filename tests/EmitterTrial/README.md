# LineIndex emitter trial

The generator keeps a typed description alongside each export it understands. It checks the C prototype against the existing writer before accepting it. The normal build still uses the original header and C# writers. An unrecognised argument excludes a call from this trial.

The test executable compiles the generator sources with a partial method that sees the final set of exports. It asks Roslyn to compile the real LineIndex sources and writes Python declarations for two calls. The test supplies the library path, buffer layout, opening and cleanup helpers. Those helpers are specific to this example. The generator supplies the signed 32-bit values, pointer depths, opaque handles, UTF-8 result and release names.

Run these commands at the trial checkout root on Linux x64 with .NET 11. Supply a clean checkout of the audit revision as the first argument. The second argument must name a new folder.

```sh
tests/EmitterTrial/compare.sh ../working_directory /tmp/line-comparison
dotnet build tests/EmitterTrial -c Release
dotnet artifacts/bin/EmitterTrial/release/EmitterTrial.dll lines_abi_version lines_file_get_line > /tmp/line-comparison/calls.py
dotnet publish examples/LineIndex/LineIndex.csproj -c Release -f net11.0 -r linux-x64 -o /tmp/line-comparison/published
python3 tests/EmitterTrial/check.py /tmp/line-comparison/published/liblines.so /tmp/line-comparison/calls.py 0.1.0
dotnet publish examples/LineIndex/LineIndex.csproj -c Release -f net11.0 -r linux-x64 -p:NativeABIMode=Frozen -p:NativeABIContractPath=/tmp/line-comparison/selected.lock -o /tmp/line-comparison/frozen
python3 tests/EmitterTrial/check.py /tmp/line-comparison/frozen/liblines.so /tmp/line-comparison/calls.py 0.2.0
```

The comparison checks the four generated C# files, header and report for each mode. The generated text contains the lock and manifest. The JSON report includes both hashes. The Python check reads a line containing a zero byte and non-ASCII text, requests a missing line, reads the error and checks that all handles were released.

This covers a small part of the ABI. For wider use, the description still needs compound input groups, nullability, callbacks, layouts, custom close rules and paired operations. The Python test uses cdecl and represents opaque handles as raw pointers. It cannot infer how long a borrowed object stays valid.
