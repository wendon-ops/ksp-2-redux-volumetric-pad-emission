Volumetric Pad Steam 0.7.1  -  for KSP2 Redux snapshot 26w44a (0.2.9.0.108007)

0.7.1: fixed steam appearing in the air after liftoff (the cloud now keeps to the pad's ground level and ignores the
  rocket, tower and clamp smoke) and the black colour (much lighter shading).

0.8.1: optional ray-marched drawing. Put padsteam.bundle (built in Unity, see UNITY-STEPS.txt) next to the DLL and each puff
  is drawn by a URP volume shader (3D noise billows, sun self-shadowing, clipped against the ground). Without the bundle the
  billboard puffs are used as before. Settings: volumetric, volumeSteps, volumeSunSteps, volumeErosion, volumeBillow,
  volumeExtinction, volumeSoftDepth.

WHAT IT DOES
  When you launch from a pad, two big, dense, billowing steam banks roll out of the flame trench, one each way,
  for as long as the engines burn on the pad, and linger afterwards as a low cloud that thins out over about a minute.
  The cloud model is ported from the KSP1 mod "Volumetric Ground FX" by Warnix (MIT licence; see CREDITS.txt and
  LICENSE-VolumetricGroundFX.txt): big puffs leave the trench outlets at jet speed, are braked by the air so they
  travel about 150 m, swell, stay sitting on the ground (the mod raycasts the terrain under each one), and thin out
  when the engines stop or the rocket climbs away. Each puff is drawn as a cluster of cauliflower-shaped
  billboards and lit by a light march on the CPU: the sunlight reaching each puff is attenuated by the other puffs between it
  and the sun (Beer-Lambert), so the bank has bright sunlit crowns and light-grey shaded hollows and underside;
  a faint warm tint only on young steam right next to the flame; tinted by time of day.
  The outlets are taken from the game's own launch steam (the mod watches where it appears, which is how the trench
  exits are found), and the game's own steam is hidden and replaced (set "replaceStock": false to bring it back).
  Not a ray-marched shader: that needs a Unity Editor build, which a drop-in mod cannot ship. Visual only.

INSTALL
  Copy this whole folder (VolumetricPadSteam) into the "mods" folder of your KSP2 Redux install, so you have
      <Redux install>\mods\VolumetricPadSteam\swinfo.json
      <Redux install>\mods\VolumetricPadSteam\VolumetricPadSteam.dll
  Start the game. If Redux asks which mod features to enable for your save, leave Volumetric Pad Steam on.
  To uninstall, delete the folder.

TUNING  (edit config.json; it reloads while the game runs, no restart needed)
  cloudModel       true = the puff cloud (default); false = the older particle emitter
  cloudReach       how far the banks roll out along the trench (m, default 150; the whole path out to this distance is filled)
  cloudRadius      puff size multiplier         cloudFadeSeconds  how fast the bank thins after the engines stop
  cloudCapacity    number of puffs (each drawn as 5 billboards); lower it if the frame rate drops
  density          amount of steam              size             puff size
  brightness       cloud brightness             lifetimeSeconds  how long clouds linger
  spreadSpeed      how fast clouds roll out     blastStrength    ignition burst, 0 = off
  trenchJets / groundCloud   turn the two big clouds / the bulge under the rocket off
  useAxis / autoAxis / trenchHeadingDeg / trenchTwoSided / debugAxis   see LINING IT UP above
  replaceStock     true = hide the game's own launch steam (the mod's cloud takes its place)
  scanExits        true = measure the ground to find the exit bowl     exitMinDepth   how far below the land (m) counts as the bowl
  usePortals       true = also come out of the trench light portal      followStock    true = add cloud where the game's own steam is
  dumpParticles    true = log the particle systems near the pad once per launch
  useFlows         true = follow Redux's traced trench paths (recommended)
  radialFallback   true = if no trench or path can be found, roll the cloud out in all directions;
                   false = no steam at all in that case
  shader           "auto", or an exact shader name. If the clouds look pink, black or invisible, try "Sprites/Default"
  referenceThrustKN   thrust that counts as "full" steam (lower = more steam from small rockets)
  maxHeight        nozzle height where steam stops      padRadius   how close to a pad object engines must be
  allowAnyGround   true = also make steam over plain terrain
  maxParticles     performance cap
  manualOutlets    place your own trench outlets, e.g.
      "manualOutlets": [ { "x": 0, "y": 0, "z": 40, "dirX": 0, "dirY": 0, "dirZ": 1 } ]
      (metres, in the local axes of the pad object nearest the engines; dir is the way the jet travels)
  debugLog         true = print what the mod sees every 2 s
  dumpPadObjects   true = log names/positions of pad objects once per launch (helps choose manualOutlets)

LINING IT UP WITH YOUR FLAME TRENCH
  Redux does not publish which way the trench runs, so the mod guesses (a line through the trench lights, else the
  pad's forward direction). If the clouds go the wrong way:
    1. In config.json set  "debugAxis": true  and launch. Red and blue marker puffs show the line the clouds follow.
    2. Set "trenchHeadingDeg" to turn that line (try 90) - the file reloads while the game runs.
    3. When the markers lie along your trench, set "debugAxis": false again.
  "trenchTwoSided": false sends clouds only the red way. A tall white column marks where clouds will come out;
  yellow columns mark exits read from Redux itself (those take priority over the guessed line).

IF THE STEAM IS IN THE WRONG PLACE
  Send Player.log and a screenshot. Search the log for "[VolumetricPadSteam]": the lines "exit scan", "trench exit",
  "trench portal", "stock steam system" and "particle system" say where the mod thinks the steam should come out.
  You can turn the sources off one at a time (scanExits, usePortals, followStock) to see which one is right.

IF YOU SEE NO STEAM
  1. Open  %USERPROFILE%\AppData\LocalLow\Intercept Games\Kerbal Space Program 2\Player.log
     and search for "[VolumetricPadSteam]". "started" means it loaded. "disabled: ..." says why not.
  2. Set "debugLog": true, launch a rocket, and look at the lines: sources= (engines found), padPoints= and
     trenchLights= (pad objects found), and state ... valid= (whether it decided you were at a pad).
  3. If the mod does not load at all, open swinfo.json and change "spec": "2.0" to "3.0" and try again.
  4. If padPoints is 0, set "allowAnyGround": true to confirm the effect works, then use manualOutlets.
  5. If it still fails, rebuild against your own game files with build.ps1 (source zip) - the included DLL was
     compiled against reference stubs written from Redux's published API docs.

NOTES
  Redux 26w42a+ already draws its own volumetric exhaust and a launch cloud; this mod adds to them.
  The steam is soft billboard particles, not a ray-marched volume.
  Licence: MIT.


CREDITS
  Cloud model ported from Volumetric Ground FX (KSP1) by Warnix, Copyright (c) 2026 Warnix, MIT licence.
  See CREDITS.txt and LICENSE-VolumetricGroundFX.txt.
