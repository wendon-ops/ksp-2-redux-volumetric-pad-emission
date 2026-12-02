using System;
using System.Collections;
using System.Reflection;
using System.Text;

namespace VolumetricPadSteam
{
    /// <summary>
    /// Read-only look at Redux's own volumetric smoke renderer, written to the log. Lets a later version hand the mod's
    /// steam to Redux's real ray-marched smoke instead of drawing sprites. Changes nothing.
    /// </summary>
    internal static class ReduxProbe
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        static string Fields(Type t, int max)
        {
            var sb = new StringBuilder();
            int n = 0;
            for (Type c = t; c != null && c != typeof(object) && n < max; c = c.BaseType)
                foreach (var f in c.GetFields(All))
                {
                    if (n++ >= max) break;
                    sb.Append(f.IsStatic ? "static " : "").Append(f.Name).Append(':').Append(f.FieldType.Name).Append(' ');
                }
            return sb.ToString();
        }

        static string Methods(Type t, int max)
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (var m in t.GetMethods(All))
            {
                if (m.IsSpecialName || m.DeclaringType != t) continue;
                if (n++ >= max) break;
                sb.Append(m.IsStatic ? "static " : "").Append(m.ReturnType.Name).Append(' ').Append(m.Name).Append('(');
                var ps = m.GetParameters();
                for (int i = 0; i < ps.Length; i++) sb.Append(i > 0 ? "," : "").Append(ps[i].ParameterType.Name);
                sb.Append(") ");
            }
            return sb.ToString();
        }

        public static void Dump(string label)
        {
            try
            {
                Type rend = GameBridge.FindType("Redux.VFX.Plume.Volumetric.VolumetricPlumeRenderer");
                if (rend == null) { SteamLog.Info("redux probe: renderer type not found"); return; }
                SteamLog.Info("redux probe (" + label + "): renderer");
                foreach (string name in new[] { "Sources", "SmokeEmitters", "Groups", "Trails", "FlowFields", "IdleFlowFields", "SourceGroups" })
                {
                    FieldInfo f = rend.GetField(name, All);
                    if (f == null) { SteamLog.Info("  " + name + ": no such field"); continue; }
                    object v = null;
                    try { v = f.GetValue(null); } catch { }
                    int count = -1;
                    Type elem = null;
                    var coll = v as ICollection;
                    if (coll != null) count = coll.Count;
                    Type ft = f.FieldType;
                    if (ft.IsGenericType) { var ga = ft.GetGenericArguments(); elem = ga[ga.Length - 1]; }
                    SteamLog.Info("  " + name + ": " + ft.Name + " count=" + count + (elem != null ? " element=" + elem.FullName : ""));
                    if (elem != null && _shown.Add(elem))
                        SteamLog.Info("    " + elem.Name + " fields: " + Fields(elem, 40) + "| methods: " + Methods(elem, 30));
                }
                foreach (string name in new[] { "_enabled", "_isWarm", "_preparedQuality", "_trailFrame" })
                {
                    FieldInfo f = rend.GetField(name, All);
                    if (f == null) continue;
                    try { SteamLog.Info("  " + name + " = " + f.GetValue(null)); } catch { }
                }
                if (_shown.Add(rend)) SteamLog.Info("  renderer methods: " + Methods(rend, 60));

                // every smoke-related type in the same assembly, with its shape, once
                if (_shown.Add(typeof(ReduxProbe)))
                {
                    int shown = 0;
                    foreach (var t in rend.Assembly.GetTypes())
                    {
                        string n = t.Name;
                        if (n.IndexOf("Smoke", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("GroundFlow", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (shown++ >= 14) break;
                        SteamLog.Info("  type " + t.FullName + " fields: " + Fields(t, 40) + "| methods: " + Methods(t, 25));
                    }
                }
            }
            catch (Exception e)
            {
                SteamLog.Info("redux probe failed: " + e.GetType().Name + " " + e.Message);
            }
        }

        static readonly System.Collections.Generic.HashSet<object> _shown = new System.Collections.Generic.HashSet<object>();
    }
}
