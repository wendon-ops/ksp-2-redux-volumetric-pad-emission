using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>
    /// Reads Redux's engine and launch-pad objects by reflection. The mod therefore compiles without Redux's game
    /// types, and a renamed member degrades to "no steam" plus a log line instead of a crash.
    /// Names come from the KSP2 Redux API documentation (snapshot 26w44a).
    /// </summary>
    internal sealed class GameBridge
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public Type PlumeSourceType, PadControllerType, TrenchLightType;
        MemberInfo _throttle, _maxThrust, _nozzles, _pressure, _localUp;

        public bool Ready { get; private set; }
        public bool HasPressure { get { return _pressure != null; } }
        public string Problem { get; private set; }

        public bool Init()
        {
            PlumeSourceType = FindType("Redux.VFX.Plume.Volumetric.VolumetricPlumeSource");
            PadControllerType = FindType("KSP.FX.LaunchSystems.LaunchPadController");
            TrenchLightType = FindType("FlameTrenchLight");

            if (PlumeSourceType == null)
            {
                Problem = "VolumetricPlumeSource not found - this Redux build has no volumetric plumes.";
                return false;
            }
            _throttle = Member(PlumeSourceType, "Throttle");
            _maxThrust = Member(PlumeSourceType, "MaximumThrust");
            _nozzles = Member(PlumeSourceType, "Nozzles");
            _pressure = Member(PlumeSourceType, "Pressure");
            _localUp = Member(PlumeSourceType, "LocalUp");
            if (_throttle == null || _maxThrust == null)
            {
                Problem = "VolumetricPlumeSource.Throttle / MaximumThrust missing - API changed.";
                return false;
            }
            Ready = true;
            return true;
        }

        internal static Type FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(fullName, false);
                    if (t != null) return t;
                }
                catch { /* dynamic assemblies can throw */ }
            }
            return null;
        }

        internal static MemberInfo Member(Type t, string name)
        {
            for (var cur = t; cur != null; cur = cur.BaseType)
            {
                MemberInfo m = cur.GetProperty(name, Flags | BindingFlags.DeclaredOnly);
                if (m == null) m = cur.GetField(name, Flags | BindingFlags.DeclaredOnly);
                if (m != null) return m;
            }
            return null;
        }

        internal static object Get(MemberInfo m, object o)
        {
            if (m == null || o == null) return null;
            try
            {
                var p = m as PropertyInfo;
                if (p != null) return p.GetValue(o, null);
                var f = m as FieldInfo;
                if (f != null) return f.GetValue(o);
            }
            catch { }
            return null;
        }

        internal static float ToFloat(object v, float fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToSingle(v); } catch { return fallback; }
        }

        public Component[] FindAll(Type t)
        {
            if (t == null) return new Component[0];
            var found = UnityEngine.Object.FindObjectsByType(t, FindObjectsSortMode.None);
            var list = new Component[found.Length];
            int n = 0;
            for (int i = 0; i < found.Length; i++)
            {
                var c = found[i] as Component;
                if (c != null) list[n++] = c;
            }
            if (n != list.Length) Array.Resize(ref list, n);
            return list;
        }

        // --- engine reads -------------------------------------------------------------------------------------

        public float Throttle(Component c) { return ToFloat(Get(_throttle, c), 0f); }
        public float MaxThrustKN(Component c) { return ToFloat(Get(_maxThrust, c), 0f); }
        public float PressureAtm(Component c) { return HasPressure ? ToFloat(Get(_pressure, c), 1f) : 1f; }

        public Vector3 Up(Component c)
        {
            var v = Get(_localUp, c);
            if (v is Vector3)
            {
                var up = (Vector3)v;
                if (up.sqrMagnitude > 0.25f) return up.normalized;
            }
            return Vector3.up;
        }

        public Vector3 NozzleCenter(Component c)
        {
            var list = Get(_nozzles, c) as IEnumerable;
            if (list != null)
            {
                Vector3 sum = Vector3.zero;
                int n = 0;
                foreach (var item in list)
                {
                    var t = item as Transform;
                    if (t != null) { sum += t.position; n++; }
                }
                if (n > 0) return sum / n;
            }
            return c.transform.position;
        }
    }
}
