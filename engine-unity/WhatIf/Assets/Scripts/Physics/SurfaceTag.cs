using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// Hook for the surface mapping (RG-036): a collider carrying this component overrides the default dry-asphalt SurfaceInfo.
    /// Nothing else reads it yet.
    /// </summary>
    public sealed class SurfaceTag : MonoBehaviour
    {
        public SurfaceKind kind = SurfaceKind.Asphalt;
        [Range(0f, 2f)] public float frictionScale = 1f;
        [Range(0f, 1f)] public float rollingResistance;

        public SurfaceInfo ToSurfaceInfo()
        {
            return new SurfaceInfo { Kind = kind, FrictionScale = frictionScale, RollingResistance = rollingResistance };
        }
    }
}
