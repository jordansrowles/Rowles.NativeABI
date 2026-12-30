# 2. Freeze the approved API before generating code

Accepted on 27 December 2026.

## Decision

By default the build finds what to export. In frozen mode, one manifest lists every function and the exact .NET method
behind it. The generator makes only those, and fails if any of them no longer matches.

## Why

- A large library can export thousands of functions. Nobody means to promise all of them to C programs.
- A function can keep its C name while the method behind it changes. The manifest shows that, and a header cannot.
- Selecting before generating means that the lookup of types, release functions and helpers is the same as in a normal
  build.

## What follows

- The manifest is a text file with tabs, so the generator and the tool can read it without another dependency. It
  starts with the same columns as a normal lock file.
- The version of the C API is separate from the version of the library.
- The native hash covers what C programs see. The binding hash also covers the .NET side, so it changes when an API
  moves from inside a library to a separate project.
- Neither can prove that units or ownership rules are right. Test those from C.
