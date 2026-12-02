// Headless test of the puff cloud: drives PadCloud against a synthetic pad (trench pit, ramp, grass), feeds it the way the
// mod's StepCloud/SpawnOutlet do, and writes what the mod would draw to text files so a script can render and check it.
using System;
using System.IO;
using System.Text;
using UnityEngine;
using VolumetricPadSteam;

static class CloudTest
{
    // pad ground height under a point, relative to the pad ground (trench runs along +-axis)
    static readonly Vector3 Axis = new Vector3(-0.966f, 0f, -0.259f);

    static float Terrain(float x, float z)
    {
        float along = x * Axis.x + z * Axis.z;
        float lat = x * (-Axis.z) + z * Axis.x;
        float a = Math.Abs(along), l = Math.Abs(lat);
        if (a < 10f && l < 20f) return 0f;                              // the pad deck
        if (l < 11f && a >= 10f && a < 65f) return -18.3f;               // trench floor
        if (l < 11f && a >= 65f && a < 85f) return -18.3f + (a - 65f) / 20f * 8.8f;   // ramp up to -9.5
        if (a < 32f && l < 45f) return 0f;                              // concrete apron
        return -8.3f;                                                   // grass
    }

    static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : ".";
        Directory.CreateDirectory(outDir);

        // the atlas the mod draws with
        var tex = PuffAtlas.BuildTexture();
        var px = tex.Pixels;
        var sb = new StringBuilder();
        File.WriteAllBytes(Path.Combine(outDir, "atlas.rgba"), Flatten(px));

        var anchor = new Transform();
        var cl = new PadCloud(anchor, Vector3.zero, Vector3.up, Axis, null, 340);
        cl.GroundProbe = delegate (Vector3 from, float range)
        {
            // ray straight down: the floor under the point (never above the deck)
            return new Vector3?(new Vector3(from.x, Terrain(from.x, from.z), from.z));
        };

        var caught = new System.Collections.Generic.List<ParticleSystem.Particle>();
        int caughtN = 0;
        ParticleSystem.Capture = delegate (ParticleSystem.Particle[] b, int n) { caught.Clear(); for (int i = 0; i < n; i++) caught.Add(b[i]); caughtN = n; };

        var look = new PadCloud.Look
        {
            Day = new Color(0.89f, 0.88f, 0.80f), Brightness = 1f, DayK = 1f,
            SunDir = new Vector3(0.45f, 0.62f, 0.32f).normalized, SunElev = 0.62f,
            FlameAt = new Vector3(0f, 8f, 0f), FlameI = 1f, Size = 1f
        };

        float I = 1f, dt = 1f / 30f, t = 0f, acc = 0f, accBase = 0f;
        float feedFor = 14f;
        float maxAbove = -1e9f; int floating = 0;
        float[] snaps = { 6f, 12f, 20f, 35f };
        int snap = 0;
        var rng = new System.Random(7);
        for (int f = 0; f < 30 * 60; f++)
        {
            t = f * dt;
            Time.frameCount = f; Time.time = t;
            bool fed = t < feedFor;
            if (fed)
            {
                float speed = Mathf.Lerp(16f, 30f, I), reach = 150f, rmax = Mathf.Lerp(18f, 28f, I), dens = Mathf.Lerp(0.72f, 0.97f, I), r0 = Mathf.Lerp(5f, 9f, I);
                acc += 28f * dt;
                while (acc >= 1f) { acc -= 1f; SpawnOutlet(cl, speed, reach, r0, rmax, dens, 80f, rng); }
                accBase += 2f * dt;
                while (accBase >= 1f)
                {
                    accBase -= 1f;
                    float a0 = (float)rng.NextDouble() * 6.2831853f;
                    Vector3 dir = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                    Vector3 at = dir * (2f + 8f * (float)rng.NextDouble());
                    Vector3 gp = new Vector3(at.x, Terrain(at.x, at.z), at.z);
                    cl.Spawn(gp, dir, 6f + 10f * (float)rng.NextDouble(), 5f, 38f, Mathf.Lerp(9f, 15f, I), dens0(I) * 0.9f, 80f, gp.y);
                }
            }
            cl.Flame = new Vector3(0f, 8f, 0f);
            cl.FlameI = fed ? 1f : 0f;
            cl.Step(dt, fed, 14f, 0f, 0f, 1f);
            cl.Draw(ref look);

            // nothing may float: every drawn lobe has to be near the ground under it
            for (int i = 0; i < caughtN; i++)
            {
                var p = caught[i].position;
                float g = Terrain(p.x, p.z);
                float above = p.y - g;
                if (above > maxAbove) maxAbove = above;
                if (p.y > 8f + 60f) floating++;
            }
            if (snap < snaps.Length && t >= snaps[snap])
            {
                Dump(Path.Combine(outDir, "snap" + snaps[snap].ToString("F0") + ".csv"), caught, caughtN);
                Console.WriteLine("t=" + t.ToString("F1") + " alive=" + cl.Alive + " drawn lobes=" + caughtN);
                snap++;
            }
        }
        Console.WriteLine("max lobe height above the terrain under it: " + maxAbove.ToString("F1") + " m; lobes above 68 m anywhere: " + floating);
        // an unfed cloud must fade to nothing
        Console.WriteLine("alive at end: " + cl.Alive);
        return floating > 0 ? 1 : 0;
    }

    static float dens0(float I) { return Mathf.Lerp(0.72f, 0.97f, I); }

    // mirrors SteamDriver.SpawnOutlet: a third of the puffs start in the pit, the rest at the exit and just beyond it
    static void SpawnOutlet(PadCloud cl, float speed, float reachTotal, float r0, float rmax, float dens, float life, System.Random rng)
    {
        Vector3 up = Vector3.up;
        float sgn = rng.NextDouble() < 0.5 ? -1f : 1f;
        Vector3 dir = Axis * sgn;
        Vector3 lateral = Vector3.Cross(up, dir);
        float d, r0n = r0, rmaxn = rmax;
        if (rng.NextDouble() < 0.35) { d = 12f + 50f * (float)rng.NextDouble(); speed *= Mathf.Lerp(1f, 0.7f, (d - 12f) / 50f); }
        else { d = 55f + 45f * (float)rng.NextDouble(); speed *= 0.8f; r0n *= 1.3f; rmaxn *= 1.25f; }
        Vector3 at = dir * d + lateral * (-12f + 24f * (float)rng.NextDouble());
        float reach = Mathf.Max(30f, reachTotal - d);
        Vector3 gp = new Vector3(at.x, Terrain(at.x, at.z), at.z);
        cl.Spawn(gp, dir, speed, r0n, reach, rmaxn, dens, life, gp.y);
    }

    static byte[] Flatten(Color32[] px)
    {
        var b = new byte[px.Length * 4];
        for (int i = 0; i < px.Length; i++) { b[i * 4] = px[i].r; b[i * 4 + 1] = px[i].g; b[i * 4 + 2] = px[i].b; b[i * 4 + 3] = px[i].a; }
        return b;
    }

    static void Dump(string path, System.Collections.Generic.List<ParticleSystem.Particle> c, int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            var p = c[i];
            sb.Append(p.position.x.ToString("F3")).Append(',').Append(p.position.y.ToString("F3")).Append(',').Append(p.position.z.ToString("F3")).Append(',')
              .Append(p.startSize.ToString("F3")).Append(',').Append(p.rotation.ToString("F2")).Append(',').Append(p.randomSeed).Append(',')
              .Append(p.startColor.r).Append(',').Append(p.startColor.g).Append(',').Append(p.startColor.b).Append(',').Append(p.startColor.a).Append('\n');
        }
        File.WriteAllText(path, sb.ToString());
    }
}
