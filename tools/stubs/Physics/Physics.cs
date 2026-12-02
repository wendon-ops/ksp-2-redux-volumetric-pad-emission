namespace UnityEngine
{
    public enum QueryTriggerInteraction { UseGlobal, Ignore, Collide }
    public class Collider : Component { }
    public struct RaycastHit
    {
        public Collider collider { get; }
        public float distance { get; }
        public Vector3 point { get; }
    }
    public static class Physics
    {
        public static int RaycastNonAlloc(Vector3 origin, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, QueryTriggerInteraction q) => 0;
        public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hit, float maxDistance, int layerMask, QueryTriggerInteraction q) { hit = default; return false; }
    }
}
