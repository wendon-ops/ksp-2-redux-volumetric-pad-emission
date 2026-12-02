using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>
    /// Watches every running engine, finds the ones firing close to a launch pad, and throws steam from the pad's
    /// flame-trench outlets plus a billowing cloud from under the engines.
    /// </summary>
    internal sealed class SteamDriver : MonoBehaviour
    {
        // ---- tuning that is not worth a config key ----
        const float SampleInterval = 0.05f;
        const float SourceRefresh = 1.0f;
        const float PadRefresh = 4.0f;
        const float ClusterRadius = 40f;
        const float StateMatchRadius = 60f;
        const float StateForgetSeconds = 3f;
        const float MinThrustKN = 5f;
        const float TrailRefresh = 2.0f;
        const float JetRefresh = 0.25f;
        const float FlowRadius = 120f;
        const float ProfileStep = 8f;
        const int ProfileCount = 36;

        sealed class Outlet
        {
            public Transform T;
            public float Drop;       // metres to drop a trench light to the ground
            public bool Manual;
            public bool IsLight;     // a FlameTrenchLight: sits in the trench portal
            public Vector3 LocalPos; // manual only
            public Vector3 LocalDir; // manual only
        }

        /// <summary>One place steam comes out: a trench exit, or an open stretch of ground path.</summary>
        sealed class Jet
        {
            public Vector3[] P;      // path points (world)
            public int N;
            public float Len, W;     // path length, share of the exhaust
            public bool Covered;     // true: leaves a covered trench at Exit
            public Vector3 Exit;     // where it comes out (covered only)
            public Vector3 Dir;      // horizontal direction of travel at the exit / along the path
        }

        /// <summary>A trench exit found from the ground shape, stored in the pad's own frame so a floating-origin shift cannot strand it.</summary>
        sealed class ExitInfo
        {
            public Vector3 LocalPos, LocalDir;
            public float Run, Dist;
        }

        /// <summary>A stock steam particle remembered in the pad's own frame, so the steam keeps coming out of the same places for the whole burn.</summary>
        struct MemEntry
        {
            public Vector3 LocalPos, LocalVel;
            public float Size, Age01;
        }

        sealed class State
        {
            public Transform Anchor;
            public readonly List<ExitInfo> Exits = new List<ExitInfo>();
            public int ScanTries;
            public float NextScan;
            public float AccumMist;
            public Vector3 Ground, Center, Up;
            public float Thrust, Height, Pressure; // sampled targets
            public float PrevThrust;
            public float Smoothed;
            public float LastSeen, LastBlast, NextCheck;
            public bool Valid, PendingBlast, Matched;
            public Transform Pad, Root, HitTransform;
            public readonly List<Outlet> Outlets = new List<Outlet>();
            public readonly List<Jet> Jets = new List<Jet>();
            public float ValidSince;
            public float AccumJet, AccumRing, AccumDbg, FlowNext;
            public bool HasAxis;
            public Vector3 BaseAxis, Axis;
            public readonly List<Vector3> TrenchPts = new List<Vector3>();   // trench objects, relative to Ground
            public float ExitPos, ExitNeg;                                    // how far the trench reaches each way along Axis (0 = no exit that way)
            public float[] ProfPos, ProfNeg;   // ground height along the axis, every ProfileStep metres
            public bool LeftPad;
            public bool JetsLogged, NoFlowLogged, PortalLogged, ParticlesDumped;
            public int ProbeStage;
            public bool AwayFromPad;   // measured against the pad itself rather than the ground under the engine
            public float AccumStock;
            public readonly List<MemEntry> Mem = new List<MemEntry>();
            public readonly List<MemEntry> Young = new List<MemEntry>();   // stock particles seen soon after birth: where the steam comes out
            public PadCloud Cloud;
            public float AccumCloud, AccumBase;
            public const int FloorBins = 17;                       // 10 m bins out to 170 m
            public readonly float[] Floor = new float[FloorBins];   // low edge of the stock steam height per bin, relative to the pad ground
            public readonly bool[] FloorOk = new bool[FloorBins];
            public readonly List<float>[] FloorTmp = new List<float>[FloorBins];
            public float NextFloor, CloudStart;
            public bool GroundDumped;
            public int StatLogs;
            public float StatNext;
        }

        struct Hit
        {
            public Vector3 Ground, Center, Up;
            public float Thrust, Height, Pressure;
            public Transform HitTransform;
        }

        sealed class Cluster
        {
            public Vector3 G, C, U;
            public float W, H, P;
            public Transform HitTransform;
        }

        string _dir, _cfgPath;
        SteamSettings _s = new SteamSettings();
        GameBridge _b = new GameBridge();
        Func<bool> _featureOn;
        Texture2D _atlas;
        Material _mat;
        DateTime _cfgStamp;

        readonly Dictionary<Transform, SteamEmitter> _emitters = new Dictionary<Transform, SteamEmitter>();
        readonly List<Transform> _padPoints = new List<Transform>();
        readonly List<Transform> _trench = new List<Transform>();
        readonly List<State> _states = new List<State>();
        readonly List<PadCloud> _clouds = new List<PadCloud>();
        readonly Dictionary<Transform, bool> _vesselCache = new Dictionary<Transform, bool>();
        readonly List<Hit> _hits = new List<Hit>();
        readonly List<Cluster> _clusters = new List<Cluster>();
        readonly RaycastHit[] _rc = new RaycastHit[48];
        Component[] _sources = new Component[0];
        readonly FlowReader _flow = new FlowReader();
        readonly StockSteam _stock = new StockSteam();
        int _ctrlCount;
        float _stockRefreshT, _stockT;
        readonly List<object> _trails = new List<object>();
        readonly List<Transform> _owners = new List<Transform>();
        readonly List<Flow> _tmpFlows = new List<Flow>();
        float _trailT;
        bool _flowLocal;      // flow points turned out to be local to the engine, not world space
        int _flowsRead;

        float _srcT, _padT, _sampT, _toneT, _cfgT, _dbgT;
        Color _tone = new Color(0.95f, 0.96f, 0.98f);
        bool _toneLogged;
        float _dayK = 1f;
        Vector3 _sunDir = Vector3.up;
        float _sunElev = 1f;
        int _errors;
        float _lastError;
        bool _dead;

        public void Boot(string modDir, Func<bool> featureOn)
        {
            _dir = modDir;
            _featureOn = featureOn;
            _cfgPath = Path.Combine(modDir, "config.json");
            _s = SteamSettings.Load(_cfgPath);
            _cfgStamp = Stamp();

            if (!_b.Init())
            {
                SteamLog.Info("disabled: " + _b.Problem);
                _dead = true;
                return;
            }
            _atlas = PuffAtlas.BuildTexture();
            _mat = PuffAtlas.BuildMaterial(_atlas, _s.shader);
            if (_mat == null)
            {
                SteamLog.Info("disabled: no usable particle shader in this build.");
                _dead = true;
                return;
            }
            if (_s.useFlows)
            {
                if (_flow.Init()) SteamLog.Info("flow reader: " + _flow.HolderSummary());
                else SteamLog.Info("trench flow paths unavailable: " + _flow.Problem);
            }
            if (_s.volumetric)
            {
                if (PadVolume.Load(modDir)) SteamLog.Info("ray-marched volumetric drawing is on");
                else SteamLog.Info("ray-marched drawing off: " + PadVolume.Problem + " (using billboard puffs)");
            }
            ListShaders();
            SteamLog.Info("started v0.8.1. Engines are read from " + _b.PlumeSourceType.FullName +
                          "; pad objects: " + (_b.PadControllerType != null ? "LaunchPadController " : "") +
                          (_b.TrenchLightType != null ? "FlameTrenchLight" : ""));
        }

        void Update()
        {
            if (_dead) return;
            try
            {
                float dt = Time.deltaTime;
                if (dt <= 0f) return; // paused

                if (_errors > 0 && Time.time - _lastError > 20f) _errors = 0;
                _cfgT += dt;
                if (_cfgT > 3f) { _cfgT = 0f; ReloadConfigIfChanged(); }
                if (!_s.enabled) return;
                if (_s.respectFeatureToggle && _featureOn != null && !_featureOn()) return;

                _srcT += dt; _padT += dt; _toneT += dt; _sampT += dt; _trailT += dt;
                if (_srcT >= SourceRefresh || _sources.Length == 0 && _srcT > 0.25f)
                {
                    _srcT = 0f;
                    _sources = _b.FindAll(_b.PlumeSourceType);
                }
                if (_s.useFlows && _flow.Ready && _states.Count > 0 && _trailT >= TrailRefresh)
                {
                    _trailT = 0f;
                    _flow.CollectTrails(_sources, _trails, _owners);
                }
                if (_padT >= PadRefresh || _padPoints.Count == 0 && _padT > 0.5f) { _padT = 0f; RefreshPads(); }
                if (_toneT >= 1f) { _toneT = 0f; UpdateTone(); }
                UpdateStock(dt);
                if (_sampT >= SampleInterval) { _sampT = 0f; Sample(); }

                for (int i = 0; i < _states.Count; i++) Step(_states[i], dt);
                UpdateClouds(dt);

                if (_s.debugLog)
                {
                    _dbgT += dt;
                    if (_dbgT > 2f) { _dbgT = 0f; DebugDump(); }
                }
            }
            catch (Exception e)
            {
                _errors++;
                _lastError = Time.time;
                if (_errors <= 3) SteamLog.Info("error " + _errors + ": " + e);
                // drop everything cached from the scene that just changed and rediscover it
                _sources = new Component[0];
                _padPoints.Clear(); _trench.Clear(); _states.Clear(); _trails.Clear(); _owners.Clear();
                _srcT = 0f; _padT = 0f;
                if (_errors >= 25)
                {
                    SteamLog.Info("too many errors - steam disabled for this session.");
                    _dead = true;
                }
            }
        }

        bool _stockBroken;

        State BestState()
        {
            State best = null;
            for (int i = 0; i < _states.Count; i++)
                if (_states[i].Valid && (best == null || _states[i].Smoothed > best.Smoothed)) best = _states[i];
            return best;
        }

        /// <summary>Stores a handful of the live stock particles (in the pad frame). The stock launch smoke is a short burst; this keeps its footprint.</summary>
        void Remember(State st)
        {
            var smp = _stock.Samples;
            if (st.Anchor == null || smp.Count == 0) return;
            // Only the pad's own steam, only while the rocket is on the pad. Later the stock samples include the launch clamps' smoke
            // and whatever else flies up with the rocket; remembering those made outlets (and puffs) appear in the air.
            if (st.LeftPad || st.AwayFromPad) return;
            Vector3 org = st.Cloud != null ? st.Cloud.Origin : st.Ground;
            Vector3 pup = st.Cloud != null ? st.Cloud.Up : st.Up;
            if (Vector3.Dot(st.Center - org, pup) > 25f) return;
            int take = Mathf.Min(30, smp.Count);
            for (int i = 0; i < take; i++)
            {
                var p = smp[UnityEngine.Random.Range(0, smp.Count)];
                float ph = Vector3.Dot(p.Pos - org, pup);
                if (ph < -32f || ph > 25f) continue;
                var e = new MemEntry { LocalPos = st.Anchor.InverseTransformPoint(p.Pos), LocalVel = st.Anchor.InverseTransformDirection(p.Vel), Size = p.Size, Age01 = p.Age01 };
                if (st.Mem.Count < 700) st.Mem.Add(e);
                else st.Mem[UnityEngine.Random.Range(0, st.Mem.Count)] = e;
                if (p.Age01 < 0.3f)
                {
                    if (st.Young.Count < 300) st.Young.Add(e);
                    else st.Young[UnityEngine.Random.Range(0, st.Young.Count)] = e;
                }
            }
            if (st.StatLogs < 12 && Time.time >= st.StatNext)
            {
                st.StatNext = Time.time + 1f;
                st.StatLogs++;
                Vector3 c = Vector3.zero, v = Vector3.zero; float far = 0f, up = 0f, sz = 0f;
                for (int i = 0; i < smp.Count; i++)
                {
                    Vector3 d = smp[i].Pos - org;
                    Vector3 hz = Vector3.ProjectOnPlane(d, pup);
                    c += hz; v += Vector3.ProjectOnPlane(smp[i].Vel, pup); up += Vector3.Dot(d, pup); sz += smp[i].Size;
                    far = Mathf.Max(far, hz.magnitude);
                }
                float n = smp.Count;
                SteamLog.Info("stock steam particles: n=" + smp.Count + " remembered=" + st.Mem.Count + " outlets=" + st.Young.Count + " mean offset " + (c / n).magnitude.ToString("F0") +
                              " m toward " + (c / n).normalized + " (farthest " + far.ToString("F0") + " m), mean height " + (up / n).ToString("F1") +
                              " m, mean flow " + (v / n) + ", mean size " + (sz / n).ToString("F1") + " m");
            }
        }

        /// <summary>Keeps the list of live stock steam particles fresh. A failure here only switches this feature off.</summary>
        float _hideT;

        void UpdateStock(float dt)
        {
            if (_stock.HiddenCount > 0 && !_s.replaceStock) _stock.Restore();
            if (_s.replaceStock && !_stockBroken)
            {
                _hideT += dt;
                if (_hideT >= 1f)
                {
                    _hideT = 0f;
                    try { _stock.HideScan(_padPoints, 300f); }
                    catch (Exception e) { _stockBroken = true; SteamLog.Info("hiding the stock steam failed: " + e.Message); }
                }
            }
            var st = BestState();
            if (!_s.followStock || _stockBroken || st == null) { _stock.Samples.Clear(); return; }
            try
            {
                _stockRefreshT += dt; _stockT += dt;
                Vector3 org = st.Cloud != null ? st.Cloud.Origin : st.Ground;
                Vector3 oup = st.Cloud != null ? st.Cloud.Up : st.Up;
                if (_stockRefreshT >= 0.5f) { _stockRefreshT = 0f; _stock.Refresh(org, oup, 250f); }
                if (_stockT >= 0.1f) { _stockT = 0f; _stock.Collect(org, oup, 220f); Remember(st); }
                if (_s.dumpParticles && !st.ParticlesDumped && Time.time - st.ValidSince > 2.5f)
                {
                    st.ParticlesDumped = true;
                    _stock.Dump(org, oup, 250f);
                }
                if (_s.dumpParticles && st.ProbeStage < 2 && Time.time - st.ValidSince > (st.ProbeStage == 0 ? 3f : 9f))
                {
                    st.ProbeStage++;
                    ReduxProbe.Dump(st.ProbeStage == 1 ? "3 s after ignition" : "9 s after ignition");
                }
            }
            catch (Exception e)
            {
                _stockBroken = true;
                _stock.Samples.Clear();
                SteamLog.Info("following the stock steam is off: " + e.Message);
            }
        }

        /// <summary>Logs the loaded shaders that look related to smoke, volumes or particles (to see whether the game has one worth reusing).</summary>
        void ListShaders()
        {
            try
            {
                var all = Resources.FindObjectsOfTypeAll<Shader>();
                string[] keys = { "smoke", "steam", "cloud", "volum", "plume", "particle", "fog", "vfx", "dust", "ground", "redux", "raymarch" };
                int shown = 0;
                for (int i = 0; i < all.Length && shown < 80; i++)
                {
                    if (all[i] == null) continue;
                    string n = all[i].name, l = n.ToLowerInvariant();
                    for (int k = 0; k < keys.Length; k++)
                        if (l.IndexOf(keys[k], StringComparison.Ordinal) >= 0) { SteamLog.Info("  shader: " + n); shown++; break; }
                }
                SteamLog.Info("shaders loaded: " + all.Length + " (" + shown + " listed above that look related)");
            }
            catch (Exception e) { SteamLog.Info("shader list skipped: " + e.Message); }
        }

        // ------------------------------------------------------------------------------------------------ config

        DateTime Stamp()
        {
            try { return File.GetLastWriteTimeUtc(_cfgPath); } catch { return DateTime.MinValue; }
        }

        void ReloadConfigIfChanged()
        {
            var st = Stamp();
            if (st == _cfgStamp) return;
            _cfgStamp = st;
            _s = SteamSettings.Load(_cfgPath);
            foreach (var e in _emitters.Values) e.SetMax(_s.maxParticles);
            if (_s.useFlows && !_flow.Ready) _flow.Init();
            for (int i = 0; i < _states.Count; i++)
            {
                var cur = _states[i];
                if (cur.Valid && !_s.useAxis) cur.HasAxis = false;
                else if (cur.Valid && cur.BaseAxis.sqrMagnitude > 0.1f) { cur.HasAxis = true; ApplyAxis(cur); }
            }
            for (int i = 0; i < _clouds.Count; i++)
            {
                var c = _clouds[i];
                if (c == null) continue;
                c.Settings = _s;
                if (!_s.volumetric && c.Volume != null) { c.Volume.Destroy(); c.Volume = null; }
                else if (_s.volumetric && c.Volume == null && PadVolume.Ready) c.Volume = new PadVolume(_s.cloudCapacity);
            }
            SteamLog.Info("config.json reloaded");
        }

        // ------------------------------------------------------------------------------------------------ world discovery

        void RefreshPads()
        {
            _padPoints.Clear();
            _trench.Clear();
            if (_b.PadControllerType != null)
                foreach (var c in _b.FindAll(_b.PadControllerType)) _padPoints.Add(c.transform);
            _ctrlCount = _padPoints.Count;
            if (_b.TrenchLightType != null && _s.useTrenchLights)
                foreach (var c in _b.FindAll(_b.TrenchLightType)) { _trench.Add(c.transform); _padPoints.Add(c.transform); }
        }

        void UpdateTone()
        {
            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional && (sun == null || l.intensity > sun.intensity)) sun = l;
            }
            // "up" is the planet's up at the pad, not world Y - with the wrong one the sun looks to be below the horizon
            if (_states.Count == 0) return;
            Vector3 up = _states[0].Up;
            if (sun == null) { _dayK = 1f; _tone = new Color(0.95f, 0.96f, 0.98f); return; }

            float elev = Vector3.Dot(up, -sun.transform.forward);        // 1 = sun overhead, <0 = below horizon
            _sunDir = -sun.transform.forward;
            _sunElev = elev;
            _dayK = Smooth(-0.08f, 0.30f, elev);
            Color day = Color.Lerp(Color.white, sun.color, 0.5f) * 0.96f;
            Color dusk = new Color(1f, 0.70f, 0.52f) * 0.8f;
            Color night = new Color(0.20f, 0.22f, 0.29f);
            float duskK = 1f - Mathf.Abs(Smooth(-0.08f, 0.30f, elev) * 2f - 1f);   // peaks mid-twilight
            Color c = Color.Lerp(night, day, _dayK);
            c = Color.Lerp(c, dusk, duskK * 0.45f);
            c.a = 1f;
            _tone = c;
            if (!_toneLogged)
            {
                _toneLogged = true;
                SteamLog.Info("tone: sun='" + sun.name + "' elevation=" + elev.ToString("F2") + " dayK=" + _dayK.ToString("F2") +
                              " colour=" + c.r.ToString("F2") + "," + c.g.ToString("F2") + "," + c.b.ToString("F2"));
            }
        }

        // ------------------------------------------------------------------------------------------------ sampling

        void Sample()
        {
            _hits.Clear();
            for (int i = 0; i < _sources.Length; i++)
            {
                var src = _sources[i];
                if (src == null) continue;
                GameObject go = src.gameObject;
                if (go == null || !go.activeInHierarchy) continue;

                float thrust = _b.Throttle(src) * _b.MaxThrustKN(src);
                if (thrust < MinThrustKN) continue;

                Vector3 up = _b.Up(src);
                Vector3 center = _b.NozzleCenter(src);
                Vector3 ground; Transform hitT;
                if (!FindGround(src, center, up, out ground, out hitT)) continue;

                _hits.Add(new Hit
                {
                    Ground = ground, Center = center, Up = up, Thrust = thrust,
                    Height = Mathf.Max(0f, Vector3.Dot(center - ground, up)),
                    Pressure = _b.PressureAtm(src), HitTransform = hitT
                });
            }

            // group engines that hit the same patch of ground (one rocket = one cloud)
            _clusters.Clear();
            for (int i = 0; i < _hits.Count; i++)
            {
                var h = _hits[i];
                Cluster cl = null;
                for (int j = 0; j < _clusters.Count; j++)
                    if ((_clusters[j].G / _clusters[j].W - h.Ground).sqrMagnitude < ClusterRadius * ClusterRadius) { cl = _clusters[j]; break; }
                if (cl == null) { cl = new Cluster(); _clusters.Add(cl); }
                cl.G += h.Ground * h.Thrust; cl.C += h.Center * h.Thrust; cl.U += h.Up * h.Thrust;
                cl.H += h.Height * h.Thrust; cl.P += h.Pressure * h.Thrust; cl.W += h.Thrust;
                cl.HitTransform = h.HitTransform;
            }

            for (int i = 0; i < _states.Count; i++) _states[i].Matched = false;
            for (int i = 0; i < _clusters.Count; i++)
            {
                var cl = _clusters[i];
                Vector3 g = cl.G / cl.W;
                State st = null;
                for (int j = 0; j < _states.Count; j++)
                    if (!_states[j].Matched && (_states[j].Ground - g).sqrMagnitude < StateMatchRadius * StateMatchRadius) { st = _states[j]; break; }
                if (st == null)
                {
                    st = new State { Root = null };
                    _states.Add(st);
                    st.NextCheck = 0f;
                }
                st.Matched = true;
                st.LastSeen = Time.time;
                st.PrevThrust = st.Thrust;
                st.Ground = g; st.Center = cl.C / cl.W; st.Up = (cl.U / cl.W).normalized;
                st.Height = cl.H / cl.W; st.Pressure = cl.P / cl.W; st.Thrust = cl.W;
                // engines on a pad sit a few metres up; one that is higher has left it (or never was on it): no more pad steam
                if (st.Height > 35f) st.LeftPad = true;
                else if (st.LeftPad && st.Height < 12f) st.LeftPad = false;   // came back down onto a pad
                st.HitTransform = cl.HitTransform;
                if (st.Pad != null)
                {
                    // measured from the pad itself: the ground under a climbing rocket can be a tower, an arm or a stage
                    Vector3 dpad = st.Center - st.Pad.position;
                    float alt = Vector3.Dot(dpad, st.Up);
                    float away = Vector3.ProjectOnPlane(dpad, st.Up).magnitude;
                    if (alt > 26f || away > 70f) st.AwayFromPad = true;
                    else if (alt < 12f && away < 45f) st.AwayFromPad = false;
                }

                if (st.Valid && (st.Anchor == null || st.Pad != null && (st.Pad.position - st.Ground).sqrMagnitude > 1.5f * _s.padRadius * _s.padRadius))
                {
                    // the scene moved on (new launch, reload): forget this site and look again
                    st.Valid = false; st.Exits.Clear(); st.Jets.Clear(); st.NextCheck = 0f;
                }
                if (!st.Valid && Time.time >= st.NextCheck) SetupState(st);
                if (st.Valid && _s.scanExits && st.Exits.Count == 0 && st.ScanTries < 3 && Time.time >= st.NextScan && st.Thrust > 0f)
                {
                    st.ScanTries++;
                    st.NextScan = Time.time + 4f;
                    ScanExits(st);
                }
                if (st.Valid && Time.time >= st.FlowNext) { st.FlowNext = Time.time + JetRefresh; RefreshJets(st); }

                float full = _s.referenceThrustKN;
                // ignition / sudden throttle-up: thrust is well above what the smoothed value has caught up to
                if (st.Valid && Time.time - st.LastBlast > 4f &&
                    st.Thrust > 0.2f * full && st.Smoothed < 0.45f * st.Thrust)
                {
                    st.PendingBlast = true;
                    st.LastBlast = Time.time;
                }
            }

            for (int i = _states.Count - 1; i >= 0; i--)
            {
                var st = _states[i];
                if (st.Matched) continue;
                st.PrevThrust = st.Thrust;
                st.Thrust = 0f;
                if (Time.time - st.LastSeen > StateForgetSeconds && st.Smoothed < 0.5f) _states.RemoveAt(i);
            }
        }

        /// <summary>True for anything that belongs to a vessel. Vessels live under #PhysXReference; the pad and the terrain do not.</summary>
        bool IsVessel(Transform t)
        {
            int guard = 0;
            for (Transform p = t; p != null && guard < 40; p = p.parent, guard++)
                if (p.name.StartsWith("#PhysXReference", StringComparison.Ordinal)) return true;
            return t.GetComponentInParent(_b.PlumeSourceType) != null;
        }

        /// <summary>First solid thing straight below the nozzles that is not the engine itself.</summary>
        bool FindGround(Component src, Vector3 center, Vector3 up, out Vector3 ground, out Transform hitT)
        {
            ground = center; hitT = null;
            float range = _s.maxHeight * 1.5f;
            int n = Physics.RaycastNonAlloc(center + up * 0.3f, -up, _rc, range + 0.3f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = _rc[i];
                if (h.collider == null || h.distance < 0.35f || h.distance >= best) continue;
                if (IsVessel(h.collider.transform)) continue; // a rocket (this one's tanks and stages included) is never the ground
                best = h.distance;
                ground = h.point;
                hitT = h.collider.transform;
            }
            return hitT != null;
        }

        void SetupState(State st)
        {
            st.NextCheck = Time.time + 2f;
            st.Outlets.Clear();

            // a real launch-pad object wins over a stray trench light, which is what made the site jump around before
            Transform pad = null;
            float best = _s.padRadius * _s.padRadius;
            for (int pass = 0; pass < 2 && pad == null; pass++)
            {
                int from = pass == 0 ? 0 : Mathf.Min(_ctrlCount, _padPoints.Count);
                int to = pass == 0 ? Mathf.Min(_ctrlCount, _padPoints.Count) : _padPoints.Count;
                for (int i = from; i < to; i++)
                {
                    var p = _padPoints[i];
                    if (p == null) continue;
                    float d = (p.position - st.Ground).sqrMagnitude;
                    if (d < best) { best = d; pad = p; }
                }
            }

            if (pad == null && !_s.allowAnyGround) { st.Valid = false; return; }

            st.Pad = pad;
            st.Root = pad != null ? pad.root : (st.HitTransform != null ? st.HitTransform.root : null);
            if (st.Root == null) { st.Valid = false; return; }

            if (pad != null)
            {
                for (int i = 0; i < _trench.Count; i++)
                {
                    var t = _trench[i];
                    if (t == null || (t.position - st.Ground).sqrMagnitude > _s.padRadius * _s.padRadius) continue;
                    var o = new Outlet { T = t, IsLight = true };
                    RaycastHit hit;
                    if (Physics.Raycast(t.position, -st.Up, out hit, 80f, ~0, QueryTriggerInteraction.Ignore))
                        o.Drop = hit.distance;
                    st.Outlets.Add(o);
                }
                AddNamedPadObjects(st, pad);
                for (int i = 0; i < _s.manualOutlets.Length; i++)
                {
                    var m = _s.manualOutlets[i];
                    st.Outlets.Add(new Outlet
                    {
                        T = pad, Manual = true,
                        LocalPos = new Vector3(m.x, m.y, m.z),
                        LocalDir = new Vector3(m.dirX, m.dirY, m.dirZ)
                    });
                }
            }
            st.Valid = true;
            st.ValidSince = Time.time;
            st.Anchor = pad != null ? pad : st.HitTransform;
            st.ScanTries = 0; st.NextScan = Time.time;
            SetupAxis(st, pad);
            UpdateTone();
            SteamLog.Info("pad site found: pad=" + (pad != null ? pad.name : "(any ground)") +
                              " outlets=" + st.Outlets.Count + " ground=" + st.Ground);
        }

        // ------------------------------------------------------------------------------------------------ trench exits from the ground shape

        /// <summary>Measures the ground around the engines and finds where the flame trench opens out (see ExitFinder).</summary>
        void ScanExits(State st)
        {
            st.Exits.Clear();
            if (st.Anchor == null) return;
            Vector3 centre = st.Ground, up = st.Up;
            ExitFinder.Sampler sampler = delegate (Vector3 off, out float height)
            {
                height = 0f;
                Vector3 from = centre + off + up * 50f;
                int n = Physics.RaycastNonAlloc(from, -up, _rc, 130f, ~0, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue; Vector3 pt = from; bool any = false;
                for (int i = 0; i < n; i++)
                {
                    var h = _rc[i];
                    if (h.collider == null || h.distance >= best) continue;
                    if (IsVessel(h.collider.transform)) continue;   // the rocket
                    best = h.distance; pt = h.point; any = true;
                }
                if (!any) return false;
                height = Vector3.Dot(pt - centre, up);
                return true;
            };
            string report;
            List<ExitFinder.Exit> found;
            try { found = ExitFinder.Find(sampler, up, _s.exitMinDepth, out report); }
            catch (Exception e) { SteamLog.Info("exit scan failed: " + e.Message); return; }
            SteamLog.Info(report);
            for (int i = 0; i < found.Count; i++)
            {
                var f = found[i];
                var ex = new ExitInfo
                {
                    LocalPos = st.Anchor.InverseTransformPoint(centre + f.Offset),
                    LocalDir = st.Anchor.InverseTransformDirection(f.Dir),
                    Run = f.Run, Dist = f.Dist
                };
                st.Exits.Add(ex);
                SteamLog.Info("  trench exit " + i + ": " + f.Dist.ToString("F0") + " m from the engines, low ground runs " + f.Run.ToString("F0") +
                              " m, direction " + f.Dir + ", floor " + Vector3.Dot(f.Offset, up).ToString("F1") + " m relative to the engines' ground point");
            }
        }

        Vector3 ExitPos(State st, ExitInfo e) { return st.Anchor.TransformPoint(e.LocalPos); }

        Vector3 ExitDir(State st, ExitInfo e)
        {
            Vector3 d = Vector3.ProjectOnPlane(st.Anchor.TransformDirection(e.LocalDir), st.Up);
            return d.sqrMagnitude < 0.0001f ? RandomHorizontal(st.Up) : d.normalized;
        }

        ExitInfo PickExit(State st)
        {
            float total = 0f;
            for (int i = 0; i < st.Exits.Count; i++) total += st.Exits[i].Run;
            float r = UnityEngine.Random.value * total;
            for (int i = 0; i < st.Exits.Count; i++)
            {
                r -= st.Exits[i].Run;
                if (r <= 0f) return st.Exits[i];
            }
            return st.Exits[st.Exits.Count - 1];
        }

        /// <summary>One puff out of a trench exit: starts over the exit floor, fans out and rolls along the low ground.</summary>
        void EmitExit(SteamEmitter em, State st, float I, float sizeBase, float speedMul, float life, float boost)
        {
            var ex = PickExit(st);
            Vector3 p0 = ExitPos(st, ex), dir = ExitDir(st, ex);
            Vector3 lateral = Vector3.Cross(st.Up, dir);
            float reach = Mathf.Clamp(ex.Run / 100f, 0.6f, 1.6f);       // longer bowl, longer reach
            float sz = sizeBase * UnityEngine.Random.Range(0.9f, 1.6f);
            float mouth = (4f + 6f * I) * _s.size;
            Vector3 pos = p0 + dir * UnityEngine.Random.Range(-2f, 8f) + lateral * UnityEngine.Random.Range(-1f, 1f) * mouth
                          + st.Up * (sz * 0.35f + UnityEngine.Random.Range(0f, 5f));
            float speed = Mathf.Lerp(16f, 46f, I) * speedMul * reach * UnityEngine.Random.Range(0.3f, 1.15f) * boost;
            float fan = UnityEngine.Random.Range(-0.5f, 0.5f) * (0.5f + 0.5f * UnityEngine.Random.value);
            Vector3 vel = (dir + lateral * fan).normalized * speed + st.Up * UnityEngine.Random.Range(0.8f, 3.5f);
            Puff(em, st, pos, vel, sz, life * UnityEngine.Random.Range(0.6f, 1f), I, 0.66f, p0);
        }

        // ------------------------------------------------------------------------------------------------ trench flows

        /// <summary>Re-reads Redux's traced exhaust paths and turns the ones near this launch site into steam jets.</summary>
        void RefreshJets(State st)
        {
            if (!_s.useFlows || !_flow.Ready || _trails.Count == 0)
            {
                BuildPortalJets(st);
                if (_s.useFlows && !st.NoFlowLogged && Time.time - st.ValidSince > 3f)
                {
                    st.NoFlowLogged = true;
                    SteamLog.Info("no smoke trails found in the engines or plume renderer. " +
                                  (_flow.Ready ? _flow.Describe(_sources.Length > 0 ? _sources[0] : null, 0) : "flow reader: " + _flow.Problem));
                }
                return;
            }

            // Redux normally reports world positions; if none of them land near the pad, try them as engine-local.
            bool first = _flowLocal;
            for (int pass = 0; pass < 2; pass++)
            {
                bool local = pass == 0 ? first : !first;
                var found = new List<Jet>();
                _tmpFlows.Clear();
                for (int i = 0; i < _trails.Count; i++)
                {
                    Transform space = null;
                    if (local) { space = i < _owners.Count ? _owners[i] : null; if (space == null) continue; }
                    _flow.ReadFlows(_trails[i], _tmpFlows, space);
                }
                _flowsRead = _tmpFlows.Count;
                for (int i = 0; i < _tmpFlows.Count; i++) AddJet(found, _tmpFlows[i], st);
                if (found.Count > 0)
                {
                    if (local != _flowLocal)
                    {
                        _flowLocal = local;
                        SteamLog.Info("flow points are " + (local ? "local to the engine" : "world space"));
                    }
                    st.Jets.Clear();
                    st.Jets.AddRange(found);
                    if (!st.JetsLogged)
                    {
                        st.JetsLogged = true;
                        SteamLog.Info("trench flows: " + found.Count + " jets from " + _trails.Count + " smoke trail(s)");
                        for (int i = 0; i < found.Count && i < 6; i++)
                        {
                            var j = found[i];
                            SteamLog.Info("  jet " + i + ": " + (j.Covered ? "trench exit " + j.Exit : "open path from " + j.P[0]) +
                                          " dir=" + j.Dir + " len=" + j.Len.ToString("F0") + "m share=" + j.W.ToString("F2"));
                        }
                    }
                    return;
                }
            }
            BuildPortalJets(st);
            if (!st.NoFlowLogged && Time.time - st.ValidSince > 3f)
            {
                st.NoFlowLogged = true;
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < _trails.Count && i < 4; i++) sb.Append(" trail").Append(i).Append("[").Append(_flow.Peek(_trails[i])).Append("]");
                SteamLog.Info("no trench flow paths near this pad (flows read: " + _flowsRead + ", trails: " + _trails.Count + ")" + sb + ". " +
                              (_flow.Ready ? _flow.Describe(_sources.Length > 0 ? _sources[0] : null, _trails.Count) : _flow.Problem));
            }
        }

        /// <summary>
        /// Exits taken from the trench lights. A FlameTrenchLight sits in the lit opening of the trench (the red glow at
        /// the foot of the pad), so the steam comes out there and runs away from the rocket.
        /// </summary>
        void BuildPortalJets(State st)
        {
            st.Jets.Clear();
            if (!_s.usePortals) return;
            for (int i = 0; i < st.Outlets.Count; i++)
            {
                var o = st.Outlets[i];
                if (!o.IsLight || o.T == null) continue;
                Vector3 d = o.T.position - st.Ground;
                Vector3 h = Vector3.ProjectOnPlane(d, st.Up);
                float hd = h.magnitude;
                if (hd < 10f || hd > 140f) continue;
                Vector3 dir = h / hd;
                Vector3 exit = o.T.position - st.Up * Mathf.Clamp(o.Drop, 0f, 30f);
                bool merged = false;
                for (int k = 0; k < st.Jets.Count; k++)
                    if ((st.Jets[k].Exit - exit).sqrMagnitude < 36f) { st.Jets[k].W += 1f; merged = true; break; }
                if (merged) continue;
                st.Jets.Add(new Jet { P = new[] { exit, exit + dir * 10f }, N = 2, Len = 10f, W = 1f, Covered = true, Exit = exit, Dir = dir });
                if (!st.PortalLogged)
                    SteamLog.Info("trench portal from '" + o.T.name + "': " + hd.ToString("F0") + " m from the engines, " +
                                  Vector3.Dot(d, st.Up).ToString("F0") + " m up, drop to floor " + o.Drop.ToString("F1") + " m, heading " + dir);
            }
            if (st.Jets.Count > 0) st.PortalLogged = true;
        }

        void AddJet(List<Jet> into, Flow f, State st)
        {
            var pts = new Vector3[4];
            int n = FlowGeo.Polyline(f, pts);
            float len = FlowGeo.Length(pts, n);
            float r2 = FlowRadius * FlowRadius;
            if ((pts[0] - st.Ground).sqrMagnitude > r2 && (pts[n - 1] - st.Ground).sqrMagnitude > r2) return;

            var j = new Jet { P = pts, N = n, Len = len, W = Mathf.Max(0.05f, f.Share) };
            Vector3 tan;
            if (f.Covered > 2f)
            {
                j.Covered = true;
                j.Exit = FlowGeo.PointAt(pts, n, Mathf.Min(f.Covered, len), out tan);
                j.Dir = Vector3.ProjectOnPlane(tan, st.Up);
            }
            else
            {
                j.Dir = Vector3.ProjectOnPlane(pts[n - 1] - pts[0], st.Up);
            }
            if (j.Dir.sqrMagnitude < 0.01f) j.Dir = Vector3.ProjectOnPlane(pts[n - 1] - pts[0], st.Up);
            if (j.Dir.sqrMagnitude < 0.01f) j.Dir = RandomHorizontal(st.Up); else j.Dir.Normalize();

            // engines in a cluster all report the same path; merge duplicates
            for (int i = 0; i < into.Count; i++)
            {
                var o = into[i];
                if (o.Covered != j.Covered) continue;
                bool same = j.Covered
                    ? (o.Exit - j.Exit).sqrMagnitude < 16f && Vector3.Dot(o.Dir, j.Dir) > 0.8f
                    : (o.P[0] - j.P[0]).sqrMagnitude < 16f && (o.P[o.N - 1] - j.P[j.N - 1]).sqrMagnitude < 36f;
                if (same) { o.W += j.W; return; }
            }
            into.Add(j);
        }

        // ------------------------------------------------------------------------------------------------ trench axis

        /// <summary>
        /// Works out the line the flame trench runs along. Redux does not publish it, so: a line fitted through the
        /// trench lights / trench-named objects when there are two or more apart, else the pad's forward axis;
        /// then turned by trenchHeadingDeg from config.json.
        /// </summary>
        void SetupAxis(State st, Transform pad)
        {
            st.HasAxis = false;
            if (!_s.useAxis) return;
            var pts = new List<Vector3>();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < st.Outlets.Count; i++)
            {
                var o = st.Outlets[i];
                if (o.Manual || o.T == null) continue;
                pts.Add(o.T.position);
                sb.Append(" '").Append(o.T.name).Append("'@").Append(o.T.position - st.Ground);
            }
            Vector3 padFwd = pad != null ? AxisFit.Flatten(pad.forward, st.Up, Vector3.forward) : AxisFit.Flatten(Vector3.forward, st.Up, Vector3.right);
            st.TrenchPts.Clear();
            for (int i = 0; i < pts.Count; i++) st.TrenchPts.Add(pts[i] - st.Ground);
            Vector3 fitted; string how;
            if (_s.autoAxis && AxisFit.FitLine(pts, st.Up, 14f, out fitted)) { st.BaseAxis = fitted; how = "line through " + pts.Count + " trench objects"; }
            else { st.BaseAxis = padFwd; how = "pad forward (" + pts.Count + " trench objects, not enough spread)"; }
            st.HasAxis = true;
            ApplyAxis(st);
            SteamLog.Info("trench line: " + how + "; heading offset " + _s.trenchHeadingDeg.ToString("F0") + " deg; line=" + st.Axis +
                          " padForward=" + padFwd + "; trench objects:" + (sb.Length > 0 ? sb.ToString() : " none"));
        }

        /// <summary>Applies the heading offset from config and measures the ground height along the line (so clouds sit on it).</summary>
        void ApplyAxis(State st)
        {
            if (!st.HasAxis) return;
            st.Axis = AxisFit.Rotate(st.BaseAxis, st.Up, _s.trenchHeadingDeg);
            st.ProfPos = BuildProfile(st, st.Axis);
            st.ProfNeg = BuildProfile(st, -st.Axis);

            // the trench reaches as far as its furthest object does; a side with nothing out there has no exit
            float pos = 0f, neg = 0f;
            for (int i = 0; i < st.TrenchPts.Count; i++)
            {
                float along = Vector3.Dot(Vector3.ProjectOnPlane(st.TrenchPts[i], st.Up), st.Axis);
                pos = Mathf.Max(pos, along); neg = Mathf.Max(neg, -along);
            }
            st.ExitPos = pos >= 20f ? pos : 0f;
            st.ExitNeg = neg >= 20f ? neg : 0f;
            if (st.ExitPos <= 0f && st.ExitNeg <= 0f) { st.ExitPos = 30f; st.ExitNeg = _s.trenchTwoSided ? 30f : 0f; }
            if (!_s.trenchTwoSided)
            {
                if (st.ExitPos >= st.ExitNeg) st.ExitNeg = 0f; else st.ExitPos = 0f;
            }
            SteamLog.Info("trench exits along the line: +" + st.ExitPos.ToString("F0") + " m / -" + st.ExitNeg.ToString("F0") + " m");
        }

        float[] BuildProfile(State st, Vector3 dir)
        {
            var arr = new float[ProfileCount];
            float last = 0f;
            for (int i = 0; i < ProfileCount; i++)
            {
                Vector3 from = st.Ground + dir * (i * ProfileStep) + st.Up * 70f;
                int n = Physics.RaycastNonAlloc(from, -st.Up, _rc, 160f, ~0, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue; Vector3 pt = from; bool any = false;
                for (int j = 0; j < n; j++)
                {
                    if (_rc[j].collider == null || _rc[j].distance >= best) continue;
                    best = _rc[j].distance; pt = _rc[j].point; any = true;
                }
                if (any)
                {
                    float h = Vector3.Dot(pt - st.Ground, st.Up);
                    if (h < 4f) last = Mathf.Max(h, -30f);   // anything taller is the tower or the rocket, not ground
                }
                arr[i] = last;
            }
            return arr;
        }

        static readonly string[] PadKeys = { "trench", "duct", "outlet", "deflector", "exhaust", "flame" };
        static readonly string[] DumpKeys = { "trench", "duct", "outlet", "deflector", "exhaust", "flame", "steam", "deluge", "vent", "smoke", "fx", "pad" };

        static bool HasAny(string lower, string[] keys)
        {
            for (int i = 0; i < keys.Length; i++) if (lower.IndexOf(keys[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>Fallback when Redux reports no flow paths: pick up objects in the pad's hierarchy named like a trench.</summary>
        void AddNamedPadObjects(State st, Transform pad)
        {
            // start at the pad itself, not the whole scene: the scene root holds far more objects than the scan cap
            Transform scanRoot = pad.parent != null ? pad.parent : pad;
            Transform[] all = scanRoot.GetComponentsInChildren<Transform>(true);
            float r2 = _s.padRadius * _s.padRadius;
            int added = 0, dumped = 0, scanned = Mathf.Min(all.Length, 4000);
            if (_s.dumpPadObjects) SteamLog.Info("pad objects under '" + scanRoot.name + "' (" + all.Length + " in total), nearest 60 shown in scan order:");
            for (int i = 0; i < scanned; i++)
            {
                var t = all[i];
                if (t == null) continue;
                Vector3 off = t.position - st.Ground;
                if (off.sqrMagnitude > r2) continue;
                string lower = t.name.ToLowerInvariant();

                if (_s.dumpPadObjects && dumped < 60)
                {
                    dumped++;
                    SteamLog.Info("  pad object '" + t.name + "' offset=" + off + " parent=" + (t.parent != null ? t.parent.name : "-"));
                }
                if (added >= 8 || !HasAny(lower, PadKeys)) continue;
                bool near = false;
                for (int k = 0; k < st.Outlets.Count && !near; k++)
                    if (st.Outlets[k].T != null && (st.Outlets[k].T.position - t.position).sqrMagnitude < 64f) near = true;
                if (near) continue;

                var o = new Outlet { T = t };
                RaycastHit hit;
                if (Physics.Raycast(t.position, -st.Up, out hit, 80f, ~0, QueryTriggerInteraction.Ignore)) o.Drop = hit.distance;
                st.Outlets.Add(o);
                added++;
                SteamLog.Info("  trench-like object '" + t.name + "' offset=" + off + " parent=" + (t.parent != null ? t.parent.name : "-"));
            }
            SteamLog.Info("pad hierarchy: scanned " + scanned + " objects, " + added + " trench-like outlets added");
        }

        // ------------------------------------------------------------------------------------------------ emission

        SteamEmitter EmitterFor(Transform root)
        {
            SteamEmitter e;
            if (_emitters.TryGetValue(root, out e) && e.Alive) return e;
            e = new SteamEmitter(root, _mat, _s.maxParticles);
            _emitters[root] = e;
            SteamLog.Info("steam emitter created under '" + root.name + "'");
            return e;
        }

        void Step(State st, float dt)
        {
            float rate = st.Thrust > st.Smoothed ? 5f : 2.2f;
            st.Smoothed = Mathf.Lerp(st.Smoothed, st.Thrust, 1f - Mathf.Exp(-rate * dt));
            if (!st.Valid || st.Root == null) return;
            if (_s.cloudModel && _s.followStock && _stockBroken == false)
            {
                if (st.Cloud != null || st.Young.Count + st.Mem.Count > 0) { StepCloud(st, dt); return; }
                if (Time.time - st.ValidSince < 4f) return;   // give the stock steam a moment to show itself before falling back
            }
            if (st.LeftPad || st.AwayFromPad) { st.PendingBlast = false; return; }

            if (_s.debugAxis && st.Thrust > 0f) DebugAxis(st, dt);

            float I = Mathf.Clamp01(st.Smoothed / _s.referenceThrustKN);
            if (I < 0.02f) return;

            float heightFactor = 1f - Smooth(0.25f * _s.maxHeight, 0.6f * _s.maxHeight, st.Height);   // steam stops once the rocket has left the pad
            float airFactor = Mathf.Clamp01((st.Pressure - _s.minPressureAtm) / 0.25f);
            float k = Mathf.Pow(I, 0.7f) * heightFactor * airFactor * _s.density;
            // an ignition burst only counts on the pad: a throttle-up in flight must not throw steam at the old pad
            if (st.PendingBlast && st.Height > 0.3f * _s.maxHeight) st.PendingBlast = false;
            if (k < 0.01f && !st.PendingBlast) return;

            var em = EmitterFor(st.Root);
            float sizeBase = Mathf.Lerp(8f, 16f, Mathf.Pow(I, 0.6f)) * _s.size;
            float speedMul = _s.spreadSpeed;
            float life = _s.lifetimeSeconds;

            bool exits = st.Exits.Count > 0;
            bool jets = st.Jets.Count > 0 || exits;   // traced paths, the lit trench portal, and the exit bowl found from the ground shape
            // the guessed trench line is the last resort
            bool line = !jets && _s.useAxis && st.HasAxis && st.NoFlowLogged;
            bool stock = _s.followStock && st.Mem.Count > 0;
            bool bulge = _s.groundCloud || (!jets && !line && !stock && _s.radialFallback && Time.time - st.ValidSince > 4f);

            if (st.PendingBlast)
            {
                st.PendingBlast = false;
                int n = Mathf.RoundToInt(110f * _s.blastStrength * Mathf.Lerp(0.5f, 1f, I));
                for (int i = 0; i < n; i++)
                {
                    if (jets) EmitSource(em, st, I, sizeBase, speedMul, life, 1.3f);
                    else if (stock) EmitStock(em, st, I, sizeBase, life);
                    else if (line) EmitStream(em, st, I, sizeBase, speedMul, life, 1.3f);
                    else EmitBulge(em, st, I, sizeBase, speedMul, life);
                }
            }
            if (k < 0.01f) return;

            // the trench exits: long, thrown banks of steam
            if (_s.trenchJets && (jets || line))
            {
                st.AccumJet += 260f * k * dt;
                while (st.AccumJet >= 1f)
                {
                    st.AccumJet -= 1f;
                    if (jets) EmitSource(em, st, I, sizeBase, speedMul, life, 1f);
                    else EmitStream(em, st, I, sizeBase, speedMul, life, 1f);
                }
            }

            // a low bank lying on the exit bowl
            if (exits && _s.trenchJets)
            {
                st.AccumMist += 70f * k * dt;
                while (st.AccumMist >= 1f)
                {
                    st.AccumMist -= 1f;
                    EmitMist(em, st, I, sizeBase, life);
                }
            }

            // more cloud wherever the game's own pad steam is
            if (stock)
            {
                st.AccumStock += 520f * k * dt;
                while (st.AccumStock >= 1f)
                {
                    st.AccumStock -= 1f;
                    EmitStock(em, st, I, sizeBase, life);
                }
            }

            // a smaller billow under and around the rocket
            if (bulge)
            {
                st.AccumRing += 14f * k * dt;
                while (st.AccumRing >= 1f)
                {
                    st.AccumRing -= 1f;
                    EmitBulge(em, st, I, sizeBase, speedMul, life);
                }
            }
        }

        // ------------------------------------------------------------------------------------------------ puff cloud (VGFX model)

        PadCloud NewCloud(State st)
        {
            try
            {
                Vector3 hint = Vector3.ProjectOnPlane(st.Anchor.TransformDirection(Vector3.forward), st.Up);
                var cl = new PadCloud(st.Anchor, st.Ground, st.Up, hint, _mat, _s.cloudCapacity);
                cl.Settings = _s;
                if (_s.volumetric && PadVolume.Ready) cl.Volume = new PadVolume(_s.cloudCapacity);
                cl.GroundProbe = delegate (Vector3 from, float range) { return ResolveGround(st, cl, from, range); };
                st.CloudStart = Time.time;
                _clouds.Add(cl);
                SteamLog.Info("puff cloud started at " + st.Ground + " (outlets remembered: " + st.Young.Count + ", all stock samples: " + st.Mem.Count + ")");
                return cl;
            }
            catch (Exception e)
            {
                SteamLog.Info("puff cloud could not start, using the particle emitter instead: " + e.Message);
                _s.cloudModel = false;
                return null;
            }
        }

        bool IsVesselCached(Transform t)
        {
            bool v;
            if (_vesselCache.TryGetValue(t, out v)) return v;
            if (_vesselCache.Count > 3000) _vesselCache.Clear();
            v = IsVessel(t);
            _vesselCache[t] = v;
            return v;
        }

        /// <summary>
        /// The low edge of the game's own steam, per distance from the pad centre: the steam starts on the trench floor and rolls out
        /// across the bowls onto the grass, so its lower edge follows the real floor even where the colliders above it do not.
        /// </summary>
        void UpdateFloor(State st, PadCloud cl)
        {
            if (st.Anchor == null) return;
            Vector3 up = cl.Up, org = cl.Origin;
            for (int b = 0; b < State.FloorBins; b++) { if (st.FloorTmp[b] == null) st.FloorTmp[b] = new List<float>(); else st.FloorTmp[b].Clear(); }
            for (int i = 0; i < st.Mem.Count; i++)
            {
                Vector3 pos = st.Anchor.TransformPoint(st.Mem[i].LocalPos) - org;
                float d = Vector3.ProjectOnPlane(pos, up).magnitude;
                int b = (int)(d / 10f);
                if (b >= 0 && b < State.FloorBins) st.FloorTmp[b].Add(Vector3.Dot(pos, up));
            }
            for (int b = 0; b < State.FloorBins; b++)
            {
                var l = st.FloorTmp[b];
                if (l.Count < 4) { st.FloorOk[b] = false; continue; }
                l.Sort();
                st.Floor[b] = l[(int)(0.1f * (l.Count - 1))];
                st.FloorOk[b] = true;
            }
        }

        bool FloorAt(State st, Vector3 org, Vector3 up, Vector3 world, out float h)
        {
            h = 0f;
            float d = Vector3.ProjectOnPlane(world - org, up).magnitude;
            float f = d / 10f - 0.5f;                      // bin centres
            int b0 = Mathf.Clamp(f < 0f ? 0 : (int)f, 0, State.FloorBins - 1);
            int b1 = Mathf.Min(b0 + 1, State.FloorBins - 1);
            float t = Mathf.Clamp01(f - b0);
            bool a = st.FloorOk[b0], c = st.FloorOk[b1];
            if (a && c) { h = Mathf.Lerp(st.Floor[b0], st.Floor[b1], t); return true; }
            if (a) { h = st.Floor[b0]; return true; }
            if (c) { h = st.Floor[b1]; return true; }
            for (int k = 1; k <= 2; k++)
            {
                int lo = b0 - k, hi = b1 + k;
                if (lo >= 0 && st.FloorOk[lo]) { h = st.Floor[lo]; return true; }
                if (hi < State.FloorBins && st.FloorOk[hi]) { h = st.Floor[hi]; return true; }
            }
            return false;
        }

        /// <summary>
        /// The ground under a point. The pad has collision lids over the trench, so the first hit from above is the deck, not the
        /// floor: take the lowest thing the ray passes through (not a rocket, not absurdly deep) and never go more than a couple
        /// of metres under the low edge of the game's own steam.
        /// </summary>
        Vector3? ResolveGround(State st, PadCloud cl, Vector3 from, float range)
        {
            // Everything is measured from the cloud's own origin (the pad ground, fixed in the pad's frame when the cloud started),
            // never from the ground under the engines: that one follows whatever is below a climbing rocket (tower, arm, stage).
            Vector3 up = cl.Up, org = cl.Origin;
            int n = Physics.RaycastNonAlloc(from, -up, _rc, range, ~0, QueryTriggerInteraction.Ignore);
            bool any = false; float low = 0f;
            for (int i = 0; i < n; i++)
            {
                var h = _rc[i];
                if (h.collider == null) continue;
                float gh = Vector3.Dot(h.point - org, up);
                if (gh < PadCloud.GroundMin || gh > PadCloud.GroundMax) continue;   // not the pad floor, the terrain or the pit: a rocket, tower or debris
                if (any && gh >= low) continue;
                if (IsVesselCached(h.collider.transform)) continue;
                low = gh; any = true;
            }
            float fl;
            bool hasFloor = FloorAt(st, org, up, from, out fl);
            if (hasFloor && (!any || low < fl - 2f)) { low = Mathf.Clamp(fl - 2f, PadCloud.GroundMin, PadCloud.GroundMax); any = true; }
            if (!any) return null;
            float cur = Vector3.Dot(from - org, up);
            return from + up * (low - cur);
        }

        /// <summary>Once per launch: what the ground looks like along the trench, so a wrong placement can be fixed from the log.</summary>
        void DumpGround(State st, PadCloud cl)
        {
            try
            {
                Vector3 up = cl.Up, org = cl.Origin;
                Vector3 axis = Vector3.zero, first = Vector3.zero; bool hasFirst = false;
                for (int i = 0; i < st.Young.Count; i++)
                {
                    Vector3 v = Vector3.ProjectOnPlane(st.Anchor.TransformDirection(st.Young[i].LocalVel), up);
                    if (v.sqrMagnitude < 1f) continue;
                    v.Normalize();
                    if (!hasFirst) { first = v; hasFirst = true; }
                    axis += Vector3.Dot(v, first) < 0f ? -v : v;
                }
                if (axis.sqrMagnitude < 0.01f) { SteamLog.Info("ground profile: no trench direction found"); return; }
                axis.Normalize();
                var sb = new System.Text.StringBuilder();
                for (int b = 0; b < State.FloorBins; b++) sb.Append(st.FloorOk[b] ? st.Floor[b].ToString("F1") : "-").Append(' ');
                SteamLog.Info("ground profile: trench axis " + axis + "; stock steam low edge per 10 m (m rel. pad ground): " + sb);
                float[] ds = { 0f, 10f, 20f, 30f, 45f, 60f, 80f, 100f, 130f };
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    for (int k = 0; k < ds.Length; k++)
                    {
                        Vector3 at = org + axis * (sgn * ds[k]);
                        int n = Physics.RaycastNonAlloc(at + up * 25f, -up, _rc, 80f, ~0, QueryTriggerInteraction.Ignore);
                        var line = new System.Text.StringBuilder();
                        for (int i = 0; i < n && i < 8; i++)
                        {
                            if (_rc[i].collider == null) continue;
                            line.Append(_rc[i].collider.transform.name).Append('@').Append(Vector3.Dot(_rc[i].point - org, up).ToString("F1")).Append("  ");
                        }
                        SteamLog.Info("  ground " + (sgn * ds[k]).ToString("F0") + " m: " + line);
                    }
                }
            }
            catch (Exception e) { SteamLog.Info("ground profile failed: " + e.Message); }
        }

        /// <summary>The first solid thing below a point that is not a rocket: the terrain or the pad under a puff.</summary>
        Vector3? ProbeGround(Vector3 from, Vector3 up, float range)
        {
            int n = Physics.RaycastNonAlloc(from, -up, _rc, range, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; Vector3 pt = from; bool any = false;
            for (int i = 0; i < n; i++)
            {
                var h = _rc[i];
                if (h.collider == null || h.distance >= best) continue;
                if (IsVesselCached(h.collider.transform)) continue;
                best = h.distance; pt = h.point; any = true;
            }
            return any ? (Vector3?)pt : null;
        }

        /// <summary>
        /// Feeds and steps the puff cloud for one launch site. While the engines burn on the pad, puffs are born at the trench
        /// outlets (the places the game's own steam appears) and at the foot of the rocket; when the rocket leaves, the feed
        /// stops and the cloud lingers as a low bank that thins out (VGFX "fed" / FadeTau behaviour).
        /// </summary>
        void StepCloud(State st, float dt)
        {
            // height above the pad itself (the frozen cloud origin once there is one), not above whatever is under the engines
            Vector3 org = st.Cloud != null ? st.Cloud.Origin : st.Ground;
            Vector3 oup = st.Cloud != null ? st.Cloud.Up : st.Up;
            float altPad = Vector3.Dot(st.Center - org, oup);
            bool onPad = !(st.LeftPad || st.AwayFromPad) && altPad < 28f;
            float I = Mathf.Clamp01(st.Smoothed / _s.referenceThrustKN);
            float heightFactor = 1f - Smooth(0.25f * _s.maxHeight, 0.6f * _s.maxHeight, Mathf.Max(st.Height, altPad));
            float airFactor = Mathf.Clamp01((st.Pressure - _s.minPressureAtm) / 0.25f);
            float k = onPad ? Mathf.Pow(I, 0.7f) * heightFactor * airFactor * _s.density : 0f;
            bool fed = k >= 0.05f;
            if (st.PendingBlast && (!onPad || st.Height > 0.3f * _s.maxHeight || altPad > 0.3f * _s.maxHeight)) st.PendingBlast = false;

            if (st.Cloud == null || st.Cloud.Dead || st.Cloud.Retired)
            {
                st.Cloud = null;
                if (!fed || st.Anchor == null) { st.PendingBlast = false; return; }
                st.Cloud = NewCloud(st);
                if (st.Cloud == null) return;
            }
            var cl = st.Cloud;
            if (Time.time >= st.NextFloor && onPad) { st.NextFloor = Time.time + 1f; UpdateFloor(st, cl); }   // learn the floor only from the pad's own steam
            if (!st.GroundDumped && Time.time - st.CloudStart > 1.5f) { st.GroundDumped = true; DumpGround(st, cl); }
            cl.Flame = st.Center;
            cl.FlameI = fed ? Mathf.Clamp01(0.35f + 0.65f * I) * heightFactor : 0f;

            if (fed)
            {
                float speed = Mathf.Lerp(16f, 30f, I) * _s.spreadSpeed;
                float reach = _s.cloudReach * Mathf.Lerp(0.7f, 1f, I);
                float rmax = Mathf.Lerp(18f, 28f, I) * _s.size * _s.cloudRadius;
                float dens = Mathf.Lerp(0.72f, 0.97f, I);
                float r0 = Mathf.Lerp(5f, 9f, I) * _s.size;
                float life = _s.lifetimeSeconds;
                if (st.PendingBlast)
                {
                    st.PendingBlast = false;
                    int n = Mathf.RoundToInt(40f * _s.blastStrength);
                    for (int i = 0; i < n; i++) SpawnOutlet(cl, st, speed, reach, r0, rmax, dens, life);
                }
                st.AccumCloud += 28f * k * dt;
                while (st.AccumCloud >= 1f) { st.AccumCloud -= 1f; SpawnOutlet(cl, st, speed, reach, r0, rmax, dens, life); }
                st.AccumBase += 2f * k * dt;
                while (st.AccumBase >= 1f) { st.AccumBase -= 1f; SpawnBase(cl, st, I, dens, life); }
            }
            cl.Step(dt, fed, _s.cloudFadeSeconds, 0f, 0f, 1f);
            cl.StepStamp = Time.frameCount;
        }

        /// <summary>One puff out of a trench outlet: where a young stock steam particle was, going the way it went.</summary>
        void SpawnOutlet(PadCloud cl, State st, float speed, float reachTotal, float r0, float rmax, float dens, float life)
        {
            if (st.Anchor == null) return;
            List<MemEntry> src = st.Young.Count >= 8 ? st.Young : st.Mem;
            if (src.Count == 0) return;
            var m = src[UnityEngine.Random.Range(0, src.Count)];
            Vector3 up = cl.Up;
            Vector3 pos = st.Anchor.TransformPoint(m.LocalPos);
            Vector3 vel = st.Anchor.TransformDirection(m.LocalVel);
            Vector3 org = cl.Origin;
            Vector3 hz = Vector3.ProjectOnPlane(pos - org, up);
            Vector3 dir = Vector3.ProjectOnPlane(vel, up);
            if (dir.sqrMagnitude < 1f) dir = hz;
            if (dir.sqrMagnitude < 0.01f) dir = RandomHorizontal(up);
            dir.Normalize();
            if (hz.magnitude > 6f && Vector3.Dot(dir, hz) < 0f) dir = hz.normalized;   // always outward
            // Where along the trench path. The pad's trench is a pit with its floor about 18 m under the deck, about 60 m long from the
            // mount to the exit ramp, then grass. The steam fills the pit and pours out over the ramp, so: a third of the puffs
            // start in the pit and the rest at the exit and just beyond it, which is where the big banks come from.
            Vector3 lateral = Vector3.Cross(up, dir);
            float d, r0n = r0, rmaxn = rmax;
            if (UnityEngine.Random.value < 0.35f)
            {
                d = UnityEngine.Random.Range(12f, 62f);
                speed *= Mathf.Lerp(1f, 0.7f, (d - 12f) / 50f);
            }
            else
            {
                d = UnityEngine.Random.Range(55f, 100f);
                speed *= 0.8f;
                r0n *= 1.3f; rmaxn *= 1.25f;
            }
            Vector3 at = org + dir * d + lateral * UnityEngine.Random.Range(-12f, 12f);
            float reach = Mathf.Max(30f, reachTotal - d);
            Vector3? g = ResolveGround(st, cl, at + up * 25f, 80f);
            Vector3 gp = g.HasValue ? g.Value : at - up * 2.5f;
            cl.Spawn(gp, dir, speed, r0n, reach, rmaxn, dens, life, cl.ToFrame(gp).y);
        }

        /// <summary>A smaller puff at the foot of the rocket, thrown in all directions and braked quickly (VGFX "CenterFeed").</summary>
        void SpawnBase(PadCloud cl, State st, float I, float dens, float life)
        {
            Vector3 up = cl.Up;
            Vector3 dir = RandomHorizontal(up);
            Vector3 at = cl.Origin + dir * UnityEngine.Random.Range(2f, 10f);
            Vector3? g = ResolveGround(st, cl, at + up * 25f, 80f);
            Vector3 gp = g.HasValue ? g.Value : at - up * 2.5f;
            float speed = UnityEngine.Random.Range(6f, 16f) * _s.spreadSpeed;
            cl.Spawn(gp, dir, speed, 5f * _s.size, 38f, Mathf.Lerp(9f, 15f, I) * _s.size * _s.cloudRadius, dens * 0.9f, life, cl.ToFrame(gp).y);
        }

        /// <summary>Steps clouds whose launch site is gone (they only fade), draws every cloud, and drops finished ones.</summary>
        void UpdateClouds(float dt)
        {
            if (_clouds.Count == 0) return;
            var look = new PadCloud.Look { Day = _tone, Brightness = _s.brightness, DayK = _dayK, SunDir = _sunDir, SunElev = _sunElev, Size = 1f };
            for (int i = _clouds.Count - 1; i >= 0; i--)
            {
                var cl = _clouds[i];
                if (cl.Dead) { cl.Retired = true; cl.Destroy(); _clouds.RemoveAt(i); continue; }
                if (cl.StepStamp != Time.frameCount) cl.Step(dt, false, _s.cloudFadeSeconds, 0f, 0f, 1f);
                look.FlameAt = cl.Flame; look.FlameI = cl.FlameI;
                cl.Draw(ref look);
                if (cl.Alive == 0 && cl.TimeSinceCut > 2f) { cl.Retired = true; cl.Destroy(); _clouds.RemoveAt(i); }
            }
        }

        /// <summary>One puff from whichever exit source is available (the exit bowl and the portal share the work).</summary>
        void EmitSource(SteamEmitter em, State st, float I, float sizeBase, float speedMul, float life, float boost)
        {
            bool haveExit = st.Exits.Count > 0, haveJet = st.Jets.Count > 0;
            if (haveExit && (!haveJet || UnityEngine.Random.value < 0.5f)) EmitExit(em, st, I, sizeBase, speedMul, life, boost);
            else EmitJet(em, st, I, sizeBase, speedMul, life, boost);
        }

        /// <summary>Slow, low puffs spread over the exit bowl so the steam lies on the ground and rolls instead of just being thrown.</summary>
        void EmitMist(SteamEmitter em, State st, float I, float sizeBase, float life)
        {
            var ex = PickExit(st);
            Vector3 p0 = ExitPos(st, ex), dir = ExitDir(st, ex);
            Vector3 lateral = Vector3.Cross(st.Up, dir);
            float along = UnityEngine.Random.Range(0f, Mathf.Max(20f, ex.Run * 0.7f));
            float width = (8f + 0.18f * along) * Mathf.Lerp(0.7f, 1.2f, I);
            float sz = sizeBase * UnityEngine.Random.Range(0.9f, 1.5f);
            Vector3 pos = p0 + dir * along + lateral * UnityEngine.Random.Range(-1f, 1f) * width + st.Up * (sz * 0.3f + UnityEngine.Random.Range(0f, 3f));
            Vector3 vel = dir * UnityEngine.Random.Range(2f, 9f) * _s.spreadSpeed + lateral * UnityEngine.Random.Range(-2f, 2f) + st.Up * UnityEngine.Random.Range(0.3f, 1.8f);
            Puff(em, st, pos, vel, sz, life * UnityEngine.Random.Range(0.5f, 0.9f), I, 0.6f, p0);
        }

        /// <summary>One puff born where a remembered stock steam particle was, moving the way it moved.</summary>
        void EmitStock(SteamEmitter em, State st, float I, float sizeBase, float life)
        {
            if (st.Anchor == null || st.Mem.Count == 0) return;
            var m = st.Mem[UnityEngine.Random.Range(0, st.Mem.Count)];
            Vector3 pos = st.Anchor.TransformPoint(m.LocalPos);
            Vector3 vel = st.Anchor.TransformDirection(m.LocalVel) * 0.7f;
            // stretch the bank a little past where the stock steam reached, and let it stand taller the further out it is
            Vector3 off = pos - st.Ground;
            float upc = Vector3.Dot(off, st.Up);
            Vector3 hzv = Vector3.ProjectOnPlane(off, st.Up);
            float hd = hzv.magnitude;
            pos = st.Ground + hzv * 1.3f + st.Up * (upc + UnityEngine.Random.value * (3f + 0.2f * hd) * Mathf.Lerp(0.7f, 1.2f, I));
            float far01 = Mathf.Clamp01(hd / 120f);
            Vector3 hv = Vector3.ProjectOnPlane(vel, st.Up);
            float hs = hv.magnitude;
            if (hs > 0.5f) vel += hv / hs * Mathf.Lerp(3f, 9f, I) * _s.spreadSpeed;     // keep it rolling outward
            float sp = vel.magnitude;
            if (sp > 55f) vel *= 55f / sp;
            // a low bank, not a rising column: most of the upward drift goes
            float upv = Vector3.Dot(vel, st.Up);
            vel -= st.Up * (upv * 0.7f);
            vel += Vector3.ProjectOnPlane(UnityEngine.Random.onUnitSphere, st.Up) * 1.5f;
            pos += UnityEngine.Random.insideUnitSphere * (2.5f + 3f * I);
            float sz = Mathf.Clamp(m.Size * 1.3f, 12f, 34f) * Mathf.Lerp(0.8f, 1.15f, I) * Mathf.Lerp(0.9f, 1.5f, far01) * _s.size * UnityEngine.Random.Range(0.8f, 1.3f);
            Puff(em, st, pos, vel, sz, life * UnityEngine.Random.Range(0.6f, 1f), I, 0.62f);
        }

        void EmitBulge(SteamEmitter em, State st, float I, float sizeBase, float speedMul, float life)
        {
            Vector3 dir = SpreadDir(st);
            Vector3 pos = st.Ground + dir * UnityEngine.Random.Range(1f, 9f) + st.Up * (sizeBase * 0.3f);
            Vector3 vel = dir * Mathf.Lerp(6f, 30f, I) * speedMul * UnityEngine.Random.Range(0.4f, 1.1f)
                          + st.Up * UnityEngine.Random.Range(0.5f, 3f);
            Puff(em, st, pos, vel, sizeBase * UnityEngine.Random.Range(0.8f, 1.3f), life * UnityEngine.Random.Range(0.5f, 0.85f), I, 0.55f);
        }

        /// <summary>One puff thrown out of a trench exit Redux traced (or along an open ground flow).</summary>
        void EmitJet(SteamEmitter em, State st, float I, float sizeBase, float speedMul, float life, float boost)
        {
            var j = PickJet(st);
            Vector3 pos, dir, vel;
            float sz = sizeBase * UnityEngine.Random.Range(0.9f, 1.5f);
            if (j.Covered)
            {
                dir = j.Dir;
                Vector3 lateral = Vector3.Cross(st.Up, dir);
                pos = j.Exit + dir * UnityEngine.Random.Range(0f, 5f) + lateral * UnityEngine.Random.Range(-1f, 1f) * (3f + 5f * I) * _s.size
                      + st.Up * (sz * 0.3f + UnityEngine.Random.Range(0f, 5f));
                vel = (dir + lateral * UnityEngine.Random.Range(-0.22f, 0.22f)).normalized * Mathf.Lerp(22f, 65f, I) * speedMul * UnityEngine.Random.Range(0.5f, 1.1f) * boost
                      + st.Up * UnityEngine.Random.Range(0.5f, 3.5f);
            }
            else
            {
                Vector3 tan;
                float d = UnityEngine.Random.Range(0.08f, 1f) * j.Len;
                Vector3 p = FlowGeo.PointAt(j.P, j.N, d, out tan);
                dir = Vector3.ProjectOnPlane(tan, st.Up);
                dir = dir.sqrMagnitude < 0.01f ? j.Dir : dir.normalized;
                Vector3 lateral = Vector3.Cross(st.Up, dir);
                pos = p + lateral * UnityEngine.Random.Range(-1f, 1f) * (3f + 4f * I) * _s.size + st.Up * (sz * 0.3f);
                vel = (dir + lateral * UnityEngine.Random.Range(-0.25f, 0.25f)).normalized * Mathf.Lerp(10f, 50f, I) * speedMul * UnityEngine.Random.Range(0.4f, 1f) * boost
                      + st.Up * UnityEngine.Random.Range(0.5f, 3f);
            }
            Puff(em, st, pos, vel, sz, life * UnityEngine.Random.Range(0.6f, 1f), I, 0.62f);
        }

        /// <summary>One puff out of the trench exit on the guessed trench line; sits on the ground and rolls outward.</summary>
        void EmitStream(SteamEmitter em, State st, float I, float sizeBase, float speedMul, float life, float boost)
        {
            float wp = st.ExitPos, wn = st.ExitNeg;
            if (wp <= 0f && wn <= 0f) return;
            int side = wn <= 0f ? 1 : (wp <= 0f ? -1 : (UnityEngine.Random.value < 0.5f ? 1 : -1));
            float reach = side > 0 ? wp : wn;
            Vector3 dir = st.Axis * side;
            Vector3 lateral = Vector3.Cross(st.Up, dir);
            float d0 = reach * UnityEngine.Random.Range(0.85f, 1.05f) + UnityEngine.Random.Range(0f, 6f);
            float sz = sizeBase * UnityEngine.Random.Range(0.9f, 1.5f);
            float lat = UnityEngine.Random.Range(-1f, 1f) * (3f + 5f * I) * _s.size;
            float gh = HeightAlong(st, side, d0);
            Vector3 pos = st.Ground + dir * d0 + lateral * lat + st.Up * (gh + sz * 0.3f);
            float speed = Mathf.Lerp(30f, 95f, I) * speedMul * UnityEngine.Random.Range(0.5f, 1.1f) * boost;
            Vector3 vel = dir * speed + lateral * UnityEngine.Random.Range(-3f, 3f) + st.Up * UnityEngine.Random.Range(1f, 5f);
            Puff(em, st, pos, vel, sz, life * UnityEngine.Random.Range(0.6f, 1f), I, 0.62f);
        }

        float HeightAlong(State st, int side, float dist)
        {
            float[] prof = side > 0 ? st.ProfPos : st.ProfNeg;
            if (prof == null) return 0f;
            float f = Mathf.Clamp(dist / ProfileStep, 0f, prof.Length - 1.001f);
            int i = (int)f;
            return Mathf.Lerp(prof[i], prof[i + 1], f - i);
        }

        /// <summary>Marker puffs along the trench line (red one way, blue the other) so the heading can be matched by eye.</summary>
        void DebugAxis(State st, float dt)
        {
            st.AccumDbg += dt;
            if (st.AccumDbg < 0.2f) return;
            st.AccumDbg = 0f;
            var em = EmitterFor(st.Root);
            for (int side = -1; side <= 1; side += 2)
            {
                Color32 col = side > 0 ? new Color32(255, 40, 40, 255) : new Color32(40, 90, 255, 255);
                for (int i = 1; i <= 12; i++)
                {
                    float d = i * 12f;
                    Vector3 pos = st.Ground + st.Axis * (side * d) + st.Up * (HeightAlong(st, side, d) + 2f);
                    em.Emit(pos, Vector3.zero, 5f, 0.5f, col, 0f);
                }
                float reach = side > 0 ? st.ExitPos : st.ExitNeg;
                if (reach > 0f)   // a tall white column where the clouds will come out
                    for (int h = 0; h < 8; h++)
                        em.Emit(st.Ground + st.Axis * (side * reach) + st.Up * (HeightAlong(st, side, reach) + h * 4f), Vector3.zero, 6f, 0.5f, new Color32(255, 255, 255, 255), 0f);
            }
            // flows read from Redux, when there are any: yellow
            for (int i = 0; i < st.Jets.Count; i++)
            {
                var j = st.Jets[i];
                Vector3 at = j.Covered ? j.Exit : j.P[0];
                for (int h = 0; h < 8; h++)
                    em.Emit(at + st.Up * (h * 4f), Vector3.zero, 6f, 0.5f, new Color32(255, 230, 40, 255), 0f);
            }
        }

        Jet PickJet(State st)
        {
            float total = 0f;
            for (int i = 0; i < st.Jets.Count; i++) total += st.Jets[i].W;
            float r = UnityEngine.Random.value * total;
            for (int i = 0; i < st.Jets.Count; i++)
            {
                r -= st.Jets[i].W;
                if (r <= 0f) return st.Jets[i];
            }
            return st.Jets[st.Jets.Count - 1];
        }

        /// <summary>Horizontal direction for cloud that starts under the engines: mostly along the trench, some scatter.</summary>
        Vector3 SpreadDir(State st)
        {
            if (st.Exits.Count > 0 && UnityEngine.Random.value < 0.7f)
                return (ExitDir(st, PickExit(st)) + RandomHorizontal(st.Up) * 0.4f).normalized;
            if (st.Jets.Count > 0 && UnityEngine.Random.value < 0.7f)
                return (PickJet(st).Dir + RandomHorizontal(st.Up) * 0.4f).normalized;
            if (st.Jets.Count == 0 && st.HasAxis && st.NoFlowLogged && UnityEngine.Random.value < 0.6f)
            {
                int side = st.ExitNeg <= 0f ? 1 : (st.ExitPos <= 0f ? -1 : (UnityEngine.Random.value < 0.5f ? 1 : -1));
                return (st.Axis * side + RandomHorizontal(st.Up) * 0.4f).normalized;
            }
            return RandomHorizontal(st.Up);
        }

        /// <summary>Emits one puff; about a quarter are smaller wisps layered over the big ones, which reads as depth.</summary>
        void Puff(SteamEmitter em, State st, Vector3 pos, Vector3 vel, float size, float life, float I, float alpha)
        {
            Puff(em, st, pos, vel, size, life, I, alpha, st.Center);
        }

        void Puff(SteamEmitter em, State st, Vector3 pos, Vector3 vel, float size, float life, float I, float alpha, Vector3 glowAt)
        {
            if (UnityEngine.Random.value < 0.25f)
            {
                size *= UnityEngine.Random.Range(0.4f, 0.6f);
                life *= 0.7f;
                vel *= 1.1f;
            }
            em.Emit(pos, vel, size, life, Tint(pos, st, I, alpha, glowAt), UnityEngine.Random.Range(-10f, 10f));
        }

        /// <summary>Daylight tone, warmed near the flame; at night the glow is most of what you see.</summary>
        Color32 Tint(Vector3 pos, State st, float intensity, float alpha, Vector3 glowAt)
        {
            float bv = _s.brightness * UnityEngine.Random.Range(0.84f, 1.06f);
            Color baseCol = new Color(_tone.r * 0.90f * bv, _tone.g * 0.93f * bv, _tone.b * 0.99f * bv, 1f);   // cool grey-white, like the KSP1 clouds
            // lit orange by the flame, and by the exhaust glowing out of the trench exit
            float d = Mathf.Min(Vector3.Distance(pos, st.Center), Vector3.Distance(pos, glowAt) * 1.3f);
            float glow = intensity * Mathf.Exp(-d / 48f) * (1f - 0.4f * _dayK);
            Color warm = new Color(1f, 0.62f, 0.30f) * (0.65f + 0.35f * intensity);
            Color c = Color.Lerp(baseCol, warm, Mathf.Clamp01(glow * 1.1f));
            return new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), ToByte(alpha));
        }

        static byte ToByte(float v)
        {
            return (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);
        }

        // ------------------------------------------------------------------------------------------------ helpers

        static Vector3 RandomHorizontal(Vector3 up)
        {
            Vector3 v = UnityEngine.Random.onUnitSphere;
            v = Vector3.ProjectOnPlane(v, up);
            return v.sqrMagnitude < 0.0001f ? Vector3.Cross(up, Vector3.right).normalized : v.normalized;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        void DebugDump()
        {
            SteamLog.Info("sources=" + _sources.Length + " padPoints=" + _padPoints.Count + " trenchLights=" + _trench.Count +
                          " states=" + _states.Count + " dayK=" + _dayK.ToString("F2"));
            for (int i = 0; i < _states.Count; i++)
            {
                var s = _states[i];
                SteamLog.Info("  state " + i + ": thrust=" + s.Thrust.ToString("F0") + "kN smoothed=" + s.Smoothed.ToString("F0") +
                              " h=" + s.Height.ToString("F1") + "m p=" + s.Pressure.ToString("F2") + "atm valid=" + s.Valid +
                              " outlets=" + s.Outlets.Count + " jets=" + s.Jets.Count + " axis=" + (s.HasAxis ? s.Axis.ToString() : "none"));
            }
            foreach (var e in _emitters.Values) SteamLog.Info("  particles alive: " + e.Count);
        }

        void OnDestroy()
        {
            try { _stock.Restore(); } catch { }
            foreach (var e in _emitters.Values) e.Destroy();
            _emitters.Clear();
            if (_mat != null) Destroy(_mat);
            if (_atlas != null) Destroy(_atlas);
        }
    }
}
