using System.Collections.Generic;
using UnityEngine;

namespace VolumetricPadSteam
{
    /// <summary>Plain geometry for the flame-trench axis. No game types, so it can be tested off-line.</summary>
    internal static class AxisFit
    {
        /// <summary>Rotates a horizontal direction about `up` by `degrees` (right-handed).</summary>
        public static Vector3 Rotate(Vector3 dir, Vector3 up, float degrees)
        {
            float r = degrees * Mathf.Deg2Rad;
            float c = Mathf.Cos(r), s = Mathf.Sin(r);
            Vector3 perp = Vector3.Cross(up, dir);
            return (dir * c + perp * s).normalized;
        }

        /// <summary>Horizontal unit vector from a direction that may have a vertical part; null-safe via fallback.</summary>
        public static Vector3 Flatten(Vector3 v, Vector3 up, Vector3 fallback)
        {
            Vector3 h = Vector3.ProjectOnPlane(v, up);
            if (h.sqrMagnitude < 1e-4f) h = Vector3.ProjectOnPlane(fallback, up);
            if (h.sqrMagnitude < 1e-4f) h = Vector3.Cross(up, Vector3.right);
            if (h.sqrMagnitude < 1e-4f) h = Vector3.Cross(up, Vector3.forward);
            return h.normalized;
        }

        /// <summary>
        /// Best-fit line through points (their horizontal spread). Needs at least two points more than `minSpread` metres apart,
        /// otherwise returns false. The sign of the result is arbitrary.
        /// </summary>
        public static bool FitLine(List<Vector3> pts, Vector3 up, float minSpread, out Vector3 axis)
        {
            axis = Vector3.zero;
            if (pts.Count < 2) return false;
            Vector3 u = Flatten(Vector3.Cross(up, Vector3.right), up, Vector3.forward);
            Vector3 v = Vector3.Cross(up, u).normalized;
            float mx = 0f, mz = 0f;
            for (int i = 0; i < pts.Count; i++) { mx += Vector3.Dot(pts[i], u); mz += Vector3.Dot(pts[i], v); }
            mx /= pts.Count; mz /= pts.Count;
            float sxx = 0f, szz = 0f, sxz = 0f, maxSq = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                float x = Vector3.Dot(pts[i], u) - mx, z = Vector3.Dot(pts[i], v) - mz;
                sxx += x * x; szz += z * z; sxz += x * z;
                maxSq = Mathf.Max(maxSq, x * x + z * z);
            }
            if (maxSq < (minSpread * 0.5f) * (minSpread * 0.5f)) return false;
            // principal axis of the 2x2 covariance
            float ang = 0.5f * Mathf.Atan2(2f * sxz, sxx - szz);
            axis = (u * Mathf.Cos(ang) + v * Mathf.Sin(ang)).normalized;
            return true;
        }
    }
}
