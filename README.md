# Volumetric Pad Steam (KSP2 Redux)

Launch-pad steam for KSP2 Redux, in the spirit of the KSP1 mod Volumetric Ground FX. Targets Redux snapshot 26w44a. v0.2.0 follows the exhaust paths Redux traces through the flame trench (`VolumetricSmokeTrail.GroundFlows`).

- `dist/VolumetricPadSteam/` - drop this folder into `<Redux install>/mods/` (see its README.txt).
- `src/` - the plugin (C#, netstandard2.1). Game types are read by reflection; only `GeneralMod` is referenced at compile time.
- `tools/stubs/` - reference stubs the prebuilt DLL was compiled against (real Unity assembly names, signatures from memory).
- `build.ps1` / `build.sh` - rebuild against your own game files: `.\build.ps1 -GameDir "D:\Games\KSP2 Redux" -Install`
  (needs the .NET SDK 8+).

How it hooks in: every `Redux.VFX.Plume.Volumetric.VolumetricPlumeSource` supplies throttle, max thrust, nozzle
transforms, air pressure and local up; a ray below the nozzles finds the ground; if a `LaunchPadController` or
`FlameTrenchLight` is within `padRadius` it is a pad. Steam is a CPU particle system parented to the pad's root
object so the floating origin carries it.
