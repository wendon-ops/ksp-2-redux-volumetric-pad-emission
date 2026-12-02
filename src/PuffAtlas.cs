using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>Builds the soft cloud-puff texture (a 2x2 atlas of four noisy puffs) and the particle material in code, so the mod needs no asset bundle.</summary>
    internal static class PuffAtlas
    {
        const int Cell = 192;
        const int Size = Cell * 2;
        const int Balls = 22;

        // Light comes from above and slightly to one side; the shading is baked into the puff so a pile of puffs reads as one lit cloud.
        const float Lx = -0.40f, Ly = 0.70f, Lz = 0.59f;

        static readonly float[] Cx = new float[Balls], Cy = new float[Balls], Cr = new float[Balls];

        /// <summary>
        /// Height of a cauliflower billow at (u, v): a smooth union of domed balls (a big one, a ring of medium ones, small ones on
        /// the rim and a few wisps), with the coordinates warped by noise and a little fine noise on top so the lumps are soft and
        /// irregular rather than perfect spheres.
        /// </summary>
        static float Height(float u, float v, float seed)
        {
            float wu = u + (Fbm(u * 1.7f + seed, v * 1.7f + seed * 0.43f, 2) - 0.5f) * 0.34f;
            float wv = v + (Fbm(u * 1.7f + seed * 0.71f + 5f, v * 1.7f + seed * 0.29f + 9f, 2) - 0.5f) * 0.34f;
            float sum = 0f;
            for (int k = 0; k < Balls; k++)
            {
                float dx = wu - Cx[k], dy = wv - Cy[k];
                float q = 1f - (dx * dx + dy * dy) / (Cr[k] * Cr[k]);
                if (q <= 0f) continue;
                float h = Mathf.Sqrt(q) * Cr[k];
                float h2 = h * h; sum += h2 * h2;                       // smooth max via the 4-norm
            }
            float H = Mathf.Sqrt(Mathf.Sqrt(sum));
            return H + (Fbm(u * 6f + seed, v * 6f + seed * 0.7f, 2) - 0.5f) * 0.035f * Mathf.Min(1f, H * 6f);
        }

        public static Texture2D BuildTexture()
        {
            var px = new Color32[Size * Size];
            for (int cell = 0; cell < 4; cell++)
            {
                int ox = (cell % 2) * Cell, oy = (cell / 2) * Cell;
                float seed = 11.7f * (cell + 1);
                int rs = 1234567 + cell * 7919;
                Cx[0] = 0.05f * (Rnd(ref rs) - 0.5f); Cy[0] = 0.05f * (Rnd(ref rs) - 0.5f); Cr[0] = 0.46f + 0.06f * Rnd(ref rs);
                for (int k = 1; k < Balls; k++)
                {
                    float a = (k * 2.399963f) + Rnd(ref rs) * 0.8f;                // golden-angle spread
                    float dist, rad;
                    if (k < 8) { dist = 0.28f + 0.22f * Rnd(ref rs); rad = 0.22f + 0.12f * Rnd(ref rs); }
                    else if (k < 16) { dist = 0.50f + 0.14f * Rnd(ref rs); rad = 0.15f + 0.10f * Rnd(ref rs); }
                    else { dist = 0.62f + 0.14f * Rnd(ref rs); rad = 0.08f + 0.07f * Rnd(ref rs); }
                    Cx[k] = Mathf.Cos(a) * dist; Cy[k] = Mathf.Sin(a) * dist * 0.92f + 0.03f; Cr[k] = rad;
                }
                const float e = 0.02f;
                for (int y = 0; y < Cell; y++)
                {
                    for (int x = 0; x < Cell; x++)
                    {
                        float u = (x + 0.5f) / Cell * 2f - 1f;
                        float v = (y + 0.5f) / Cell * 2f - 1f;
                        float r = Mathf.Sqrt(u * u + v * v);
                        float H = Height(u, v, seed);
                        float alpha = SmoothStep(0.015f, 0.20f, H);                 // soft rim
                        alpha *= 1f - SmoothStep(0.80f, 0.98f, r);                  // keep cell borders clear
                        alpha = Mathf.Clamp01(alpha) * 0.97f;

                        // shading from the height field's slope, lit from above, with ambient occlusion in the low parts
                        float gx = (Height(u + e, v, seed) - Height(u - e, v, seed)) / (2f * e);
                        float gy = (Height(u, v + e, seed) - Height(u, v - e, seed)) / (2f * e);
                        float nx = -gx * 0.75f, ny = -gy * 0.75f, nz = 1f;
                        float inv = 1f / Mathf.Sqrt(nx * nx + ny * ny + nz * nz);
                        float lit = Mathf.Clamp01((nx * Lx + ny * Ly + nz * Lz) * inv);
                        float ao = Mathf.Lerp(0.86f, 1f, SmoothStep(0.05f, 0.40f, H));
                        float shade = (0.72f + 0.36f * lit) * ao;
                        shade *= Mathf.Lerp(0.90f, 1f, v * 0.5f + 0.5f);          // a little darker underneath
                        shade = Mathf.Clamp01(shade);
                        byte g = (byte)Mathf.RoundToInt(shade * 255f);
                        px[(oy + y) * Size + ox + x] = new Color32(g, g, g, (byte)Mathf.RoundToInt(alpha * 255f));
                    }
                }
            }
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true);
            tex.name = "VolumetricPadSteam_Puffs";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        static float Rnd(ref int s)
        {
            unchecked { s = s * 1103515245 + 12345; return ((s >> 8) & 0xFFFF) / 65536f; }
        }

        /// <summary>Picks the first transparent-capable shader the player build still contains.</summary>
        public static Material BuildMaterial(Texture2D tex, string wanted)
        {
            var candidates = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(wanted) && wanted != "auto") candidates.Add(wanted);
            candidates.Add("Universal Render Pipeline/Particles/Unlit"); // soft edges where clouds meet the ground
            candidates.Add("Sprites/Default");                           // always shipped, alpha-blended: the safe default
            candidates.Add("Legacy Shaders/Particles/Alpha Blended");
            candidates.Add("Unlit/Transparent");
            candidates.Add("Particles/Standard Unlit");                  // last: needs extra set-up to be see-through

            var present = new System.Text.StringBuilder();
            foreach (var name in candidates) present.Append(name).Append(Shader.Find(name) != null ? "=yes " : "=no ");
            SteamLog.Info("shaders: " + present);

            foreach (var name in candidates)
            {
                var sh = Shader.Find(name);
                if (sh == null || !sh.isSupported) continue;

                var mat = new Material(sh);
                mat.name = "VolumetricPadSteam_Material";
                mat.mainTexture = tex;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

                bool urp = name.IndexOf("Particles/Unlit", System.StringComparison.Ordinal) >= 0;
                if (urp)
                {
                    // URP particle shader: switch to alpha-blended transparent
                    SetF(mat, "_Surface", 1f);
                    SetF(mat, "_Blend", 0f);
                    SetF(mat, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    SetF(mat, "_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    SetF(mat, "_ZWrite", 0f);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.SetOverrideTag("RenderType", "Transparent");

                    // soft particles: fade where a puff cuts through the ground or the pad
                    if (mat.HasProperty("_SoftParticleFadeParams"))
                    {
                        const float near = 0f, far = 7f;
                        SetF(mat, "_SoftParticlesEnabled", 1f);
                        SetF(mat, "_SoftParticlesNearFadeDistance", near);
                        SetF(mat, "_SoftParticlesFarFadeDistance", far);
                        mat.SetVector("_SoftParticleFadeParams", new Vector4(near, 1f / (far - near), 0f, 0f));
                        mat.EnableKeyword("_SOFTPARTICLES_ON");
                    }
                }
                mat.renderQueue = 3000;
                SteamLog.Info("particle shader: " + name + (urp ? " (soft particles)" : ""));
                return mat;
            }
            return null;
        }

        static void SetF(Material m, string prop, float v)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, v);
        }

        static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        static float Hash(int x, int y)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        static float ValueNoise(float x, float y)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float xf = x - xi, yf = y - yi;
            float sx = xf * xf * (3f - 2f * xf), sy = yf * yf * (3f - 2f * yf);
            float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, sx), Mathf.Lerp(c, d, sx), sy);
        }

        static float Fbm(float x, float y) { return Fbm(x, y, 4); }

        static float Fbm(float x, float y, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += ValueNoise(x, y) * amp;
                norm += amp;
                x *= 2.03f; y *= 2.03f; amp *= 0.5f;
            }
            return sum / norm;
        }
    }
}
