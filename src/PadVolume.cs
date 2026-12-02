using System;
using System.IO;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>
    /// The ray-marched look. Loads padsteam.bundle (the PadSteamVolume URP shader, built in the Unity Editor) from the mod folder and
    /// draws every puff of a cloud as one quad that the shader marches through. Without the bundle nothing here is active and the
    /// cloud falls back to the billboard puffs.
    /// </summary>
    internal sealed class PadVolume
    {
        public static Material Mat;
        public static bool Ready { get { return Mat != null; } }
        public static string Problem = "";
        static bool _tried;

        public static bool Load(string folder)
        {
            if (_tried) return Ready;
            _tried = true;
            try
            {
                string path = Path.Combine(folder, "padsteam.bundle");
                if (!File.Exists(path)) { Problem = "padsteam.bundle is not in the mod folder"; return false; }
                var bundle = AssetBundle.LoadFromFile(path);
                if (bundle == null) { Problem = "padsteam.bundle could not be loaded (built with another Unity version?)"; return false; }
                Shader sh = null;
                var all = bundle.LoadAllAssets<Shader>();
                for (int i = 0; i < all.Length; i++) if (all[i] != null) { sh = all[i]; break; }
                if (sh == null) { Problem = "no shader inside padsteam.bundle"; return false; }
                if (!sh.isSupported) { Problem = "the volume shader is not supported on this GPU / graphics API"; return false; }
                Mat = new Material(sh);
                SteamLog.Info("ray-march shader loaded from padsteam.bundle: " + sh.name);
                return true;
            }
            catch (Exception e)
            {
                Problem = "loading padsteam.bundle failed: " + e.Message;
                Mat = null;
                return false;
            }
        }

        // ------------------------------------------------------------------------------------------------ one cloud's mesh

        readonly int _cap;
        readonly Mesh _mesh;
        readonly Vector3[] _v;
        readonly Vector2[] _c, _rs;
        readonly Color32[] _col;
        readonly Vector3[] _pos;
        readonly float[] _rad, _seed, _key;
        readonly Color32[] _pcol;
        readonly int[] _order;
        int _n, _lastN;

        public PadVolume(int capacity)
        {
            _cap = capacity;
            _v = new Vector3[_cap * 4]; _c = new Vector2[_cap * 4]; _rs = new Vector2[_cap * 4]; _col = new Color32[_cap * 4];
            _pos = new Vector3[_cap]; _rad = new float[_cap]; _seed = new float[_cap]; _key = new float[_cap]; _pcol = new Color32[_cap]; _order = new int[_cap];
            var tri = new int[_cap * 6];
            for (int i = 0; i < _cap; i++)
            {
                int b = i * 4, t = i * 6;
                _c[b] = new Vector2(-1f, -1f); _c[b + 1] = new Vector2(1f, -1f); _c[b + 2] = new Vector2(1f, 1f); _c[b + 3] = new Vector2(-1f, 1f);
                tri[t] = b; tri[t + 1] = b + 2; tri[t + 2] = b + 1; tri[t + 3] = b; tri[t + 4] = b + 3; tri[t + 5] = b + 2;
            }
            _mesh = new Mesh();
            _mesh.name = "VolumetricPadSteam puffs";
            _mesh.MarkDynamic();
            _mesh.vertices = _v; _mesh.uv = _c; _mesh.uv2 = _rs; _mesh.colors32 = _col; _mesh.triangles = tri;
            _mesh.bounds = new Bounds(Vector3.zero, new Vector3(4000f, 4000f, 4000f));
        }

        public void Begin() { _n = 0; }

        public void Add(Vector3 centre, float radius, float seed, Color32 colour)
        {
            if (_n >= _cap) return;
            _pos[_n] = centre; _rad[_n] = radius; _seed[_n] = seed; _pcol[_n] = colour; _n++;
        }

        /// <summary>Sorts far to near, uploads the quads and queues the draw for every camera.</summary>
        public void End(SteamSettings s, Vector3 sunDir, float dayK, float brightness)
        {
            if (Mat == null) return;
            Camera cam = Camera.main;
            for (int i = 0; i < _n; i++) _order[i] = i;
            if (cam != null)
            {
                Vector3 cp = cam.transform.position;
                for (int i = 0; i < _n; i++) _key[i] = -(_pos[i] - cp).sqrMagnitude;      // ascending key = farthest first
                Array.Sort(_key, _order, 0, _n);
            }
            for (int k = 0; k < _n; k++)
            {
                int i = _order[k], b = k * 4;
                for (int j = 0; j < 4; j++)
                {
                    _v[b + j] = _pos[i];
                    _rs[b + j] = new Vector2(_rad[i], _seed[i]);
                    _col[b + j] = _pcol[i];
                }
            }
            for (int k = _n; k < _lastN; k++)
            {
                int b = k * 4;
                for (int j = 0; j < 4; j++) _rs[b + j] = new Vector2(0f, 0f);       // retire quads that are no longer used
            }
            _lastN = _n;
            _mesh.vertices = _v; _mesh.uv2 = _rs; _mesh.colors32 = _col;

            Mat.SetFloat("_Steps", s.volumeSteps);
            Mat.SetFloat("_LightSteps", s.volumeSunSteps);
            Mat.SetFloat("_Erosion", s.volumeErosion);
            Mat.SetFloat("_NoiseScale", s.volumeBillow);
            Mat.SetFloat("_Ext", s.volumeExtinction);
            Mat.SetFloat("_SoftDepth", s.volumeSoftDepth ? 1f : 0f);
            Mat.SetFloat("_Bright", brightness);
            Mat.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
            float sc = 0.30f * dayK;
            Mat.SetColor("_SunColor", new Color(sc, sc * 0.97f, sc * 0.92f, 1f));
            Mat.SetColor("_AmbColor", new Color(0.78f, 0.82f, 0.88f, 1f));
            if (_n > 0) Graphics.DrawMesh(_mesh, Matrix4x4.identity, Mat, 0);
        }

        public void Destroy()
        {
            if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
        }
    }
}
