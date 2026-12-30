#!/usr/bin/env bash
# Run from the trial checkout. Supply the unmodified checkout and a new evidence folder.
set -euo pipefail
baseline=$(realpath "${1:?Pass the unmodified checkout}")
trial=$PWD
mkdir "${2:?Pass a new evidence directory}"
evidence=$(realpath "$2")
tool="$evidence/tool/bin/Rowles.NativeABI.Tool/release_net11.0/Rowles.NativeABI.Tool.dll"
build=(dotnet build -c Release -f net11.0 -m:1 -p:NuGetAudit=false)
"${build[@]}" "$baseline/src/Rowles.NativeABI.Tool" -p:ArtifactsPath="$evidence/tool"

capture() (
    cd "$1"
    for mode in discovery frozen; do
        out="$evidence/$2/$mode"
        args=()
        if [[ $mode == frozen ]]; then
            args=(-p:NativeABIMode=Frozen -p:NativeABIContractPath="$evidence/selected.lock")
        fi
        "${build[@]}" examples/LineIndex/LineIndex.csproj -p:EmitCompilerGeneratedFiles=true -p:ArtifactsPath="$out/build" "${args[@]}"
        dll="$out/build/bin/LineIndex/release_net11.0/lines.dll"
        cp "$out"/build/obj/LineIndex/release_net11.0/generated/*/*/Native*.g.cs "$out"
        dotnet "$tool" report "$dll" --json >"$out/report.json"
        dotnet "$tool" header "$dll" "$out/lines.h"
        if [[ $mode == discovery && $2 == before ]]; then
            dotnet "$tool" select "$dll" "$evidence/selected.lock" 0.2.0 lines_file_open lines_file_get_line
        fi
    done
)

capture "$baseline" before
capture "$trial" after
for mode in discovery frozen; do
    diff -rq --exclude=build "$evidence/before/$mode" "$evidence/after/$mode"
done
