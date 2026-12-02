// Reference stub of the UnityEngine.CoreModule subset this mod calls. Math types behave like Unity's so the mod's
// geometry can be tested off-line; everything that needs the engine is a no-op. Not a real implementation.
using System;
namespace UnityEngine
{
    public enum FindObjectsSortMode { None, InstanceID }
    public enum LightType { Spot, Directional, Point }
    public enum TextureFormat { RGBA32 = 4 }
    public enum TextureWrapMode { Repeat, Clamp }
    public enum FilterMode { Point, Bilinear, Trilinear }
    public enum MotionVectorGenerationMode { Camera, Object, ForceNoMotion }

    public class Object
    {
        public string name { get; set; }
        public int GetInstanceID() => 0;
        public static void Destroy(Object o) { }
        public static void DontDestroyOnLoad(Object o) { }
        public static Object[] FindObjectsByType(Type t, FindObjectsSortMode s) => new Object[0];
        public static T[] FindObjectsByType<T>(FindObjectsSortMode s) where T : Object => new T[0];
        public static implicit operator bool(Object o) => !ReferenceEquals(o, null);
        // Unity's overloaded equality: a destroyed object compares equal to null.
        public static bool operator ==(Object a, Object b) => ReferenceEquals(a, b);
        public static bool operator !=(Object a, Object b) => !ReferenceEquals(a, b);
        public override bool Equals(object o) => ReferenceEquals(this, o);
        public override int GetHashCode() => 0;
    }
    public class Component : Object
    {
        public Transform transform { get; }
        public GameObject gameObject { get; }
        public T GetComponent<T>() => default;
        public Component GetComponentInParent(Type t) => null;
        public T[] GetComponentsInChildren<T>(bool includeInactive) => new T[0];
    }
    public class Behaviour : Component { public bool enabled { get; set; } }
    public class MonoBehaviour : Behaviour { }
    public sealed class GameObject : Object
    {
        public GameObject(string name) { }
        public Transform transform { get; }
        public bool activeInHierarchy { get; }
        public T AddComponent<T>() where T : Component => (T)System.Activator.CreateInstance(typeof(T));
        public T GetComponent<T>() => default;
    }
    public class Transform : Component
    {
        public Vector3 position { get; set; }
        public Vector3 localPosition { get; set; }
        public Quaternion localRotation { get; set; }
        public Vector3 localScale { get; set; }
        public Vector3 lossyScale { get; }
        public Vector3 forward { get; }
        public Transform root { get; }
        public Transform parent { get; }
        public void SetParent(Transform p, bool worldPositionStays) { }
        public Vector3 InverseTransformPoint(Vector3 v) => v;
        public Vector3 InverseTransformVector(Vector3 v) => v;
        public Vector3 TransformPoint(Vector3 v) => v;
        public Vector3 TransformDirection(Vector3 v) => v;
        public Vector3 InverseTransformDirection(Vector3 v) => v;
    }
    public struct Quaternion { public static Quaternion identity => default; }
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }
    public struct Matrix4x4 { public static Matrix4x4 identity => default; }
    public struct Bounds { public Bounds(Vector3 c, Vector3 s) { } }
    public class Mesh : Object
    {
        public Vector3[] vertices { get; set; }
        public Vector2[] uv { get; set; }
        public Vector2[] uv2 { get; set; }
        public Color32[] colors32 { get; set; }
        public int[] triangles { get; set; }
        public Bounds bounds { get; set; }
        public void MarkDynamic() { }
        public void Clear() { }
    }
    public static class Graphics
    {
        public static void DrawMesh(Mesh mesh, Matrix4x4 matrix, Material material, int layer) { }
    }
    public class Camera : Behaviour { public static Camera main { get; } }
    public struct Vector4
    {
        public float x, y, z, w;
        public Vector4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    }
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0, 0, 0);
        public static Vector3 one => new Vector3(1, 1, 1);
        public static Vector3 up => new Vector3(0, 1, 0);
        public static Vector3 right => new Vector3(1, 0, 0);
        public static Vector3 forward => new Vector3(0, 0, 1);
        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);
        public Vector3 normalized { get { float m = magnitude; return m > 1e-5f ? this / m : zero; } }
        public void Normalize() { this = normalized; }
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public static float Distance(Vector3 a, Vector3 b) => (a - b).magnitude;
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) { t = Mathf.Clamp01(t); return a + (b - a) * t; }
        public static Vector3 ProjectOnPlane(Vector3 v, Vector3 n)
        {
            float d = Dot(n, n);
            return d < 1e-9f ? v : v - n * (Dot(v, n) / d);
        }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float d) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator *(float d, Vector3 a) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator /(Vector3 a, float d) => new Vector3(a.x / d, a.y / d, a.z / d);
        public override string ToString() => "(" + x.ToString("F2") + ", " + y.ToString("F2") + ", " + z.ToString("F2") + ")";
    }
    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b) { this.r = r; this.g = g; this.b = b; a = 1; }
        public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color white => new Color(1, 1, 1);
        public static Color Lerp(Color a, Color b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
        }
        public static Color operator *(Color a, float d) => new Color(a.r * d, a.g * d, a.b * d, a.a * d);
        public static Color operator *(float d, Color a) => new Color(a.r * d, a.g * d, a.b * d, a.a * d);
    }
    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }
    public struct Keyframe { public Keyframe(float t, float v, float inT, float outT) { } }
    public class AnimationCurve { public AnimationCurve(params Keyframe[] keys) { } }
    public struct GradientColorKey { public GradientColorKey(Color c, float t) { } }
    public struct GradientAlphaKey { public GradientAlphaKey(float a, float t) { } }
    public class Gradient { public void SetKeys(GradientColorKey[] c, GradientAlphaKey[] a) { } }
    public static class Mathf
    {
        public static float Clamp(float v, float a, float b) => v < a ? a : (v > b ? b : v);
        public static int Clamp(int v, int a, int b) => v < a ? a : (v > b ? b : v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float Abs(float v) => Math.Abs(v);
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Acos(float a) => (float)Math.Acos(a);
        public const float PI = 3.14159274F;
        public const float Rad2Deg = 57.29578F;
        public static float Pow(float a, float b) => (float)Math.Pow(a, b);
        public static float Exp(float a) => (float)Math.Exp(a);
        public static float Sqrt(float a) => (float)Math.Sqrt(a);
        public static int FloorToInt(float a) => (int)Math.Floor(a);
        public static int RoundToInt(float a) => (int)Math.Round(a);
        public const float Deg2Rad = 0.0174532924f;
        public static float Cos(float a) => (float)Math.Cos(a);
        public static float Sin(float a) => (float)Math.Sin(a);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Repeat(float t, float len) => Clamp(t - (float)Math.Floor(t / len) * len, 0f, len);
    }
    public static class Random
    {
        static System.Random _r = new System.Random(12345);
        public static float value => (float)_r.NextDouble();
        public static float Range(float a, float b) => a + (float)_r.NextDouble() * (b - a);
        public static int Range(int a, int b) => _r.Next(a, b);
        public static Vector3 onUnitSphere
        {
            get
            {
                for (; ; )
                {
                    var v = new Vector3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f));
                    float m = v.sqrMagnitude;
                    if (m > 0.01f && m <= 1f) return v / (float)Math.Sqrt(m);
                }
            }
        }
        public static Vector3 insideUnitSphere => onUnitSphere * Range(0f, 1f);
    }
    public static class Time
    {
        public static float deltaTime { get; set; }
        public static float time { get; set; }
        public static int frameCount { get; set; }
    }
    public static class Debug { public static void Log(object o) { } }
    public static class Application { public static string dataPath => ""; }
    public static class Resources { public static T[] FindObjectsOfTypeAll<T>() where T : Object => new T[0]; }
    public class Shader : Object
    {
        public static Shader Find(string n) => null;
        public bool isSupported => true;
    }
    public class Texture : Object { }
    public class Texture2D : Texture
    {
        public TextureWrapMode wrapMode { get; set; }
        public FilterMode filterMode { get; set; }
        public Texture2D(int w, int h, TextureFormat f, bool mips) { }
        public Color32[] Pixels; public void SetPixels32(Color32[] p) { Pixels = p; }
        public void Apply(bool mips, bool makeNoLongerReadable) { }
    }
    public class Material : Object
    {
        public Material(Shader s) { }
        public Shader shader { get; }
        public Texture mainTexture { get; set; }
        public int renderQueue { get; set; }
        public bool HasProperty(string n) => true;
        public void SetTexture(string n, Texture t) { }
        public void SetColor(string n, Color c) { }
        public void SetFloat(string n, float f) { }
        public void SetVector(string n, Vector4 v) { }
        public void EnableKeyword(string k) { }
        public void SetOverrideTag(string k, string v) { }
    }
    public class Light : Behaviour
    {
        public LightType type { get; set; }
        public Color color { get; set; }
        public float intensity { get; set; }
    }
    public static class RenderSettings { public static Light sun { get; set; } }
    public class Renderer : Component
    {
        public bool enabled { get; set; }
        public Material sharedMaterial { get; set; }
        public Rendering.ShadowCastingMode shadowCastingMode { get; set; }
        public bool receiveShadows { get; set; }
        public MotionVectorGenerationMode motionVectorGenerationMode { get; set; }
    }
}
namespace UnityEngine.Rendering
{
    public enum ShadowCastingMode { Off, On, TwoSided, ShadowsOnly }
    public enum BlendMode { Zero, One, DstColor, SrcColor, OneMinusDstColor, SrcAlpha, OneMinusSrcColor, DstAlpha, OneMinusDstAlpha, SrcAlphaSaturate, OneMinusSrcAlpha }
}
