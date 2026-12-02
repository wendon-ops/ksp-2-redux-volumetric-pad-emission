using System;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>
    /// The pad steam cloud as a pile of big, dense, ground-hugging puffs that the mod simulates itself.
    ///
    /// The puff model is a C# port of PadPuffs.cs from "Volumetric Ground FX" (VGFX) for KSP1 by Warnix, used under the
    /// MIT licence (see LICENSE-VolumetricGroundFX.txt). What is carried over from VGFX: every puff leaves its outlet at the
    /// jet's speed, is braked by the air so it travels about half the jet length, swells quickly and then slowly spreads,
    /// stays sitting on the ground (its lowest point is pushed into the terrain a little) while it thickens upwards, fades
    /// out when the jet stops feeding the cloud, and when the cloud is full the old puff that is hidden most by a neighbour
    /// is the one that goes. VGFX draws the union of these spheres with a ray-marched shader; here every puff is drawn as a
    /// small cluster of lit, cauliflower-edged billboard lobes, shaded dark at the base and bright on top, because a mod
    /// cannot ship its own shader without an Editor build.
    ///
    /// Coordinates are metres in the cloud's own frame: x/z horizontal, y up (the planet's up at the pad). The frame is
    /// stored in the pad object's local space and re-derived every frame, so the floating origin cannot move the cloud.
    /// </summary>
    internal sealed class PadCloud
    {
        public const int Lobes = 5;

        /// <summary>The ground a puff can sit on, in metres relative to the cloud origin (the pad ground): from the trench floor (about -18) up to a bit above the deck. Nothing else is ever "ground".</summary>
        public const float GroundMin = -26f, GroundMax = 8f;

        struct Puff
        {
            public bool Alive;
            public float X, Y, Z, Vx, Vz;
            public float Radius, R0, RMax, Density, Fade, Age, Life, Drag;
            public float Ground;      // terrain height under the puff, in the frame
            public float GroundAge;
            public float Seed;
        }

        public readonly int Capacity;
        readonly Puff[] _p;
        readonly float[] _trans;  // per puff: how much sunlight reaches its middle through the other puffs (1 = all)
        readonly float[] _lobe;   // per puff: Lobes * (offset x, y, z, size, rotation) in units of the puff radius

        readonly Transform _anchor;
        readonly Vector3 _oLoc, _eLoc, _uLoc, _nLoc;
        Vector3 _o, _e, _u, _n;
        bool _lastFed;
        float _timeSinceCut;

        readonly ParticleSystem _ps;
        readonly GameObject _go;
        readonly ParticleSystem.Particle[] _buf;
        int _frame;

        /// <summary>Raycast down for the terrain: arguments are the world point to start from and the range, result is the world hit point or false.</summary>
        public Func<Vector3, float, Vector3?> GroundProbe;
        public PadVolume Volume;     // ray-marched drawing when the shader bundle is loaded; null = billboard puffs
        public SteamSettings Settings;

        public int StepStamp;
        public bool Retired;
        public Vector3 Flame;
        public float FlameI;
        public int Alive { get; private set; }
        public bool Dead { get { return _anchor == null; } }
        public float TimeSinceCut { get { return _timeSinceCut; } }

        public PadCloud(Transform anchor, Vector3 worldOrigin, Vector3 worldUp, Vector3 axisHint, Material mat, int capacity)
        {
            Capacity = Mathf.Clamp(capacity, 40, 600);
            _p = new Puff[Capacity];
            _lobe = new float[Capacity * Lobes * 5];
            _trans = new float[Capacity];
            _buf = new ParticleSystem.Particle[Capacity * Lobes];
            _anchor = anchor;
            Vector3 u = worldUp.normalized;
            Vector3 e = Vector3.ProjectOnPlane(axisHint, u);
            if (e.sqrMagnitude < 0.01f) e = Vector3.ProjectOnPlane(Vector3.right, u);
            if (e.sqrMagnitude < 0.01f) e = Vector3.ProjectOnPlane(Vector3.forward, u);
            e.Normalize();
            Vector3 n = Vector3.Cross(u, e).normalized;
            _oLoc = anchor.InverseTransformPoint(worldOrigin);
            _eLoc = anchor.InverseTransformDirection(e);
            _uLoc = anchor.InverseTransformDirection(u);
            _nLoc = anchor.InverseTransformDirection(n);
            UpdateFrame();

            _go = new GameObject("VolumetricPadSteam_Cloud");
            _ps = _go.AddComponent<ParticleSystem>();
            _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            Setup(_ps, mat, _buf.Length);
            _ps.Play();
        }

        static void Setup(ParticleSystem ps, Material mat, int max)
        {
            Safe("main", () => ConfigMain(ps, max));
            Safe("emission", () => ConfigOff(ps));
            Safe("texture sheet", () => ConfigSheet(ps));
            Safe("renderer", () => ConfigRenderer(ps, mat));
        }

        static void Safe(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { SteamLog.Info("cloud setup skipped '" + what + "': " + e.Message); }
        }

        static void ConfigMain(ParticleSystem ps, int max)
        {
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.duration = 5f;
            main.maxParticles = max + 16;
            main.simulationSpace = ParticleSystemSimulationSpace.World;   // positions are written every frame in world space
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.startSpeed = 0f;
        }

        static void ConfigOff(ParticleSystem ps)
        {
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
        }

        static void ConfigSheet(ParticleSystem ps)
        {
            var tsa = ps.textureSheetAnimation; tsa.enabled = true;
            tsa.mode = ParticleSystemAnimationMode.Grid;
            tsa.numTilesX = 2; tsa.numTilesY = 2;
            tsa.animation = ParticleSystemAnimationType.WholeSheet;
            tsa.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            tsa.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);
            tsa.cycleCount = 1;
        }

        static void ConfigRenderer(ParticleSystem ps, Material mat)
        {
            var r = ps.gameObject.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sortMode = ParticleSystemSortMode.Distance;
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        public void Destroy()
        {
            if (_go != null) UnityEngine.Object.Destroy(_go);
            if (Volume != null) { Volume.Destroy(); Volume = null; }
        }

        void UpdateFrame()
        {
            _o = _anchor.TransformPoint(_oLoc);
            _e = _anchor.TransformDirection(_eLoc).normalized;
            _u = _anchor.TransformDirection(_uLoc).normalized;
            _n = _anchor.TransformDirection(_nLoc).normalized;
        }

        public Vector3 Up { get { return _u; } }
        /// <summary>World position of the cloud origin: fixed in the pad's own frame when the cloud started, so it never follows the rocket.</summary>
        public Vector3 Origin { get { return _o; } }
        public Vector3 ToWorld(float x, float y, float z) { return _o + _e * x + _u * y + _n * z; }
        public Vector3 ToFrame(Vector3 w) { Vector3 d = w - _o; return new Vector3(Vector3.Dot(d, _e), Vector3.Dot(d, _u), Vector3.Dot(d, _n)); }

        // ------------------------------------------------------------------------------------------------ simulation

        /// <summary>How opaque a puff is: full, then thinning over the last part of its life, and with the whole cloud once the jet stops (VGFX Opacity).</summary>
        static float Opacity(ref Puff q)
        {
            if (!q.Alive || q.Life <= 0f) return 0f;
            float t = q.Age / q.Life;
            return q.Density * q.Fade * (1f - Smooth(0.55f, 1f, t));
        }

        /// <summary>
        /// Advances every puff. <paramref name="fed"/> is true while the jet is still feeding the cloud; once it stops, the whole
        /// cloud thins out with time constant <paramref name="fadeTau"/> seconds (VGFX FadeTau) but keeps rolling and settling.
        /// </summary>
        public void Step(float dt, bool fed, float fadeTau, float wx, float wz, float steam)
        {
            if (dt <= 0f || _anchor == null) return;
            UpdateFrame();
            _frame++;
            if (fed) _timeSinceCut = 0f; else _timeSinceCut += dt;
            _lastFed = fed;
            float fade = !fed && fadeTau > 0f ? Mathf.Exp(-dt / fadeTau) : 1f;
            int alive = 0;
            for (int i = 0; i < _p.Length; i++)
            {
                if (!_p[i].Alive) continue;
                Puff q = _p[i];
                q.Age += dt;
                q.Fade *= fade;
                if (q.Age >= q.Life || q.Fade < 0.02f) { q.Alive = false; _p[i] = q; continue; }
                // the air brakes the puff towards the wind: it travels about speed / drag
                float keep = Mathf.Exp(-q.Drag * dt);
                q.Vx = wx + (q.Vx - wx) * keep;
                q.Vz = wz + (q.Vz - wz) * keep;
                q.X += q.Vx * dt; q.Z += q.Vz * dt;
                // fast growth just after the outlet (puffs run together), then a slow spread
                float tg = Mathf.Min(q.Age / 5f, 1f);
                float grow = 1f - (1f - tg) * (1f - tg);
                float r = q.R0 + (q.RMax - q.R0) * grow + 0.2f * Mathf.Max(q.Age - 5f, 0f);
                q.Radius = Mathf.Max(q.Radius, Mathf.Min(r, 1.3f * q.RMax));
                // the terrain under it, looked up a few times a second and staggered between puffs
                if (GroundProbe != null && ((_frame + i) % 9 == 0))
                {
                    Vector3? hit = GroundProbe(ToWorld(q.X, q.Y + 6f, q.Z), 40f);
                    if (hit.HasValue)
                    {
                        float gy = Vector3.Dot(hit.Value - _o, _u);
                        // only believe a floor that is somewhere a floor can be; anything else keeps the last good one
                        if (gy >= GroundMin && gy <= GroundMax)
                        {
                            q.Ground = q.GroundAge <= 0f ? gy : Mathf.Lerp(q.Ground, gy, 0.5f);
                            q.GroundAge = 1f;
                        }
                    }
                }
                // always sitting on the ground, thickening upwards with age: no ball ever floats off
                float lift = Mathf.Clamp01(q.Age / 25f) * (0.6f + 0.4f * Mathf.Clamp01(steam));
                float target = q.Ground + q.Radius * (0.25f + 0.2f * lift);
                q.Y += (target - q.Y) / 2f * dt;
                q.Y = Mathf.Clamp(q.Y, q.Ground + 0.2f * q.Radius, q.Ground + 0.5f * q.Radius);
                // hard stop: a puff that is not sitting near the pad's ground level is dropped, never drawn in the air
                if (q.Y > GroundMax + 0.5f * q.RMax * 1.3f + 1f) { q.Alive = false; _p[i] = q; continue; }
                _p[i] = q;
                alive++;
            }
            Alive = alive;
        }

        /// <summary>
        /// Starts a puff at a world position moving along a horizontal direction. Drag is chosen from the reach so the puff stops
        /// about <paramref name="reach"/> metres from the outlet.
        /// </summary>
        public void Spawn(Vector3 worldPos, Vector3 worldDir, float speed, float r0, float reach, float rmax, float density, float life, float groundY)
        {
            if (_anchor == null) return;
            Vector3 f = ToFrame(worldPos);
            Vector3 d = ToFrame(_o + worldDir) ;
            float dx = d.x, dz = d.z;
            float m = Mathf.Sqrt(dx * dx + dz * dz);
            if (m < 0.001f) { float a0 = UnityEngine.Random.value * 6.2831853f; dx = Mathf.Cos(a0); dz = Mathf.Sin(a0); m = 1f; }
            dx /= m; dz /= m;
            // a fan of about +-17 degrees, so puffs spread like the jet leaving the deflector rather than lying on one line
            float side = (UnityEngine.Random.value * 2f - 1f) * 0.3f;
            int slot = FreeSlot();
            Puff q = new Puff();
            q.Alive = true;
            q.X = f.x + dx * 0.5f * r0; q.Z = f.z + dz * 0.5f * r0;
            float s = speed * (0.85f + 0.3f * UnityEngine.Random.value);
            q.Vx = (dx - dz * side) * s; q.Vz = (dz + dx * side) * s;
            q.R0 = r0; q.Radius = r0;
            q.RMax = Mathf.Max(rmax, 1.6f * r0) * (0.75f + 0.5f * UnityEngine.Random.value);
            q.Density = Mathf.Clamp01(density) * (0.8f + 0.2f * UnityEngine.Random.value);
            q.Fade = 1f;
            q.Age = 0f;
            q.Life = Mathf.Max(life, 5f) * (0.85f + 0.3f * UnityEngine.Random.value);
            q.Drag = Mathf.Clamp(Mathf.Max(s, 5f) / Mathf.Max(reach * (0.32f + 0.68f * UnityEngine.Random.value), 15f), 0.04f, 6f);
            groundY = Mathf.Clamp(groundY, GroundMin, GroundMax);
            q.Ground = groundY;
            q.GroundAge = 0f;
            q.Y = groundY + 0.3f * r0;
            q.Seed = UnityEngine.Random.value * 100f;
            _p[slot] = q;
            _trans[slot] = 1f;
            MakeLobes(slot);
        }

        /// <summary>A free slot; when the cloud is full the old puff most hidden inside a bigger neighbour goes (that neighbour already covers the same steam).</summary>
        int FreeSlot()
        {
            for (int i = 0; i < _p.Length; i++) if (!_p[i].Alive) return i;
            int drop = -1; float best = float.MinValue;
            for (int i = 0; i < _p.Length; i++)
            {
                if (_p[i].Age < 2f) continue;
                for (int j = 0; j < _p.Length; j++)
                {
                    if (j == i || _p[j].Radius < _p[i].Radius) continue;
                    float dx = _p[i].X - _p[j].X, dy = _p[i].Y - _p[j].Y, dz = _p[i].Z - _p[j].Z;
                    float d = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                    float hidden = (_p[j].Radius - d) / Mathf.Max(_p[i].Radius, 0.1f);
                    if (hidden > best) { best = hidden; drop = i; }
                }
            }
            if (drop < 0)
            {
                drop = 0;
                for (int i = 1; i < _p.Length; i++) if (_p[i].Age > _p[drop].Age) drop = i;
            }
            _p[drop].Alive = false;
            return drop;
        }

        /// <summary>The cauliflower: one big lobe in the middle and a ring of smaller ones, fixed for the life of the puff.</summary>
        void MakeLobes(int slot)
        {
            int b = slot * Lobes * 5;
            // centre lobe
            _lobe[b + 0] = 0f; _lobe[b + 1] = 0.05f; _lobe[b + 2] = 0f; _lobe[b + 3] = 1.7f; _lobe[b + 4] = UnityEngine.Random.value * 360f;
            for (int k = 1; k < Lobes; k++)
            {
                float a = (k - 1) / (float)(Lobes - 1) * 6.2831853f + UnityEngine.Random.Range(-0.5f, 0.5f);
                float rr = UnityEngine.Random.Range(0.42f, 0.62f);
                int o = b + k * 5;
                _lobe[o + 0] = Mathf.Cos(a) * rr;
                _lobe[o + 1] = UnityEngine.Random.Range(0.02f, 0.38f);   // humps rise, the base stays flat
                _lobe[o + 2] = Mathf.Sin(a) * rr;
                _lobe[o + 3] = UnityEngine.Random.Range(0.95f, 1.3f);
                _lobe[o + 4] = UnityEngine.Random.value * 360f;
            }
        }

        // ------------------------------------------------------------------------------------------------ drawing

        public struct Look
        {
            public Color Day;            // sun/sky tone for the time of day (dark at night)
            public float Brightness;
            public float DayK;           // 0 night .. 1 day
            public Vector3 SunDir;       // world direction towards the sun
            public float SunElev;        // 1 = overhead
            public Vector3 FlameAt;      // world position of the flame, for the warm glow
            public float FlameI;         // 0..1 strength of the glow
            public float Size;           // overall size multiplier
        }

        // ------------------------------------------------------------------------------------------------ light through the cloud

        /// <summary>
        /// Volumetric self-shadowing: how much of the sun reaches the middle of puff i after crossing the other puffs. Each puff is a
        /// sphere of steam with extinction proportional to its opacity, so this is the optical depth along the ray to the sun
        /// (Beer-Lambert), the same light-marching step VGFX's shader does through its density volume. A quarter of the puffs are
        /// updated per frame.
        /// </summary>
        void UpdateLight(float sx, float sy, float sz)
        {
            for (int i = 0; i < _p.Length; i++)
            {
                if (!_p[i].Alive || ((i + _frame) & 3) != 0) continue;
                float cx = _p[i].X, cy = _p[i].Y, cz = _p[i].Z;
                float tau = 0f;
                for (int j = 0; j < _p.Length; j++)
                {
                    if (j == i || !_p[j].Alive) continue;
                    float rj = _p[j].Radius * 0.8f;
                    float ox = _p[j].X - cx, oy = _p[j].Y - cy, oz = _p[j].Z - cz;
                    float b = ox * sx + oy * sy + oz * sz;
                    if (b < -rj) continue;                              // behind, towards the ground side
                    float d2 = ox * ox + oy * oy + oz * oz - b * b;
                    float r2 = rj * rj;
                    if (d2 >= r2) continue;
                    float h = Mathf.Sqrt(r2 - d2);
                    float t1 = b - h, t2 = b + h;
                    float chord = t2 - (t1 > 0f ? t1 : 0f);
                    if (chord <= 0f) continue;
                    tau += chord * _p[j].Density * _p[j].Fade;
                }
                float t = Mathf.Exp(-tau * 0.012f);
                _trans[i] = Mathf.Lerp(_trans[i], t, 0.5f);
            }
        }

        /// <summary>Writes every lobe of every puff into the particle system for this frame.</summary>
        public void Draw(ref Look look)
        {
            if (_ps == null || _anchor == null) return;
            Vector3 sw = look.SunDir.sqrMagnitude > 0.01f ? look.SunDir.normalized : _u;
            float sx = Vector3.Dot(sw, _e), sy = Vector3.Dot(sw, _u), sz = Vector3.Dot(sw, _n);
            UpdateLight(sx, sy, sz);
            int n = 0;
            bool vol = Volume != null && PadVolume.Ready && Settings != null;
            if (vol) Volume.Begin();
            for (int i = 0; i < _p.Length; i++)
            {
                if (!_p[i].Alive) continue;
                Puff q = _p[i];
                float op = Opacity(ref q);
                if (op < 0.01f) continue;
                float rad = q.Radius * look.Size;
                if (vol)
                {
                    // one ray-marched sphere per puff, a little taller than wide, sitting on its ground
                    Vector3 wc = ToWorld(q.X, q.Y + 0.1f * rad, q.Z);
                    Look lk = look; lk.FlameI = 0f;                       // no warm flame tint inside the ray-marched steam
                    Color32 vc = Shade(wc, q.Y - q.Ground, rad, op, _trans[i], 0f, ref lk, q.Age);
                    if (Settings.volumeDebug == 1) vc = new Color32(0, 255, 60, vc.a);
                    Volume.Add(wc, rad * 1.05f * Settings.volumeRadius, q.Seed * 977f, vc);
                    continue;
                }
                int b = i * Lobes * 5;
                for (int k = 0; k < Lobes; k++)
                {
                    int o = b + k * 5;
                    float ox = _lobe[o] * rad, oy = _lobe[o + 1] * rad, oz = _lobe[o + 2] * rad;
                    Vector3 world = ToWorld(q.X + ox, q.Y + oy * 0.8f, q.Z + oz);
                    float height = (q.Y + oy * 0.8f - q.Ground);
                    float diam = _lobe[o + 3] * rad;
                    // lobes on the sun side of the puff are brighter than the ones facing away
                    float off = Mathf.Sqrt(ox * ox + oy * oy + oz * oz);
                    float own = off > 0.01f ? (ox * sx + oy * sy + oz * sz) / off : 0f;
                    var pt = new ParticleSystem.Particle();
                    pt.position = world;
                    pt.startSize = Mathf.Max(diam, 1f);
                    pt.rotation = _lobe[o + 4];
                    pt.randomSeed = (uint)(q.Seed * 977f) + (uint)(k * 7919);
                    pt.startLifetime = 1000f;
                    pt.remainingLifetime = 999f;
                    pt.startColor = Shade(world, height, rad, op, _trans[i], own, ref look, q.Age);
                    _buf[n++] = pt;
                    if (n >= _buf.Length) break;
                }
                if (n >= _buf.Length) break;
            }
            if (vol) { Volume.End(Settings, sw, look.DayK, 1f); n = 0; }
            _ps.SetParticles(_buf, n);
        }

        /// <summary>
        /// Lighting: sunlight that got through the cloud (<paramref name="trans"/>) plus sky light that is stronger higher up and
        /// weaker down in the trench, on a white-grey steam albedo; a faint warm tint only where young steam is next to the flame.
        /// </summary>
        Color32 Shade(Vector3 world, float height, float rad, float opacity, float trans, float own, ref Look look, float age)
        {
            float hf = Mathf.Clamp01(height / (1.5f * Mathf.Max(rad, 1f)));         // 0 at the ground, 1 at the crown
            // light grey in the shade of the bank, white on the sunlit crowns (the KSP1 steam is never dark): self-shadowing only takes
            // part of the sun away, and the sky light underneath is always strong
            float ambient = Mathf.Lerp(0.66f, 0.90f, Smooth(0f, 1f, hf));
            float elev = Mathf.Clamp(look.SunElev, 0.3f, 1f);
            float shadow = 0.40f + 0.60f * trans;
            float sun = 0.55f * shadow * look.DayK * (0.4f + 0.6f * elev) * Mathf.Lerp(0.85f, 1f, own * 0.5f + 0.5f);
            float avg = (look.Day.r + look.Day.g + look.Day.b) / 3f;
            Color tone = Color.Lerp(look.Day, new Color(avg, avg, avg, 1f), 0.6f);   // the time-of-day colour, mostly neutral
            Color amb = new Color(tone.r * 0.88f, tone.g * 0.96f, tone.b * 1.06f, 1f);
            float alb = 0.95f * look.Brightness;
            Color c = new Color((amb.r * ambient + look.Day.r * sun) * alb,
                                (amb.g * ambient + look.Day.g * sun * 0.98f) * alb,
                                (amb.b * ambient + look.Day.b * sun * 0.94f) * alb, 1f);
            float d = Vector3.Distance(world, look.FlameAt);
            float glow = look.FlameI * Mathf.Exp(-d / 30f) * Mathf.Clamp01(1.2f - age / 3.5f) * (1f - 0.5f * look.DayK);
            c = Color.Lerp(c, new Color(1f, 0.80f, 0.62f), Mathf.Clamp01(glow * 0.45f));
            float a = Mathf.Clamp01(opacity * 0.96f);
            return new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), ToByte(a));
        }

        static byte ToByte(float v) { return (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f); }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }
    }
}
