using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>
    /// Finds where the flame trench opens out, from the shape of the ground alone.
    ///
    /// Redux does not publish the trench's exits and trench objects only give a rough line, so this looks at the
    /// ground itself: it measures the height of the surface on rings around the engines, works out the level of the
    /// surrounding land, and treats a long unbroken stretch of ground well below that level as the exit bowl.
    /// The exit is where that stretch begins; the steam goes out along it.
    ///
    /// Pure geometry - the caller supplies the height sampler - so it can be tested without the game.
    /// </summary>
    internal static class ExitFinder
    {
        public const int Azimuths = 36;
        public const float Step = 4f;       // metres between samples along a ray
        public const float MaxRadius = 140f;
        public const float MinRadius = 8f;  // skip the rocket itself and the hole under it
        public const float MinRunMetres = 24f;

        public struct Exit
        {
            public Vector3 Offset;   // from the scan centre: horizontal position plus height on the up axis
            public Vector3 Dir;      // horizontal unit vector, the way the steam flows
            public float Run;        // metres of low ground beyond the exit
            public float Dist;       // horizontal distance from the scan centre
        }

        /// <summary>Height (along up, relative to the scan centre) of the top surface at a horizontal offset; false = nothing there.</summary>
        public delegate bool Sampler(Vector3 horizontalOffset, out float height);

        public static List<Exit> Find(Sampler sample, Vector3 up, float minDepth, out string report)
        {
            var result = new List<Exit>();
            var sb = new StringBuilder();
            int n = (int)(MaxRadius / Step);
            var h = new float[Azimuths, n];
            var ok = new bool[Azimuths, n];
            Vector3 e1 = AxisFit.Flatten(Vector3.right, up, Vector3.forward);
            Vector3 e2 = Vector3.Cross(up, e1).normalized;

            var far = new List<float>();
            for (int a = 0; a < Azimuths; a++)
            {
                Vector3 d = AzDir(a, e1, e2);
                for (int i = 0; i < n; i++)
                {
                    float v;
                    if (sample(d * ((i + 1) * Step), out v)) { h[a, i] = v; ok[a, i] = true; if ((i + 1) * Step >= 0.55f * MaxRadius) far.Add(v); }
                }
            }
            if (far.Count < 40)
            {
                report = "exit scan: only " + far.Count + " ground samples in the outer ring - not enough to judge (no colliders there?)";
                return result;
            }
            far.Sort();
            float level = far[far.Count / 2];   // height of the surrounding land
            sb.Append("exit scan: land level " + level.ToString("F1") + " m; runs of ground >= " + minDepth.ToString("F0") + " m below it:");

            var runStart = new int[Azimuths];
            var runEnd = new int[Azimuths];
            var runLen = new float[Azimuths];
            for (int a = 0; a < Azimuths; a++)
            {
                runStart[a] = -1; runEnd[a] = -1;
                int bestS = -1, bestE = -1, curS = -1, lastDeep = -1;
                for (int i = 0; i < n; i++)
                {
                    float r = (i + 1) * Step;
                    bool deep = r >= MinRadius && ok[a, i] && level - h[a, i] >= minDepth;
                    if (deep)
                    {
                        if (curS < 0) curS = i;
                        lastDeep = i;
                    }
                    else if (curS >= 0 && i - lastDeep > 1)
                    {
                        if (lastDeep - curS > bestE - bestS) { bestS = curS; bestE = lastDeep; }
                        curS = -1;
                    }
                }
                if (curS >= 0 && lastDeep - curS > bestE - bestS) { bestS = curS; bestE = lastDeep; }
                if (bestS >= 0)
                {
                    runStart[a] = bestS; runEnd[a] = bestE;
                    runLen[a] = (bestE - bestS + 1) * Step;
                }
                if (a % 3 == 0)
                    sb.Append(" [" + (a * 360 / Azimuths) + "deg:" + (runStart[a] >= 0 ? ((runStart[a] + 1) * Step).ToString("F0") + "-" + ((runEnd[a] + 1) * Step).ToString("F0") + "m" : "none") + "]");
            }

            // best azimuth first, then the best one clearly away from it
            var taken = new bool[Azimuths];
            for (int pass = 0; pass < 2; pass++)
            {
                int best = -1; float bestLen = 0f;
                for (int a = 0; a < Azimuths; a++)
                    if (!taken[a] && runLen[a] > bestLen) { bestLen = runLen[a]; best = a; }
                if (best < 0 || bestLen < MinRunMetres) break;
                if (pass == 1 && bestLen < 0.5f * result[0].Run) break;

                // the contiguous group of azimuths around it that are nearly as long
                Vector3 sum = Vector3.zero; float wsum = 0f, distSum = 0f, hSum = 0f, runMax = 0f;
                for (int off = -6; off <= 6; off++)
                {
                    int a = ((best + off) % Azimuths + Azimuths) % Azimuths;
                    if (taken[a] || runLen[a] < 0.55f * bestLen) continue;
                    taken[a] = true;
                    float w = runLen[a];
                    sum += AzDir(a, e1, e2) * w;
                    float r0 = (runStart[a] + 1) * Step;
                    int ih = Math.Min(n - 1, runStart[a] + 2);          // a little way into the low ground: its floor
                    distSum += r0 * w;
                    hSum += (ok[a, ih] ? h[a, ih] : level - minDepth) * w;
                    runMax = Math.Max(runMax, runLen[a]);
                    wsum += w;
                }
                if (wsum <= 0f) break;
                Vector3 dir = sum / wsum;
                if (dir.sqrMagnitude < 0.01f) dir = AzDir(best, e1, e2);
                dir = dir.normalized;
                float dist = Mathf.Max(distSum / wsum, 14f);
                float floor = hSum / wsum;
                // keep the first deep ring off the exact edge so puffs start over the floor
                var ex = new Exit { Dir = dir, Run = runMax, Dist = dist };
                ex.Offset = dir * (dist + 3f) + up * floor;
                result.Add(ex);
                // do not let the second pass pick a neighbour of the first
                for (int a = 0; a < Azimuths; a++)
                {
                    float ang = Mathf.Acos(Mathf.Clamp(Vector3.Dot(AzDir(a, e1, e2), dir), -1f, 1f)) * Mathf.Rad2Deg;
                    if (ang < 70f) taken[a] = true;
                }
            }
            report = sb.ToString() + ". exits: " + result.Count;
            return result;
        }

        static Vector3 AzDir(int a, Vector3 e1, Vector3 e2)
        {
            float t = a * (2f * Mathf.PI / Azimuths);
            return e1 * Mathf.Cos(t) + e2 * Mathf.Sin(t);
        }
    }
}
