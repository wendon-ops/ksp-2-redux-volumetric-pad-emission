using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>One path that deflected exhaust takes along the pad, as Redux traced it (Unity world space).</summary>
    internal struct Flow
    {
        public Vector3 A, B, C, D;   // the start, then up to three points after it
        public int Points;           // how many of B, C, D are used (1..3)
        public float Share;          // share of the deflected exhaust that takes this path
        public float Covered;        // metres from the start that run under a roof, such as a flame trench
    }

    /// <summary>Plain geometry over a flow path. No game types, so it can be tested off-line.</summary>
    internal static class FlowGeo
    {
        public static int Polyline(Flow f, Vector3[] pts)
        {
            pts[0] = f.A; pts[1] = f.B; pts[2] = f.C; pts[3] = f.D;
            int n = Mathf.Clamp(f.Points, 1, 3) + 1;
            return n;
        }

        public static float Length(Vector3[] pts, int n)
        {
            float len = 0f;
            for (int i = 1; i < n; i++) len += Vector3.Distance(pts[i - 1], pts[i]);
            return len;
        }

        /// <summary>The point `dist` metres along the path (clamped to its ends) and the unit direction of travel there.</summary>
        public static Vector3 PointAt(Vector3[] pts, int n, float dist, out Vector3 tangent)
        {
            tangent = Vector3.zero;
            Vector3 last = pts[0];
            float walked = 0f;
            for (int i = 1; i < n; i++)
            {
                Vector3 seg = pts[i] - pts[i - 1];
                float sl = seg.magnitude;
                if (sl < 1e-4f) continue;
                tangent = seg / sl;
                if (dist <= walked + sl) return pts[i - 1] + tangent * Mathf.Max(0f, dist - walked);
                walked += sl;
                last = pts[i];
            }
            return last;
        }

        public static bool Valid(Flow f)
        {
            return IsFinite(f.A) && IsFinite(f.B) && IsFinite(f.C) && IsFinite(f.D);
        }

        static bool IsFinite(Vector3 v)
        {
            return !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
                     float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
        }
    }

    /// <summary>
    /// Finds Redux's volumetric smoke trails and reads the ground flows off them. Redux traces where exhaust goes
    /// after it hits the pad (through the flame trench, along the ground); that is where steam belongs.
    /// The smoke trails are found by type, wherever Redux keeps them, because their field names are not documented.
    /// </summary>
    internal sealed class FlowReader
    {
        const BindingFlags AllMembers = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags DeclaredOnly = BindingFlags.DeclaredOnly;

        sealed class RefEq : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
            public int GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
        }

        Type _trailT, _flowT, _rendT;
        MemberInfo _flows, _flowCount;
        MemberInfo _fStart, _fFirst, _fSecond, _fEnd, _fCount, _fShare, _fCovered;
        readonly Dictionary<Type, FieldInfo[]> _fieldCache = new Dictionary<Type, FieldInfo[]>();
        readonly HashSet<object> _seen = new HashSet<object>(new RefEq());

        readonly List<FieldInfo> _holders = new List<FieldInfo>();
        public int HolderCount { get { return _holders.Count; } }

        public bool Ready { get; private set; }
        public string Problem { get; private set; }

        public bool Init()
        {
            _trailT = GameBridge.FindType("Redux.VFX.Plume.Volumetric.VolumetricSmokeTrail");
            _flowT = GameBridge.FindType("Redux.VFX.Plume.Volumetric.GroundFlow");
            _rendT = GameBridge.FindType("Redux.VFX.Plume.Volumetric.VolumetricPlumeRenderer");
            if (_trailT == null || _flowT == null)
            {
                Problem = "VolumetricSmokeTrail/GroundFlow types not found.";
                return false;
            }
            _flows = GameBridge.Member(_trailT, "GroundFlows");
            _flowCount = GameBridge.Member(_trailT, "GroundFlowCount");
            _fStart = GameBridge.Member(_flowT, "Start");
            _fFirst = GameBridge.Member(_flowT, "FirstBend");
            _fSecond = GameBridge.Member(_flowT, "SecondBend");
            _fEnd = GameBridge.Member(_flowT, "End");
            _fCount = GameBridge.Member(_flowT, "PointCount");
            _fShare = GameBridge.Member(_flowT, "Share");
            _fCovered = GameBridge.Member(_flowT, "CoveredDistance");
            if (_flows == null || _flowCount == null || _fStart == null || _fFirst == null || _fSecond == null ||
                _fEnd == null || _fCount == null || _fCovered == null)
            {
                Problem = "GroundFlow members missing - API changed.";
                return false;
            }
            FindHolders();
            Ready = true;
            return true;
        }

        // ------------------------------------------------------------------------------------------- holder discovery

        /// <summary>Finds every field in the Redux assembly that holds a smoke trail (directly, or inside a list / dictionary / array / nested type).</summary>
        void FindHolders()
        {
            _holders.Clear();
            Type[] all;
            try { all = _trailT.Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { all = e.Types; }
            catch { return; }

            var carriers = new HashSet<Type> { _trailT };
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (var t in all)
                {
                    if (t == null || carriers.Contains(t)) continue;
                    FieldInfo[] fs;
                    try { fs = t.GetFields(AllMembers | DeclaredOnly); } catch { continue; }
                    foreach (var f in fs)
                        if (Refers(f.FieldType, carriers)) { carriers.Add(t); break; }
                }
            }
            foreach (var t in all)
            {
                if (t == null || t == _trailT) continue;
                FieldInfo[] fs;
                try { fs = t.GetFields(AllMembers | DeclaredOnly); } catch { continue; }
                foreach (var f in fs)
                    if (Refers(f.FieldType, carriers) && _holders.Count < 64) _holders.Add(f);
            }
        }

        static bool Refers(Type ft, HashSet<Type> carriers)
        {
            if (ft == null) return false;
            if (carriers.Contains(ft)) return true;
            if (ft.HasElementType) return Refers(ft.GetElementType(), carriers);
            if (ft.IsGenericType)
                foreach (var a in ft.GetGenericArguments()) if (Refers(a, carriers)) return true;
            return false;
        }

        public string HolderSummary()
        {
            var sb = new StringBuilder();
            sb.Append(_holders.Count).Append(" field(s) can hold a smoke trail:");
            for (int i = 0; i < _holders.Count && i < 16; i++)
            {
                var f = _holders[i];
                sb.Append(' ').Append(f.DeclaringType != null ? f.DeclaringType.Name : "?").Append('.').Append(f.Name)
                  .Append(f.IsStatic ? "(static):" : ":").Append(f.FieldType.Name);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------------------------------- finding trails

        List<Transform> _owners;
        Transform _curOwner;

        void AddTrail(object trail, List<object> trails)
        {
            trails.Add(trail);
            _owners.Add(_curOwner);
        }

        /// <summary>Collects every smoke trail reachable from the engines (and the plume renderer). owners[i] is the engine transform that led to trails[i], or null.</summary>
        public void CollectTrails(Component[] sources, List<object> trails, List<Transform> owners)
        {
            trails.Clear();
            owners.Clear();
            _owners = owners;
            _curOwner = null;
            if (!Ready) return;
            _seen.Clear();

            // 1) the places Redux keeps its trails: static lists, and live components of the holder types
            var seenTypes = new HashSet<Type>();
            for (int i = 0; i < _holders.Count; i++)
            {
                var f = _holders[i];
                var dt = f.DeclaringType;
                if (dt == null) continue;
                try
                {
                    if (f.IsStatic)
                    {
                        object v = SafeGet(f, null);
                        if (v != null) Visit(v, 1, trails);
                    }
                    else if (typeof(UnityEngine.Object).IsAssignableFrom(dt) && seenTypes.Add(dt))
                    {
                        foreach (var o in UnityEngine.Object.FindObjectsByType(dt, FindObjectsSortMode.None))
                            if (o != null) Scan(o, 1, trails);
                    }
                }
                catch { }
            }

            // 2) the engines themselves, in case a trail hangs off one
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] == null) continue;
                _curOwner = sources[i].transform;
                try { Scan(sources[i], 0, trails); } catch { }
            }
            _curOwner = null;
        }

        static object SafeGet(FieldInfo f, object o)
        {
            try { return f.GetValue(o); } catch { return null; }
        }

        FieldInfo[] FieldsOf(Type t)
        {
            FieldInfo[] cached;
            if (_fieldCache.TryGetValue(t, out cached)) return cached;
            var list = new List<FieldInfo>();
            for (var cur = t; cur != null && cur != typeof(object); cur = cur.BaseType)
            {
                string n = cur.FullName ?? "";
                if (n.StartsWith("UnityEngine.", StringComparison.Ordinal) || n.StartsWith("System.", StringComparison.Ordinal)) break;
                list.AddRange(cur.GetFields(AllMembers | DeclaredOnly));
            }
            cached = list.ToArray();
            _fieldCache[t] = cached;
            return cached;
        }

        bool Descend(Type t)
        {
            if (typeof(UnityEngine.Object).IsAssignableFrom(t)) return false;
            return t.Assembly == _trailT.Assembly;
        }

        void Scan(object o, int depth, List<object> trails)
        {
            if (o == null || depth > 5 || !_seen.Add(o)) return;
            if (_trailT.IsInstanceOfType(o)) { AddTrail(o, trails); return; }
            foreach (var f in FieldsOf(o.GetType()))
            {
                if (f.IsStatic) continue;
                object v = SafeGet(f, o);
                if (v != null) Visit(v, depth, trails);
            }
        }

        // Only the plain .NET collections are walked. Unity's native containers (NativeList and friends) throw if enumerated.
        static bool PlainCollection(Type t)
        {
            if (t.IsArray) return true;
            if (!t.IsGenericType) return false;
            Type d = t.GetGenericTypeDefinition();
            return d == typeof(List<>) || d == typeof(Dictionary<,>) || d == typeof(HashSet<>) ||
                   d == typeof(Queue<>) || d == typeof(Stack<>) || d == typeof(LinkedList<>);
        }

        void Visit(object v, int depth, List<object> trails)
        {
            try
            {
                Type t = v.GetType();
                if (t == typeof(string) || t.IsPrimitive || t.IsEnum) return;
                if (_trailT.IsInstanceOfType(v)) { if (_seen.Add(v)) AddTrail(v, trails); return; }

                if (PlainCollection(t))
                {
                    if (t.IsArray)
                    {
                        Type et = t.GetElementType();
                        if (et == null || et.IsPrimitive || et.IsEnum || et == typeof(string)) return;
                        string ens = et.Namespace ?? "";
                        if (ens.StartsWith("UnityEngine", StringComparison.Ordinal) || ens.StartsWith("System", StringComparison.Ordinal)) return;
                    }
                    var dict = v as IDictionary;
                    IEnumerable seq = dict != null ? (IEnumerable)dict.Values : (IEnumerable)v;
                    int n = 0;
                    foreach (object x in seq) { if (++n > 128) break; VisitItem(x, depth, trails); }
                    return;
                }
                if (Descend(t)) Scan(v, depth + 1, trails);
            }
            catch { }
        }

        void VisitItem(object x, int depth, List<object> trails)
        {
            if (x == null) return;
            try
            {
                if (_trailT.IsInstanceOfType(x)) { if (_seen.Add(x)) AddTrail(x, trails); return; }
                if (Descend(x.GetType())) Scan(x, depth + 1, trails);
            }
            catch { }
        }

        // ------------------------------------------------------------------------------------------- reading flows

        /// <summary>Reads the trail's current ground flows. If `space` is given the points are taken as local to it.</summary>
        public int ReadFlows(object trail, List<Flow> into, Transform space)
        {
            if (!Ready || trail == null) return 0;
            int n = (int)GameBridge.ToFloat(GameBridge.Get(_flowCount, trail), 0f);
            object coll = GameBridge.Get(_flows, trail);
            var arr = coll as Array;
            var list = coll as IList;
            int len = arr != null ? arr.Length : (list != null ? list.Count : 0);
            if (len == 0 || n <= 0) return 0;
            n = Math.Min(n, len);
            int added = 0;
            for (int i = 0; i < n; i++)
            {
                object g = arr != null ? arr.GetValue(i) : list[i];
                if (g == null) continue;
                var f = new Flow
                {
                    A = Vec(_fStart, g), B = Vec(_fFirst, g), C = Vec(_fSecond, g), D = Vec(_fEnd, g),
                    Points = (int)GameBridge.ToFloat(GameBridge.Get(_fCount, g), 1f),
                    Share = _fShare != null ? GameBridge.ToFloat(GameBridge.Get(_fShare, g), 1f) : 1f,
                    Covered = GameBridge.ToFloat(GameBridge.Get(_fCovered, g), 0f)
                };
                if (!FlowGeo.Valid(f)) continue;
                if (space != null)
                {
                    f.A = space.TransformPoint(f.A); f.B = space.TransformPoint(f.B);
                    f.C = space.TransformPoint(f.C); f.D = space.TransformPoint(f.D);
                }
                var pts = new Vector3[4];
                int pn = FlowGeo.Polyline(f, pts);
                if (FlowGeo.Length(pts, pn) < 0.5f) continue;
                into.Add(f);
                added++;
            }
            return added;
        }

        static Vector3 Vec(MemberInfo m, object o)
        {
            object v = GameBridge.Get(m, o);
            return v is Vector3 ? (Vector3)v : Vector3.zero;
        }

        // ------------------------------------------------------------------------------------------- diagnostics

        public string Peek(object trail)
        {
            object coll = GameBridge.Get(_flows, trail);
            var arr = coll as Array; var list = coll as IList;
            return "count=" + (int)GameBridge.ToFloat(GameBridge.Get(_flowCount, trail), -1f) +
                   " storage=" + (coll == null ? "null" : coll.GetType().Name) + " len=" + (arr != null ? arr.Length : list != null ? list.Count : -1);
        }

        /// <summary>One-time description of where the smoke trails live, for the log when none could be found.</summary>
        public string Describe(Component source, int trailsFound)
        {
            var sb = new StringBuilder();
            sb.Append("smoke trails found: ").Append(trailsFound).Append(". ").Append(HolderSummary()).Append(" ");
            if (source != null)
            {
                sb.Append("| ").Append(source.GetType().Name).Append(" instance fields: ");
                int n = 0;
                foreach (var f in FieldsOf(source.GetType()))
                {
                    if (f.IsStatic || f.IsLiteral) continue;
                    if (++n > 110) { sb.Append("..."); break; }
                    sb.Append(f.Name).Append(':').Append(f.FieldType.Name).Append(' ');
                }
            }
            if (_rendT != null)
            {
                sb.Append("| renderer non-constant fields: ");
                int n = 0;
                foreach (var f in FieldsOf(_rendT))
                {
                    if (f.IsLiteral || (f.IsStatic && f.IsInitOnly && f.FieldType.IsPrimitive)) continue;
                    if (++n > 90) { sb.Append("..."); break; }
                    sb.Append(f.IsStatic ? "static " : "").Append(f.Name).Append(':').Append(f.FieldType.Name).Append(' ');
                }
            }
            return sb.ToString();
        }
    }
}
