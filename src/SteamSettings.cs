using System;
using System.IO;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>A hand-placed steam outlet, in metres, in the local axes of the pad object nearest the engines.</summary>
    [Serializable]
    public class ManualOutlet
    {
        public float x, y, z;          // position offset
        public float dirX, dirY = 0f, dirZ = 1f; // direction the jet travels (horizontal part is used)
    }

    /// <summary>Everything in config.json. Unknown or missing keys fall back to these defaults.</summary>
    [Serializable]
    public class SteamSettings
    {
        public bool enabled = true;
        public bool respectFeatureToggle = true;

        // Look
        public float density = 1f;          // amount of steam
        public float size = 1f;             // puff size multiplier
        public float brightness = 1f;       // cloud brightness
        public float lifetimeSeconds = 80f; // how long clouds linger
        public float spreadSpeed = 1f;      // how fast clouds roll outward
        public float blastStrength = 1f;    // ignition burst; 0 disables

        public string shader = "auto";      // "auto", or an exact shader name such as "Sprites/Default" if clouds look wrong

        // What emits
        public bool trenchJets = true;      // puffs thrown from the trench exits
        public bool groundCloud = false;     // billowing cloud rolling out from under the engines
        public bool useAxis = false;         // throw clouds along the flame-trench line (both ways) when no traced paths are found
        public bool autoAxis = true;        // try to work the trench line out from trench objects; false = start from the pad's forward axis
        public float trenchHeadingDeg = 0f; // turn the line by this many degrees (use with debugAxis to line it up with your trench)
        public bool trenchTwoSided = true;  // clouds go both ways along the line, like the KSP1 mod
        public bool debugAxis = false;      // draw red/blue marker puffs along the line while engines fire
        public bool useFlows = true;        // follow the exhaust paths Redux traces through the flame trench
        public bool radialFallback = true;  // if no trench or path is found, roll the cloud out in all directions instead

        // When it emits
        public float referenceThrustKN = 1200f; // thrust that counts as "full" steam
        public float maxHeight = 90f;           // nozzle height above the pad where steam stops
        public float padRadius = 160f;          // how close to a pad object the engines must be
        public float minPressureAtm = 0.1f;     // no steam in thin air
        public bool allowAnyGround = false;     // also make steam over terrain that is not a pad

        // Performance
        public int maxParticles = 26000;

        // Overrides
        public bool useTrenchLights = true;
        public ManualOutlet[] manualOutlets = new ManualOutlet[0];

        public bool debugLog = false;
        public bool scanExits = false;       // measure the ground around the pad to find where the flame trench opens out
        public float exitMinDepth = 5f;     // how far below the surrounding land (m) counts as the exit bowl
        public bool usePortals = false;      // steam exits at the trench lights (the lit opening of the trench)
        public bool replaceStock = true;    // hide the game's own launch steam (the mod's cloud takes its place)
        public bool cloudModel = true;      // simulate the steam as a pile of ground-hugging puffs (port of the KSP1 mod's model); false = old particle emitter
        public float cloudReach = 150f;     // how far the banks roll out along the trench (m)
        public float cloudRadius = 1f;      // puff radius multiplier
        public float cloudFadeSeconds = 14f; // after the engines stop the bank thins out with this time constant
        public int cloudCapacity = 340;     // number of puffs (each is drawn as 5 billboards)
        // Ray-marched look (needs padsteam.bundle next to the DLL; without it the billboard puffs are used)
        public bool volumetric = true;      // draw each puff with the ray-marched shader when the bundle is present
        public int volumeSteps = 16;        // ray steps through each puff (quality / speed)
        public int volumeSunSteps = 3;      // steps towards the sun for self-shadowing
        public float volumeErosion = 0.9f;  // 0 smooth blobs .. 1 very lumpy
        public float volumeBillow = 3.4f;   // billow size: higher = smaller billows
        public float volumeExtinction = 4.5f; // how opaque dense steam is
        public bool volumeSoftDepth = true;
        public float volumeRadius = 1.25f;    // size of the ray-marched spheres relative to the puffs
        public int volumeDebug = 0;         // 1 = paint the ray-marched puffs bright green so you can see which steam is the mod's // clip puffs against scene depth (ground, pad, rocket)
        public bool followStock = true;     // add cloud wherever the game's own pad steam particles are
        public bool dumpParticles = true;   // log the particle systems near the pad once per launch site
        public bool dumpPadObjects = true;      // log pad object names once per launch site (helps pick manualOutlets)

        public static SteamSettings Load(string path)
        {
            SteamSettings s = null;
            try
            {
                if (File.Exists(path))
                    s = JsonUtility.FromJson<SteamSettings>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                SteamLog.Info("config.json could not be read, using defaults: " + e.Message);
            }
            if (s == null)
            {
                s = new SteamSettings();
                try { File.WriteAllText(path, JsonUtility.ToJson(s, true)); } catch { /* read-only folder is fine */ }
            }
            s.Clamp();
            return s;
        }

        void Clamp()
        {
            density = Mathf.Clamp(density, 0f, 4f);
            size = Mathf.Clamp(size, 0.2f, 4f);
            brightness = Mathf.Clamp(brightness, 0.1f, 2f);
            lifetimeSeconds = Mathf.Clamp(lifetimeSeconds, 5f, 120f);
            spreadSpeed = Mathf.Clamp(spreadSpeed, 0.2f, 3f);
            blastStrength = Mathf.Clamp(blastStrength, 0f, 3f);
            referenceThrustKN = Mathf.Max(50f, referenceThrustKN);
            maxHeight = Mathf.Clamp(maxHeight, 10f, 400f);
            padRadius = Mathf.Clamp(padRadius, 20f, 600f);
            maxParticles = Mathf.Clamp(maxParticles, 200, 40000);
            cloudReach = Mathf.Clamp(cloudReach, 30f, 600f);
            cloudRadius = Mathf.Clamp(cloudRadius, 0.3f, 3f);
            cloudFadeSeconds = Mathf.Clamp(cloudFadeSeconds, 2f, 120f);
            cloudCapacity = Mathf.Clamp(cloudCapacity, 40, 600);
            volumeSteps = Mathf.Clamp(volumeSteps, 6, 32);
            volumeSunSteps = Mathf.Clamp(volumeSunSteps, 1, 6);
            volumeErosion = Mathf.Clamp(volumeErosion, 0f, 1f);
            volumeBillow = Mathf.Clamp(volumeBillow, 0.5f, 8f);
            volumeExtinction = Mathf.Clamp(volumeExtinction, 1f, 20f);
            volumeRadius = Mathf.Clamp(volumeRadius, 0.5f, 2.5f);
            volumeDebug = Mathf.Clamp(volumeDebug, 0, 1);
            if (string.IsNullOrEmpty(shader)) shader = "auto";
            trenchHeadingDeg = Mathf.Repeat(trenchHeadingDeg, 360f);
            if (manualOutlets == null) manualOutlets = new ManualOutlet[0];
        }
    }

    internal static class SteamLog
    {
        public static void Info(string msg)
        {
            Debug.Log("[VolumetricPadSteam] " + msg);
        }
    }
}
