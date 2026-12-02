#!/usr/bin/env bash
# Offline build used in the sandbox (no NuGet): compiles with Roslyn directly.
#   tools/csc-build.sh stubs   -> rebuilds tools/stubs/out/*.dll from tools/stubs/*/*.cs
#   tools/csc-build.sh mod     -> builds build/VolumetricPadSteam.dll from src/*.cs against the stubs
set -euo pipefail
cd "$(dirname "$0")/.."
CSC="dotnet /usr/lib/dotnet/sdk/8.0.134/Roslyn/bincore/csc.dll"
NS=/usr/lib/dotnet/packs/NETStandard.Library.Ref/2.1.0/ref/netstandard2.1/netstandard.dll
OUT=tools/stubs/out
common="-noconfig -nostdlib+ -nologo -langversion:9 -target:library -optimize+ -nowarn:CS0626,CS0649,CS0169,CS0108,CS0114 -r:$NS"
case "${1:-mod}" in
  stubs)
    mkdir -p $OUT
    build_stub() { name=$1; dir=$2; shift 2; refs=""; for r in "$@"; do refs="$refs -r:$OUT/$r.dll"; done
      $CSC $common $refs -out:$OUT/$name.dll tools/stubs/$dir/*.cs; }
    build_stub UnityEngine.CoreModule Core
    build_stub UnityEngine.PhysicsModule Physics UnityEngine.CoreModule
    build_stub UnityEngine.ParticleSystemModule Particles UnityEngine.CoreModule
    build_stub UnityEngine.JSONSerializeModule Json UnityEngine.CoreModule
    build_stub UnityEngine.AssetBundleModule AssetBundle UnityEngine.CoreModule
    build_stub Ksp2Redux Redux UnityEngine.CoreModule
    ;;
  mod)
    mkdir -p build
    refs=""; for d in $OUT/*.dll; do refs="$refs -r:$d"; done
    $CSC $common -nullable- -debug- $refs -out:build/VolumetricPadSteam.dll src/*.cs
    ls -la build/VolumetricPadSteam.dll
    ;;
esac
