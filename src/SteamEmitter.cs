using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>
    /// One particle system for a scenery frame. It is parented to the pad's root object so the floating origin
    /// carries it along; if that root is scaled it falls back to world space.
    /// </summary>
    internal sealed class SteamEmitter
    {
        readonly ParticleSystem _ps;
        readonly Transform _t;
        readonly bool _local;
        int _max;

        public bool Alive { get { return _ps != null; } }
        public int Count { get { return _ps != null ? _ps.particleCount : 0; } }

        public SteamEmitter(Transform root, Material mat, int maxParticles)
        {
            var go = new GameObject("VolumetricPadSteam_Emitter");
            Vector3 s = root.lossyScale;
            _local = Mathf.Abs(s.x - 1f) < 0.05f && Mathf.Abs(s.y - 1f) < 0.05f && Mathf.Abs(s.z - 1f) < 0.05f;
            if (_local)
            {
                go.transform.SetParent(root, false);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
            }
            _t = go.transform;

            _ps = go.AddComponent<ParticleSystem>();
            _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            _max = maxParticles;

            var main = _ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.duration = 5f;
            main.maxParticles = maxParticles;
            main.simulationSpace = _local ? ParticleSystemSimulationSpace.Local : ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.startSpeed = 0f;

            var emission = _ps.emission; emission.enabled = false;
            var shape = _ps.shape; shape.enabled = false;

            // Each of these is its own method: Mono resolves a Unity call when it compiles the method that
            // contains it, so a mismatch is caught here, logged by name, and costs one effect, not all of them.
            Safe("size over lifetime", () => ConfigSize(_ps));
            Safe("colour over lifetime", () => ConfigColour(_ps));
            Safe("drag", () => ConfigDrag(_ps));
            Safe("noise", () => ConfigNoise(_ps));
            Safe("texture sheet", () => ConfigSheet(_ps));
            Safe("renderer", () => ConfigRenderer(go, mat));

            _ps.Play();
        }


        static void Safe(string what, System.Action a)
        {
            try { a(); }
            catch (System.Exception e) { SteamLog.Info("emitter setup skipped '" + what + "': " + e.Message); }
        }

        // grow as the puff cools and mixes with air
        static void ConfigSize(ParticleSystem ps)
        {
            var size = ps.sizeOverLifetime; size.enabled = true;
            var growth = new AnimationCurve(
                new Keyframe(0f, 0.40f, 3.0f, 3.0f),
                new Keyframe(0.25f, 1.00f, 1.6f, 1.6f),
                new Keyframe(1f, 2.1f, 0.8f, 0.8f));
            size.size = new ParticleSystem.MinMaxCurve(1f, growth);
        }

        // fade in fast, linger, thin out
        static void ConfigColour(ParticleSystem ps)
        {
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.84f, 0.84f, 0.87f), 0f), new GradientColorKey(Color.white, 0.45f),
                        new GradientColorKey(new Color(0.92f, 0.92f, 0.95f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.07f),
                        new GradientAlphaKey(0.85f, 0.65f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
        }

        // outward momentum bleeds off, so clouds roll out and then hang
        static void ConfigDrag(ParticleSystem ps)
        {
            var lvo = ps.limitVelocityOverLifetime; lvo.enabled = true;
            lvo.limit = new ParticleSystem.MinMaxCurve(1000f);
            lvo.dampen = 0f;
            lvo.drag = new ParticleSystem.MinMaxCurve(0.30f);
            lvo.multiplyDragByParticleSize = false;
        }

        // billowing
        static void ConfigNoise(ParticleSystem ps)
        {
            var noise = ps.noise; noise.enabled = true;
            noise.strength = new ParticleSystem.MinMaxCurve(6f);
            noise.frequency = 0.05f;
            noise.scrollSpeed = new ParticleSystem.MinMaxCurve(0.25f);
            noise.damping = true;
            noise.octaveCount = 3;
            noise.quality = ParticleSystemNoiseQuality.Medium;
        }

        // four puff variants from the 2x2 atlas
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

        static void ConfigRenderer(GameObject go, Material mat)
        {
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sortMode = ParticleSystemSortMode.Distance;
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        public void SetMax(int max)
        {
            if (_ps == null || max == _max) return;
            _max = max;
            var main = _ps.main;
            main.maxParticles = max;
        }

        public void Emit(Vector3 worldPos, Vector3 worldVel, float size, float life, Color32 color, float rotationDeg)
        {
            if (_ps == null || _ps.particleCount >= _max - 4) return;
            var p = new ParticleSystem.EmitParams();
            if (_local)
            {
                p.position = _t.InverseTransformPoint(worldPos);
                p.velocity = _t.InverseTransformVector(worldVel);
            }
            else
            {
                p.position = worldPos;
                p.velocity = worldVel;
            }
            p.startSize = size;
            p.startLifetime = life;
            p.startColor = color;
            p.rotation = rotationDeg;
            p.angularVelocity = Random.Range(-2.5f, 2.5f);
            _ps.Emit(p, 1);
        }

        public void Destroy()
        {
            if (_ps != null) Object.Destroy(_ps.gameObject);
        }
    }
}
