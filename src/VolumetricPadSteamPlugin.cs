using System;
using System.IO;
using System.Reflection;
using SpaceWarp2.API.Mods;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>Entry point Redux loads from swinfo.json ("main_assembly"). Does nothing but start the driver.</summary>
    public class VolumetricPadSteamPlugin : GeneralMod
    {
        GameObject _host;

        public override void OnPreInitialized() { }

        public override void OnInitialized()
        {
            try
            {
                string dir = ModFolder();
                _host = new GameObject("VolumetricPadSteam");
                UnityEngine.Object.DontDestroyOnLoad(_host);
                var driver = _host.AddComponent<SteamDriver>();
                driver.Boot(dir, FeatureEnabled);
            }
            catch (Exception e)
            {
                Debug.Log("[VolumetricPadSteam] failed to start: " + e);
            }
        }

        public override void OnPostInitialized() { }

        // GeneralMod.Enabled says whether the mod's feature is on in the campaign; read it by reflection so a rename can never break loading.
        bool FeatureEnabled()
        {
            try
            {
                var p = typeof(GeneralMod).GetProperty("Enabled", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p == null) return true;
                object v = p.GetValue(this, null);
                return !(v is bool) || (bool)v;
            }
            catch { return true; }
        }

        static string ModFolder()
        {
            try
            {
                string loc = typeof(VolumetricPadSteamPlugin).Assembly.Location;
                if (!string.IsNullOrEmpty(loc)) return Path.GetDirectoryName(loc);
            }
            catch { }
            // Application.dataPath = <game>/KSP2_x64_Data
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "mods", "VolumetricPadSteam"));
        }
    }
}
