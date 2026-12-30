# 1. Compile the support code into each library

Accepted on 25 December 2026.

## Decision

The package ships its attributes and runtime as C# source, with the generator as an analyser. They are compiled into
each library as internal types. There is no assembly to reference.

## Why

- Nothing becomes public only so that generated code can reach it.
- Native AOT sees direct calls. Nothing is scanned or registered at run time.
- Libraries from different authors can share a process and still upgrade on their own, because each has its own copy
  and its own handles.
- The attributes work inside a library or in a separate project, with the same generator and the same result.

## What follows

- Each library compiles unsafe code and pays for its own copy of the support.
- Handle numbers can be the same in two libraries. Callers must keep them apart.
- Native AOT only exports functions of the project that is published. A library that is only referenced needs a
  project of its own to publish.
- LeanCorpus, where this started, wraps its engine from outside. With about 2,640 exports the wrapper is 8.1 MB and the
  engine 3.4 MB, and .NET users would have downloaded both.
- Each export calls a separate method that is not inlined and keeps stack buffers out of the export itself. This avoids
  a crash on the first call ([dotnet/runtime#136201](https://github.com/dotnet/runtime/issues/136201)).
- Linux libraries are linked with `nodelete`, because unloading a running .NET runtime can end the process.
