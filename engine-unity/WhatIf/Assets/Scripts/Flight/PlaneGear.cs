using UnityEngine;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Flight
{
    /// <summary>
    /// 3-leg raycast spring-damper landing gear (steerable nose, braked mains) with longitudinal &amp; lateral tire friction.
    /// Does not use WheelColliders or the car physics plugin.
    /// </summary>
    public sealed class PlaneGear
    {
        public struct LegSpec
        {
            public string Name;
            public Vector3 LocalMount;
            public float RestLength;
            public float WheelRadius;
            public float SpringK;
            public float DamperC;
            public bool Steerable;
            public bool Braked;
        }

        public struct LegState
        {
            public bool Grounded;
            public float Compression;
            public float NormalForceN;
            public string SurfaceName;
            public Vector3 HitPoint;
        }

        public readonly LegSpec[] Specs =
        {
            new LegSpec { Name = "Nose",  LocalMount = new Vector3( 0.00f, -0.35f,  3.30f), RestLength = 0.85f, WheelRadius = 0.22f, SpringK = 55000f, DamperC = 5500f, Steerable = true,  Braked = false },
            new LegSpec { Name = "MainL", LocalMount = new Vector3(-1.35f, -0.35f, -0.55f), RestLength = 0.85f, WheelRadius = 0.28f, SpringK = 90000f, DamperC = 8500f, Steerable = false, Braked = true  },
            new LegSpec { Name = "MainR", LocalMount = new Vector3( 1.35f, -0.35f, -0.55f), RestLength = 0.85f, WheelRadius = 0.28f, SpringK = 90000f, DamperC = 8500f, Steerable = false, Braked = true  },
        };

        public readonly LegState[] States = new LegState[3];
        public float Deploy = 1f;
        public int GroundedCount { get; private set; }
        public bool OnRoad { get; private set; }
        public float MaxForceN { get; private set; }

        public void Step(Rigidbody rb, bool gearCommanded, float steerInput, float brakes, int worldMask, float dt)
        {
            float targetDeploy = gearCommanded ? 1f : 0f;
            Deploy = Mathf.MoveTowards(Deploy, targetDeploy, dt / 1.1f);

            GroundedCount = 0;
            OnRoad = false;
            MaxForceN = 0f;

            if (Deploy < 0.15f)
            {
                for (int i = 0; i < 3; i++) States[i] = default;
                return;
            }

            Vector3 pos = rb.position;
            Quaternion rot = rb.rotation;
            Vector3 downW = rot * Vector3.down;
            Vector3 fwdW = rot * Vector3.forward;
            Vector3 rightW = rot * Vector3.right;
            float fwdSpeed = Vector3.Dot(rb.linearVelocity, fwdW);
            float maxSteerDeg = Mathf.Abs(fwdSpeed) > 35f ? 8f : 26f;

            // First pass: raycast and normal forces
            var hitPts = new Vector3[3];
            var hitNrms = new Vector3[3];
            var fns = new float[3];

            for (int i = 0; i < 3; i++)
            {
                ref readonly LegSpec sp = ref Specs[i];
                Vector3 mountW = pos + rot * sp.LocalMount;
                float reach = sp.RestLength * Deploy;
                RaycastHit hit;
                if (!UPhysics.Raycast(mountW, downW, out hit, reach, worldMask, QueryTriggerInteraction.Ignore))
                {
                    States[i] = default;
                    continue;
                }

                float comp = Mathf.Max(0f, reach - hit.distance);
                Vector3 vPt = rb.GetPointVelocity(hit.point);
                float vCompress = Vector3.Dot(vPt, downW);
                float fn = Mathf.Max(0f, sp.SpringK * comp + sp.DamperC * vCompress);
                // Guard against excessive single-step impulse on high-speed impact
                fn = Mathf.Min(fn, rb.mass * 9.81f * 6f);

                States[i] = new LegState
                {
                    Grounded = true,
                    Compression = comp,
                    NormalForceN = fn,
                    SurfaceName = hit.collider != null ? hit.collider.name : "",
                    HitPoint = hit.point
                };
                hitPts[i] = hit.point;
                hitNrms[i] = hit.normal;
                fns[i] = fn;
                GroundedCount++;
                if (States[i].SurfaceName == "road") OnRoad = true;
                if (fn > MaxForceN) MaxForceN = fn;

                rb.AddForceAtPosition(hit.normal * fn, hit.point, ForceMode.Force);
            }

            if (GroundedCount == 0) return;

            // Second pass: tire longitudinal + lateral friction
            float invCount = 1f / GroundedCount;
            for (int i = 0; i < 3; i++)
            {
                if (!States[i].Grounded) continue;
                ref readonly LegSpec sp = ref Specs[i];
                float fn = fns[i];
                if (fn <= 1f) continue;

                Vector3 nrm = hitNrms[i];
                Vector3 wFwd = Vector3.ProjectOnPlane(fwdW, nrm);
                if (wFwd.sqrMagnitude < 1e-5f) wFwd = fwdW;
                wFwd.Normalize();
                Vector3 wRight = Vector3.Cross(nrm, wFwd).normalized;

                if (sp.Steerable && Mathf.Abs(steerInput) > 0.001f)
                {
                    Quaternion sq = Quaternion.AngleAxis(steerInput * maxSteerDeg, nrm);
                    wFwd = sq * wFwd;
                    wRight = sq * wRight;
                }

                Vector3 vPt = rb.GetPointVelocity(hitPts[i]);
                float vLong = Vector3.Dot(vPt, wFwd);
                float vLat = Vector3.Dot(vPt, wRight);

                float muRoll = States[i].SurfaceName == "road" ? 0.015f : 0.045f;
                float muLong = muRoll + (sp.Braked ? Mathf.Clamp01(brakes) * 0.65f : 0f);
                float maxLongForce = muLong * fn;
                float wantLong = -vLong * rb.mass * invCount / Mathf.Max(dt, 0.005f);
                // Smooth low-speed sign transition so brakes stop cleanly without chatter
                float fLong = Mathf.Clamp(wantLong, -maxLongForce, maxLongForce);

                float muLat = States[i].SurfaceName == "road" ? 0.90f : 0.65f;
                float maxLatForce = muLat * fn;
                float wantLat = -vLat * rb.mass * invCount / Mathf.Max(dt * 2.5f, 0.02f);
                float fLat = Mathf.Clamp(wantLat, -maxLatForce, maxLatForce);

                rb.AddForceAtPosition(wFwd * fLong + wRight * fLat, hitPts[i], ForceMode.Force);
            }
        }
    }
}
