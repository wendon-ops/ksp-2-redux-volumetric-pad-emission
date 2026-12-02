using System;
using System.Collections.Generic;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>
    /// Follows the game's own ground steam. The pad's stock smoke particle systems are already placed and aimed
    /// correctly by the game (that is how the KSP1 mod finds its outlets too), so wherever their particles are, our
    /// volumetric clouds belong. Read-only: nothing here changes the stock effects.
    /// </summary>
    internal sealed class StockSteam
    {
        public struct Sample
        {
            public Vector3 Pos, Vel;
            public float Age01, Size;
        }

        static readonly string[] Keys = { "smoke", "steam", "groundblast", "dust", "vent", "deluge" };
        static readonly string[] Skip = { "rcs", "thruster", "volumetricpadsteam", "contrail", "reentry", "parachute", "engine_plume", "ring", "explosion", "impact", "fire", "flame", "glow", "ice", "spark", "clamp" };

        readonly List<ParticleSystem> _systems = new List<ParticleSystem>();
        readonly ParticleSystem.Particle[] _buf = new ParticleSystem.Particle[1024];
        readonly HashSet<ParticleSystem> _logged = new HashSet<ParticleSystem>();
        public readonly List<Sample> Samples = new List<Sample>();

        // the stock launch steam we replace: hidden by switching its renderer off (it keeps simulating, so we can still read it)
        static readonly string[] HideKeys = { "launchsmoke", "launch_smoke", "groundblast" };
        readonly HashSet<ParticleSystem> _seen = new HashSet<ParticleSystem>();
        readonly List<ParticleSystemRenderer> _hidden = new List<ParticleSystemRenderer>();
        public int HiddenCount { get { return _hidden.Count; } }

        /// <summary>Hides the game's own launch steam systems near a known pad. Each system is looked at once.</summary>
        public void HideScan(List<Transform> pads, float radius)
        {
            if (pads.Count == 0) return;
            var all = UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None);
            float r2 = radius * radius;
            for (int i = 0; i < all.Length; i++)
            {
                var ps = all[i];
                if (ps == null || !_seen.Add(ps)) continue;
                string path = PathOf(ps.transform).ToLowerInvariant();
                if (!Has(path, HideKeys)) continue;
                bool near = false;
                for (int k = 0; k < pads.Count && !near; k++)
                    if (pads[k] != null && (pads[k].position - ps.transform.position).sqrMagnitude < r2) near = true;
                if (!near) continue;
                var r = ps.gameObject.GetComponent<ParticleSystemRenderer>();
                if (r == null) continue;
                r.enabled = false;
                _hidden.Add(r);
                SteamLog.Info("hid stock steam: '" + PathOf(ps.transform) + "'");
            }
            if (_seen.Count > 4000) _seen.Clear();
        }

        /// <summary>Puts the stock steam back.</summary>
        public void Restore()
        {
            for (int i = 0; i < _hidden.Count; i++) if (_hidden[i] != null) _hidden[i].enabled = true;
            _hidden.Clear();
            _seen.Clear();
        }

        public int SystemCount { get { return _systems.Count; } }

        static bool Has(string s, string[] keys)
        {
            for (int i = 0; i < keys.Length; i++) if (s.IndexOf(keys[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static string PathOf(Transform t)
        {
            string s = t.name;
            int guard = 0;
            for (Transform p = t.parent; p != null && guard < 6; p = p.parent, guard++) s = p.name + "/" + s;
            return s;
        }

        /// <summary>Re-finds the stock steam systems near a launch site. Cheap enough to run every couple of seconds.</summary>
        public void Refresh(Vector3 ground, Vector3 up, float radius)
        {
            _systems.Clear();
            var all = UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None);
            float r2 = radius * radius;
            for (int i = 0; i < all.Length; i++)
            {
                var ps = all[i];
                if (ps == null || !ps.gameObject.activeInHierarchy) continue;
                string path = PathOf(ps.transform).ToLowerInvariant();
                if (Has(path, Skip) || !Has(path, Keys)) continue;
                // world-space systems sit wherever; local ones sit at the site. Either way the transform is near the pad.
                if ((ps.transform.position - ground).sqrMagnitude > r2) continue;
                _systems.Add(ps);
                if (_logged.Add(ps))
                {
                    Vector3 d = ps.transform.position - ground;
                    float h = Vector3.Dot(d, up);
                    Vector3 hz = Vector3.ProjectOnPlane(d, up);
                    SteamLog.Info("stock steam system: '" + PathOf(ps.transform) + "' playing=" + ps.isPlaying + " particles=" + ps.particleCount +
                                  " space=" + ps.main.simulationSpace + " at " + h.ToString("F1") + " m up, " + hz.magnitude.ToString("F1") + " m away");
                }
            }
        }

        /// <summary>One-off log of every particle system near the pad, so a missed name can be added to the key list.</summary>
        public void Dump(Vector3 ground, Vector3 up, float radius)
        {
            var all = UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None);
            float r2 = radius * radius;
            int shown = 0, near = 0;
            for (int i = 0; i < all.Length; i++)
            {
                var ps = all[i];
                if (ps == null) continue;
                if ((ps.transform.position - ground).sqrMagnitude > r2) continue;
                near++;
                if (shown >= 40) continue;
                shown++;
                Vector3 d = ps.transform.position - ground;
                SteamLog.Info("  particle system '" + PathOf(ps.transform) + "' playing=" + ps.isPlaying + " particles=" + ps.particleCount +
                              " space=" + ps.main.simulationSpace + " up=" + Vector3.Dot(d, up).ToString("F1") +
                              " away=" + Vector3.ProjectOnPlane(d, up).magnitude.ToString("F1") +
                              " active=" + ps.gameObject.activeInHierarchy);
            }
            SteamLog.Info("particle systems within " + radius.ToString("F0") + " m of the pad: " + near + " of " + all.Length + " in the scene");
        }

        /// <summary>Reads live particles from the stock steam systems into Samples (world space).</summary>
        public void Collect(Vector3 ground, Vector3 up, float maxAway)
        {
            Samples.Clear();
            float away2 = maxAway * maxAway;
            for (int s = 0; s < _systems.Count; s++)
            {
                var ps = _systems[s];
                if (ps == null) continue;
                int n = 0;
                try { n = ps.GetParticles(_buf); } catch { continue; }
                if (n <= 0) continue;

                ParticleSystemSimulationSpace space = ps.main.simulationSpace;
                Transform custom = space == ParticleSystemSimulationSpace.Custom ? ps.main.customSimulationSpace : null;
                Transform tr = ps.transform;
                int stride = Mathf.Max(1, n / 40);
                for (int i = 0; i < n; i += stride)
                {
                    var p = _buf[i];
                    Vector3 pos = p.position, vel = p.velocity;
                    if (space == ParticleSystemSimulationSpace.Local) { pos = tr.TransformPoint(pos); vel = tr.TransformDirection(vel); }
                    else if (space == ParticleSystemSimulationSpace.Custom && custom != null) { pos = custom.TransformPoint(pos); vel = custom.TransformDirection(vel); }
                    Vector3 d = pos - ground;
                    if (Vector3.ProjectOnPlane(d, up).sqrMagnitude > away2) continue;
                    float h = Vector3.Dot(d, up);
                    if (h > 25f || h < -40f) continue;
                    float life = p.startLifetime;
                    Samples.Add(new Sample { Pos = pos, Vel = vel, Size = p.startSize, Age01 = life > 0.01f ? Mathf.Clamp01(1f - p.remainingLifetime / life) : 0.5f });
                }
            }
        }
    }
}
