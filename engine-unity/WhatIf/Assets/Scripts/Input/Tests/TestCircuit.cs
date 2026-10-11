using System;
using System.Collections.Generic;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>Marks a circuit wall so the contact counter can tell walls from the ground.</summary>
    public sealed class WallMarker : MonoBehaviour { }

    /// <summary>Counts hull contacts with the circuit walls (OnCollisionEnter events and physics steps spent touching). Test only.</summary>
    public sealed class WallContactCounter : MonoBehaviour
    {
        public int WallEnter, WallStay, OtherEnter;
        void OnCollisionEnter(Collision c) { if (c.collider.GetComponent<WallMarker>() != null) WallEnter++; else OtherEnter++; }
        void OnCollisionStay(Collision c) { if (c.collider.GetComponent<WallMarker>() != null) WallStay++; }
    }

    /// <summary>
    /// RG-031 test circuit: a flat closed loop built from straights and arcs (a turtle), 14 m wide with walls on both sides. It is NOT the playground (RG-036).
    /// Layout (heading 0 = +Z, R = right turn): S60, R90, S25, L90, S25, R90, [S10 chicane L35 R35 S10], R90, S25, L90, S25, R90, S(closing), R90, S(closing), R90.
    /// That is 6 right and 2 left corners of 90 degrees (R 30 m) plus a left-right chicane (R 25 m, 35 degrees each way): 7 right-hand and 3 left-hand bends.
    /// The two closing straights are solved so the loop ends exactly at its start, heading +Z.
    /// </summary>
    public sealed class TestCircuit
    {
        public const float Ds = 2f;                 // centre line point spacing, m
        public const float RoadHalfWidth = 7f;
        public const float WallHeight = 1.5f;
        public const float WallThickness = 1f;
        public const float StartLineS = 30f;        // arc length of the start/finish line from point 0
        public const float LateralAccel = 5f;       // design lateral acceleration for the speed profile, m/s^2
        public const float BrakeDecel = 3.5f;       // design braking, m/s^2
        public const float MaxSpeed = 15f, MinSpeed = 6f;

        public Vector2[] P;                          // centre line (x, z)
        public Vector2[] T;                          // unit tangent
        public float[] S;                            // arc length of each point
        public float[] TargetSpeed;
        public float Length;
        public int LeftCorners, RightCorners;
        public Vector2 Min, Max;

        struct Seg { public char Kind; public float A, B; }   // 'S' length A; 'L'/'R' radius A, angle B (degrees)

        static Seg Straight(float l) { return new Seg { Kind = 'S', A = l }; }
        static Seg Left(float r, float deg) { return new Seg { Kind = 'L', A = r, B = deg }; }
        static Seg Right(float r, float deg) { return new Seg { Kind = 'R', A = r, B = deg }; }

        public int Count => P.Length;

        static Vector2 Trace(List<Seg> segs, List<Vector2> pts, out float heading)
        {
            Vector2 p = Vector2.zero;
            float psi = 0f;                           // heading 0 = +Z, positive = turn right
            pts?.Add(p);
            foreach (Seg s in segs)
            {
                if (s.Kind == 'S')
                {
                    int n = Mathf.Max(1, Mathf.RoundToInt(s.A / Ds));
                    if (s.A <= 0f) continue;
                    for (int i = 0; i < n; i++)
                    {
                        p += new Vector2(Mathf.Sin(psi), Mathf.Cos(psi)) * (s.A / n);
                        pts?.Add(p);
                    }
                }
                else
                {
                    float ang = s.B * Mathf.Deg2Rad, sign = s.Kind == 'R' ? 1f : -1f;
                    int n = Mathf.Max(1, Mathf.RoundToInt(ang * s.A / Ds));
                    float d = ang / n;
                    float chord = 2f * s.A * Mathf.Sin(d / 2f);
                    for (int i = 0; i < n; i++)
                    {
                        float mid = psi + sign * d / 2f;
                        p += new Vector2(Mathf.Sin(mid), Mathf.Cos(mid)) * chord;
                        psi += sign * d;
                        pts?.Add(p);
                    }
                }
            }
            heading = psi;
            return p;
        }

        public static TestCircuit Build()
        {
            var segs = new List<Seg>
            {
                Straight(60), Right(30, 90), Straight(25), Left(30, 90), Straight(25), Right(30, 90),
                Straight(10), Left(25, 35), Right(25, 35), Straight(10),
                Right(30, 90), Straight(25), Left(30, 90), Straight(25), Right(30, 90),
                Straight(0) /* index 15: heading south, solved */, Right(30, 90), Straight(0) /* index 17: heading west, solved */, Right(30, 90),
            };
            Vector2 end = Trace(segs, null, out _);
            if (end.y <= 0f || end.x <= 0f) throw new InvalidOperationException("test circuit does not close: open end " + end);
            segs[15] = Straight(end.y);     // heading south: removes the z error
            segs[17] = Straight(end.x);     // heading west: removes the x error
            var pts = new List<Vector2>();
            end = Trace(segs, pts, out float heading);
            if (end.magnitude > 0.05f || Mathf.Abs(heading - 2f * Mathf.PI) > 1e-3f) throw new InvalidOperationException("test circuit closure error " + end + " heading " + heading);
            pts.RemoveAt(pts.Count - 1);    // the last point equals the first

            var c = new TestCircuit { LeftCorners = 3, RightCorners = 7 };
            c.P = pts.ToArray();
            int n = c.P.Length;
            c.T = new Vector2[n];
            c.S = new float[n];
            float len = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 d = c.P[(i + 1) % n] - c.P[(i + n - 1) % n];
                c.T[i] = d.normalized;
                c.S[i] = len;
                len += (c.P[(i + 1) % n] - c.P[i]).magnitude;
                c.Min = i == 0 ? c.P[0] : Vector2.Min(c.Min, c.P[i]);
                c.Max = i == 0 ? c.P[0] : Vector2.Max(c.Max, c.P[i]);
            }
            c.Length = len;
            c.BuildSpeedProfile();
            return c;
        }

        void BuildSpeedProfile()
        {
            int n = P.Length;
            var kappa = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 a = T[(i + n - 1) % n], b = T[(i + 1) % n];
                float turn = Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(a.x, a.y) * Mathf.Rad2Deg, Mathf.Atan2(b.x, b.y) * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
                kappa[i] = turn / (2f * Ds);
            }
            TargetSpeed = new float[n];
            for (int i = 0; i < n; i++)
            {
                float k = 0f;
                for (int j = -4; j <= 4; j++) k = Mathf.Max(k, kappa[(i + j + n) % n]);   // brake before the corner starts and stay slow to its exit
                TargetSpeed[i] = k < 1e-4f ? MaxSpeed : Mathf.Clamp(Mathf.Sqrt(LateralAccel / k), MinSpeed, MaxSpeed);
            }
            for (int pass = 0; pass < 2 * n; pass++)    // backward pass: no speed the car cannot brake down from
            {
                int i = (n - 1 - pass % n + n) % n;
                int nxt = (i + 1) % n;
                float allowed = Mathf.Sqrt(TargetSpeed[nxt] * TargetSpeed[nxt] + 2f * BrakeDecel * Ds);
                if (TargetSpeed[i] > allowed) TargetSpeed[i] = allowed;
            }
        }

        public int IndexAtArcLength(float s)
        {
            int best = 0;
            for (int i = 0; i < P.Length; i++) if (S[i] <= s) best = i;
            return best;
        }

        /// <summary>Nearest centre line point searching forward from 'hint' (the car only moves forward; a short window back allows for rolling back).</summary>
        public int Nearest(Vector2 pos, int hint)
        {
            int n = P.Length, best = hint;
            float bd = float.MaxValue;
            for (int k = -5; k <= 40; k++)
            {
                int i = ((hint + k) % n + n) % n;
                float d = (P[i] - pos).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        // Signed arc length from point 'from' to point 'to', in (-Length/2, Length/2].
        public float ArcDelta(int from, int to)
        {
            float d = S[to] - S[from];
            if (d > Length / 2f) d -= Length;
            else if (d < -Length / 2f) d += Length;
            return d;
        }

        // ------------------------------------------------------------------ scenery

        GameObject Box(List<GameObject> into, string name, Vector3 center, Vector3 size, Quaternion rot, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetPositionAndRotation(center, rot);
            go.transform.localScale = size;
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            if (!collider) UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            into.Add(go);
            return go;
        }

        /// <summary>Ground (top face y = 0), road surface, walls and the start line. Everything created is added to 'into' so the caller can destroy it.</summary>
        public void CreateScenery(List<GameObject> into, Material ground, Material road, Material wallA, Material wallB, Material line)
        {
            Vector2 c = (Min + Max) * 0.5f, ext = (Max - Min) + new Vector2(80f, 80f);
            Box(into, "Ground", new Vector3(c.x, -0.5f, c.y), new Vector3(ext.x, 1f, ext.y), Quaternion.identity, ground, true);
            int n = P.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = P[i], b = P[(i + 1) % n], mid = (a + b) * 0.5f, t = (b - a).normalized;
                Box(into, "Road", new Vector3(mid.x, 0.01f, mid.y), new Vector3(2f * RoadHalfWidth, 0.02f, (b - a).magnitude + 0.1f), Quaternion.LookRotation(new Vector3(t.x, 0f, t.y)), road, false);
            }
            for (int i = 0; i < n; i += 2)
            {
                Vector2 a = P[i], b = P[(i + 2) % n], mid = (a + b) * 0.5f, t = (b - a).normalized;
                Vector2 left = new Vector2(-t.y, t.x);
                float off = RoadHalfWidth + WallThickness * 0.5f, len = (b - a).magnitude + 0.5f;   // the overlap closes the seams on curves
                Material m = (i / 16) % 2 == 0 ? wallA : wallB;
                foreach (float side in new[] { 1f, -1f })
                {
                    Vector2 p = mid + left * (off * side);
                    GameObject w = Box(into, side > 0 ? "WallL" : "WallR", new Vector3(p.x, WallHeight * 0.5f, p.y), new Vector3(WallThickness, WallHeight, len), Quaternion.LookRotation(new Vector3(t.x, 0f, t.y)), m, true);
                    w.AddComponent<WallMarker>();
                }
            }
            int li = IndexAtArcLength(StartLineS);
            Vector2 lt = T[li];
            Box(into, "StartLine", new Vector3(P[li].x, 0.03f, P[li].y), new Vector3(2f * RoadHalfWidth, 0.02f, 1.5f), Quaternion.LookRotation(new Vector3(lt.x, 0f, lt.y)), line, false);
            UPhysics.SyncTransforms();
        }

        /// <summary>Start pose on the centre line at arc length 'sStart', heading along the track (y is set by the caller).</summary>
        public void StartPose(float sStart, out Vector2 pos, out Quaternion rot)
        {
            int i = IndexAtArcLength(sStart);
            pos = P[i];
            rot = Quaternion.LookRotation(new Vector3(T[i].x, 0f, T[i].y));
        }
    }
}
