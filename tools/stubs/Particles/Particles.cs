namespace UnityEngine
{
    public enum ParticleSystemStopBehavior { StopEmittingAndClear, StopEmitting }
    public enum ParticleSystemSimulationSpace { Local, World, Custom }
    public enum ParticleSystemScalingMode { Hierarchy, Local, Shape }
    public enum ParticleSystemCullingMode { Automatic, PauseAndCatchup, Pause, AlwaysSimulate }
    public enum ParticleSystemNoiseQuality { Low, Medium, High }
    public enum ParticleSystemAnimationMode { Grid, Sprites }
    public enum ParticleSystemAnimationType { WholeSheet, SingleRow }
    public enum ParticleSystemRenderMode { Billboard }
    public enum ParticleSystemRenderSpace { View, World, Local }
    public enum ParticleSystemSortMode { None, Distance }

    public sealed class ParticleSystem : Component
    {
        public struct MinMaxCurve
        {
            public MinMaxCurve(float c) { }
            public MinMaxCurve(float min, float max) { }
            public MinMaxCurve(float multiplier, AnimationCurve curve) { }
            public static implicit operator MinMaxCurve(float c) => default;
        }
        public struct MinMaxGradient { public MinMaxGradient(Gradient g) { } }
        public struct EmitParams
        {
            public Vector3 position { get; set; }
            public Vector3 velocity { get; set; }
            public float startSize { get; set; }
            public float startLifetime { get; set; }
            public Color32 startColor { get; set; }
            public float rotation { get; set; }
            public float angularVelocity { get; set; }
        }
        public struct MainModule
        {
            public bool loop { get; set; }
            public bool playOnAwake { get; set; }
            public float duration { get; set; }
            public int maxParticles { get; set; }
            public ParticleSystemSimulationSpace simulationSpace { get; set; }
            public Transform customSimulationSpace { get; set; }
            public ParticleSystemScalingMode scalingMode { get; set; }
            public ParticleSystemCullingMode cullingMode { get; set; }
            public MinMaxCurve gravityModifier { get; set; }
            public MinMaxCurve startSpeed { get; set; }
        }
        public struct Particle
        {
            public Vector3 position { get; set; }
            public Vector3 velocity { get; set; }
            public float remainingLifetime { get; set; }
            public float startLifetime { get; set; }
            public float startSize { get; set; }
            public Color32 startColor { get; set; }
            public float rotation { get; set; }
            public uint randomSeed { get; set; }
        }
        public struct EmissionModule { public bool enabled { get; set; } }
        public struct ShapeModule { public bool enabled { get; set; } }
        public struct SizeOverLifetimeModule { public bool enabled { get; set; } public MinMaxCurve size { get; set; } }
        public struct ColorOverLifetimeModule { public bool enabled { get; set; } public MinMaxGradient color { get; set; } }
        public struct LimitVelocityOverLifetimeModule
        {
            public bool enabled { get; set; }
            public MinMaxCurve limit { get; set; }
            public float dampen { get; set; }
            public MinMaxCurve drag { get; set; }
            public bool multiplyDragByParticleSize { get; set; }
        }
        public struct NoiseModule
        {
            public bool enabled { get; set; }
            public MinMaxCurve strength { get; set; }
            public float frequency { get; set; }
            public MinMaxCurve scrollSpeed { get; set; }
            public bool damping { get; set; }
            public int octaveCount { get; set; }
            public ParticleSystemNoiseQuality quality { get; set; }
        }
        public struct TextureSheetAnimationModule
        {
            public bool enabled { get; set; }
            public ParticleSystemAnimationMode mode { get; set; }
            public int numTilesX { get; set; }
            public int numTilesY { get; set; }
            public ParticleSystemAnimationType animation { get; set; }
            public MinMaxCurve frameOverTime { get; set; }
            public MinMaxCurve startFrame { get; set; }
            public int cycleCount { get; set; }
        }
        public MainModule main { get; }
        public EmissionModule emission { get; }
        public ShapeModule shape { get; }
        public SizeOverLifetimeModule sizeOverLifetime { get; }
        public ColorOverLifetimeModule colorOverLifetime { get; }
        public LimitVelocityOverLifetimeModule limitVelocityOverLifetime { get; }
        public NoiseModule noise { get; }
        public TextureSheetAnimationModule textureSheetAnimation { get; }
        public int particleCount { get; }
        public bool isPlaying { get; }
        public int GetParticles(Particle[] particles) => 0;
        public static System.Action<Particle[], int> Capture;   // test hook: the headless render test reads what the mod draws
        public void SetParticles(Particle[] particles, int size) { Capture?.Invoke(particles, size); }
        public void Clear() { }
        public void Play() { }
        public void Stop(bool withChildren, ParticleSystemStopBehavior b) { }
        public void Emit(EmitParams p, int count) { }
    }
    public sealed class ParticleSystemRenderer : Renderer
    {
        public ParticleSystemRenderMode renderMode { get; set; }
        public ParticleSystemRenderSpace alignment { get; set; }
        public ParticleSystemSortMode sortMode { get; set; }
    }
}
