using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// Surface table of the playground (RG-036). Values are PLACEHOLDERS for the test fixture and the first handling models, not measurements:
    /// friction scale = multiplier on the plugin's nominal tyre friction (SDK SurfaceInfo.FrictionScale, 1 = dry asphalt),
    /// rolling resistance = coefficient 0..1. The SDK has no Wet kind, so wet asphalt is Asphalt with a lower FrictionScale (no SDK change).
    /// The TestRig fixture uses only FrictionScale (traction cap mu * FrictionScale * load); RollingResistance is carried and verified but not used by it.
    /// </summary>
    public sealed class PgSurface
    {
        public readonly string Id;
        public readonly SurfaceKind Kind;
        public readonly float FrictionScale, RollingResistance;
        public readonly string Note;

        PgSurface(string id, SurfaceKind kind, float friction, float rolling, string note)
        {
            Id = id; Kind = kind; FrictionScale = friction; RollingResistance = rolling; Note = note;
        }

        public static readonly PgSurface Dry = new PgSurface("dry_asphalt", SurfaceKind.Asphalt, 1.0f, 0.012f, "reference surface; tyre-road friction about 0.9-1.0, rolling resistance coefficient 0.010-0.015");
        public static readonly PgSurface Wet = new PgSurface("wet_asphalt", SurfaceKind.Asphalt, 0.7f, 0.012f, "Asphalt kind with FrictionScale 0.7 (brief default; wet tarmac typically 0.6-0.7 of dry)");
        public static readonly PgSurface Gravel = new PgSurface("gravel", SurfaceKind.Gravel, 0.6f, 0.050f, "loose gravel; friction about 0.5-0.6 of dry, rolling resistance 0.04-0.06");
        public static readonly PgSurface Grass = new PgSurface("grass", SurfaceKind.Grass, 0.45f, 0.080f, "short grass on soil; friction 0.3-0.5 of dry, rolling resistance 0.06-0.10");
        public static readonly PgSurface[] All = { Dry, Wet, Gravel, Grass };

        public SurfaceInfo ToInfo() { return new SurfaceInfo { Kind = Kind, FrictionScale = FrictionScale, RollingResistance = RollingResistance }; }

        public void Apply(SurfaceTag tag) { tag.kind = Kind; tag.frictionScale = FrictionScale; tag.rollingResistance = RollingResistance; }

        public static PgSurface ById(string id)
        {
            foreach (PgSurface s in All) if (s.Id == id) return s;
            return null;
        }
    }

    /// <summary>
    /// The closed circuit centre line, defined in code (a turtle path: straights and arcs, heading 0 = +Z, positive turns go right = +X, 1 unit = 1 m, ADR-021).
    /// Two straights ("Closing_A", "Closing_B", on perpendicular headings) are solved so that the lap ends exactly where it started.
    /// </summary>
    public sealed class PgTrack
    {
        public struct Seg
        {
            public string Name;
            public char Kind;           // 'S' straight, 'L' / 'R' arc
            public float Radius, AngleRad, Length, S0;
            public Vector2 P0;
            public float Psi0, Sign;    // Sign: +1 right, -1 left (arcs)
        }

        struct Def
        {
            public char Kind; public float A, Deg; public string Name;
            public Def(char kind, float a, float deg, string name) { Kind = kind; A = a; Deg = deg; Name = name; }
        }

        // 'F' = free straight, length solved for closure
        static readonly Def[] Plan =
        {
            new Def('S', 61, 0, "Pad_Run"),
            new Def('R', 30, 90, "Corner_R1"),
            new Def('S', 119, 0, "Hill_Straight"),
            new Def('R', 17, 90, "Roundabout_Quarter"),
            new Def('S', 133, 0, "Bump_Straight"),
            new Def('R', 30, 90, "Corner_R2"),
            new Def('S', 42, 0, "SBend_Entry"),
            new Def('L', 30, 90, "Corner_L1"),
            new Def('S', 75, 0, "Wet_Straight"),
            new Def('R', 30, 90, "Corner_R3"),
            new Def('S', 81, 0, "Gravel_Straight"),
            new Def('R', 12, 180, "Hairpin"),
            new Def('F', 0, 0, "Closing_A"),
            new Def('L', 30, 90, "Corner_L2"),
            new Def('F', 0, 0, "Closing_B"),
            new Def('S', 52, 0, "Run_In"),
        };

        public const int SegPadRun = 0, SegCornerR1 = 1, SegHill = 2, SegRoundabout = 3, SegBumps = 4, SegCornerR2 = 5, SegSBend = 6, SegCornerL1 = 7,
            SegWet = 8, SegCornerR3 = 9, SegGravel = 10, SegHairpin = 11, SegCornerL2 = 13;

        public readonly List<Seg> Segs = new List<Seg>();
        public float Length { get; private set; }
        public float ClosingA { get; private set; }
        public float ClosingB { get; private set; }
        public float ClosureErrorM { get; private set; }

        static Vector2 Advance(Vector2 p, float psi, char kind, float r, float ang, float len, out float psiEnd)
        {
            if (kind == 'S') { psiEnd = psi; return p + new Vector2(Mathf.Sin(psi), Mathf.Cos(psi)) * len; }
            float sign = kind == 'R' ? 1f : -1f;
            psiEnd = psi + sign * ang;
            return new Vector2(p.x + sign * r * (Mathf.Cos(psi) - Mathf.Cos(psiEnd)), p.y + sign * r * (Mathf.Sin(psiEnd) - Mathf.Sin(psi)));
        }

        public static PgTrack Build()
        {
            var t = new PgTrack();
            float[] free = { 0f, 0f };
            Vector2 end = t.Walk(free, null, out float h1, out float h2, out _);
            // a * d1 + b * d2 = -end, d = (sin psi, cos psi)
            var d1 = new Vector2(Mathf.Sin(h1), Mathf.Cos(h1));
            var d2 = new Vector2(Mathf.Sin(h2), Mathf.Cos(h2));
            float det = d1.x * d2.y - d1.y * d2.x;
            if (Mathf.Abs(det) < 1e-4f) throw new InvalidOperationException("closing straights are parallel");
            free[0] = (-end.x * d2.y + end.y * d2.x) / det;
            free[1] = (-d1.x * end.y + d1.y * end.x) / det;
            if (free[0] < 5f || free[1] < 5f) throw new InvalidOperationException("closing straights are not positive: " + free[0] + ", " + free[1]);
            t.ClosingA = free[0]; t.ClosingB = free[1];
            Vector2 end2 = t.Walk(free, t.Segs, out _, out _, out float length);
            t.Length = length;
            t.ClosureErrorM = end2.magnitude;
            if (t.ClosureErrorM > 0.05f) throw new InvalidOperationException("track does not close: " + end2);
            return t;
        }

        Vector2 Walk(float[] free, List<Seg> into, out float headingA, out float headingB, out float length)
        {
            Vector2 p = Vector2.zero;
            float psi = 0f, s = 0f;
            int f = 0;
            headingA = headingB = 0f;
            foreach (Def d in Plan)
            {
                float len = d.Kind == 'S' ? d.A : d.Kind == 'F' ? free[f] : d.A * d.Deg * Mathf.Deg2Rad;
                if (d.Kind == 'F') { if (f == 0) headingA = psi; else headingB = psi; f++; }
                char kind = d.Kind == 'F' ? 'S' : d.Kind;
                float ang = kind == 'S' ? 0f : d.Deg * Mathf.Deg2Rad;
                into?.Add(new Seg { Name = d.Name, Kind = kind, Radius = d.A, AngleRad = ang, Length = len, S0 = s, P0 = p, Psi0 = psi, Sign = kind == 'R' ? 1f : kind == 'L' ? -1f : 0f });
                p = Advance(p, psi, kind, d.A, ang, len, out psi);
                s += len;
            }
            length = s;
            return p;
        }

        public int SegmentAt(float s)
        {
            for (int i = Segs.Count - 1; i >= 0; i--) if (s >= Segs[i].S0) return i;
            return 0;
        }

        /// <summary>Position (x, z) and heading (radians, 0 = +Z, clockwise) at arc length s (wrapped into 0..Length).</summary>
        public void Sample(float s, out Vector2 pos, out float psi)
        {
            s = Mathf.Repeat(s, Length);
            Seg g = Segs[SegmentAt(s)];
            float u = s - g.S0;
            if (g.Kind == 'S')
            {
                psi = g.Psi0;
                pos = g.P0 + new Vector2(Mathf.Sin(g.Psi0), Mathf.Cos(g.Psi0)) * u;
                return;
            }
            float psiS = g.Psi0 + g.Sign * (u / g.Radius);
            psi = psiS;
            pos = new Vector2(g.P0.x + g.Sign * g.Radius * (Mathf.Cos(g.Psi0) - Mathf.Cos(psiS)), g.P0.y + g.Sign * g.Radius * (Mathf.Sin(psiS) - Mathf.Sin(g.Psi0)));
        }

        public static Vector2 Dir(float psi) { return new Vector2(Mathf.Sin(psi), Mathf.Cos(psi)); }

        /// <summary>Centre of the arc of an arc segment.</summary>
        public Vector2 ArcCentre(int seg)
        {
            Seg g = Segs[seg];
            Vector2 right = new Vector2(Mathf.Cos(g.Psi0), -Mathf.Sin(g.Psi0));
            return g.P0 + right * (g.Sign * g.Radius);
        }
    }

    /// <summary>Height of the road centre line along the track: a hill (vertical curves, 10 % slopes) and the bump section (ridges + one large bump). Everything else is flat.</summary>
    public sealed class PgElevation
    {
        public const float HillSlope = 0.10f;
        public const float HillRampIn = 6f, HillUp = 20f, HillCrest = 24f, HillDown = 20f, HillRampOut = 6f;
        public const float HillLength = HillRampIn + HillUp + HillCrest + HillDown + HillRampOut;
        public const int RidgeCount = 8;
        public const float RidgeSpacing = 6f, RidgeHeight = 0.06f, RidgeWidth = 0.6f;
        public const float BigBumpGap = 12f, BigBumpHeight = 0.14f, BigBumpWidth = 3f;
        const float HillStep = 0.05f;

        public readonly float HillStart, RidgeFirst, BigBumpCentre, BumpZoneStart, BumpZoneEnd;
        readonly float[] _hill;

        public PgElevation(PgTrack track)
        {
            HillStart = track.Segs[PgTrack.SegHill].S0 + 4f;
            RidgeFirst = track.Segs[PgTrack.SegBumps].S0 + 15f;
            BigBumpCentre = RidgeFirst + (RidgeCount - 1) * RidgeSpacing + BigBumpGap;
            BumpZoneStart = RidgeFirst - 1.5f;
            BumpZoneEnd = BigBumpCentre + BigBumpWidth * 0.5f + 1.5f;
            int n = Mathf.RoundToInt(HillLength / HillStep);
            _hill = new float[n + 1];
            float h = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = (i + 0.5f) * HillStep;
                h += HillSlopeAt(u) * HillStep;
                _hill[i + 1] = h;
            }
        }

        public static float HillSlopeAt(float u)
        {
            if (u < HillRampIn) return HillSlope * u / HillRampIn;
            u -= HillRampIn;
            if (u < HillUp) return HillSlope;
            u -= HillUp;
            if (u < HillCrest) return HillSlope - 2f * HillSlope * u / HillCrest;
            u -= HillCrest;
            if (u < HillDown) return -HillSlope;
            u -= HillDown;
            if (u < HillRampOut) return -HillSlope * (1f - u / HillRampOut);
            return 0f;
        }

        public float RidgeCentre(int k) { return RidgeFirst + k * RidgeSpacing; }

        public bool InFineZone(float s) { return s >= BumpZoneStart && s <= BumpZoneEnd; }

        static float Hump(float s, float centre, float width, float height)
        {
            float d = s - centre;
            if (Mathf.Abs(d) >= width * 0.5f) return 0f;
            return height * Mathf.Cos(Mathf.PI * d / width);
        }

        public float HeightAt(float s)
        {
            float y = 0f;
            float u = s - HillStart;
            if (u > 0f && u < HillLength)
            {
                float f = u / HillStep;
                int i = Mathf.Min((int)f, _hill.Length - 2);
                y += Mathf.Lerp(_hill[i], _hill[i + 1], f - i);
            }
            if (s >= BumpZoneStart && s <= BumpZoneEnd)
            {
                for (int k = 0; k < RidgeCount; k++) y += Hump(s, RidgeCentre(k), RidgeWidth, RidgeHeight);
                y += Hump(s, BigBumpCentre, BigBumpWidth, BigBumpHeight);
            }
            return y;
        }

        /// <summary>Slope (dy/ds) by central difference.</summary>
        public float SlopeAt(float s, float h = 0.1f) { return (HeightAt(s + h) - HeightAt(s - h)) / (2f * h); }
    }

    public sealed class PgSection
    {
        public string Name;
        public float S0, S1;
        public PgSurface Surface;
    }

    /// <summary>An axis-aligned box in the world (flat patches, the pad, barriers). Wall boxes get a WallMarker; others a SurfaceTag.</summary>
    public sealed class PgBox
    {
        public string Name, Material;
        public Vector2 Centre, Size;
        public float TopY, Height;
        public PgSurface Surface;
        public bool Wall;
    }

    public sealed class PgMarker
    {
        public string Name, Element, Surface;
        public Vector3 Position;
        public float YawDeg, PitchDeg;
        public Quaternion Rotation => Quaternion.Euler(-PitchDeg, YawDeg, 0f);
    }

    public sealed class PgCheckpoint
    {
        public string Name;
        public float S;
        public Vector3 Position;       // ground point on the centre line
        public float YawDeg, PitchDeg;
        public Quaternion Rotation => Quaternion.Euler(-PitchDeg, YawDeg, 0f);
    }

    /// <summary>
    /// Complete definition of the RG-036 playground. Everything (geometry, surfaces, markers, checkpoints, drop points, expectations) is generated from this one
    /// class; the world builder, the game session, the tests and the report all read it, so nothing is hand-edited elsewhere.
    /// Layout (x east, z north, y up, spawn at the origin heading north): a 120 x 115 m asphalt pad with the spawn, brake lanes, a split-friction patch, a gravel patch and a
    /// concrete barrier; a 998 m closed circuit leaves the pad north, with a right corner, a hill (10 %), a roundabout (island with kerb, quarter of the ring driven),
    /// a bump section, a right corner, an S-bend (left), a wet strip, a right corner, a gravel strip, a hairpin, a left corner and the run-in back to the pad.
    /// </summary>
    public sealed class PlaygroundSpec
    {
        public const float RoadHalfWidth = 6f;
        public const float RoadYOffset = 0.004f;    // the road surface is 4 mm above the pad / ground so the ray never sees two equal-height colliders
        public const float SlabTop = -0.02f;
        public const float IslandRadius = 11f, KerbHeight = 0.12f, RingRadius = 17f;
        public const float FallResetY = -5f;

        public PgTrack Track;
        public PgElevation Elevation;
        public readonly List<PgSection> Sections = new List<PgSection>();
        public readonly List<PgBox> Boxes = new List<PgBox>();
        public readonly List<PgMarker> Markers = new List<PgMarker>();
        public readonly List<PgCheckpoint> Checkpoints = new List<PgCheckpoint>();
        public PgCheckpoint StartFinish;
        public Vector2 IslandCentre;
        public float PadMinX = -60f, PadMaxX = 60f, PadMinZ = -40f, PadMaxZ = 75f;
        public Vector2 HairpinCentre;
        public float RingExtraStartS;     // arc length at which the driven quarter ring ends (the unused three quarters start there)
        public string LayoutHash;

        // Names of the markers used by tests
        public static readonly string[] DropMarkers =
        {
            "Marker_Pad_Flat_A", "Marker_Pad_Flat_B", "Marker_Hill_Up", "Marker_Hill_Crest", "Marker_Hill_Down", "Marker_Bump_Between", "Marker_Bump_Ridge",
            "Marker_Bump_Big", "Marker_Roundabout_Ring", "Marker_Roundabout_Island_Top", "Marker_Roundabout_Kerb", "Marker_Surface_RoadWet", "Marker_Surface_RoadGravel",
            "Marker_Surface_Wet", "Marker_Surface_Gravel", "Marker_Surface_Grass", "Marker_Hairpin_Apex",
        };

        /// <summary>Patches for the SurfaceInfo test: patch name, marker to place the car on, expected surface.</summary>
        public static readonly string[][] SurfacePatches =
        {
            new[] { "pad_dry", "Marker_Surface_Dry", "dry_asphalt" },
            new[] { "lab_wet", "Marker_Surface_Wet", "wet_asphalt" },
            new[] { "lab_gravel", "Marker_Surface_Gravel", "gravel" },
            new[] { "grass_field", "Marker_Surface_Grass", "grass" },
            new[] { "road_dry", "Marker_Surface_RoadDry", "dry_asphalt" },
            new[] { "road_wet", "Marker_Surface_RoadWet", "wet_asphalt" },
            new[] { "road_gravel", "Marker_Surface_RoadGravel", "gravel" },
            new[] { "ring_dry", "Marker_Roundabout_Ring", "dry_asphalt" },
            new[] { "island_top", "Marker_Roundabout_Island_Top", "grass" },
        };

        public PgMarker Marker(string name)
        {
            foreach (PgMarker m in Markers) if (m.Name == name) return m;
            throw new KeyNotFoundException("marker " + name);
        }

        public static PlaygroundSpec Create()
        {
            var sp = new PlaygroundSpec();
            sp.Track = PgTrack.Build();
            sp.Elevation = new PgElevation(sp.Track);
            sp.Define();
            return sp;
        }

        // -------------------------------------------------------------- definition

        float SegMid(int seg) { PgTrack.Seg g = Track.Segs[seg]; return g.S0 + g.Length * 0.5f; }

        void AddPathMarker(string name, float s, string element, string surface, float lateral = 0f)
        {
            Track.Sample(s, out Vector2 p, out float psi);
            Vector2 right = new Vector2(Mathf.Cos(psi), -Mathf.Sin(psi));
            p += right * lateral;
            float slope = Elevation.SlopeAt(s);
            Markers.Add(new PgMarker
            {
                Name = name, Element = element, Surface = surface,
                Position = new Vector3(p.x, Elevation.HeightAt(s) + RoadYOffset, p.y), YawDeg = psi * Mathf.Rad2Deg, PitchDeg = Mathf.Atan(slope) * Mathf.Rad2Deg,
            });
        }

        void AddFlatMarker(string name, float x, float z, float yawDeg, float y, string element, string surface)
        {
            Markers.Add(new PgMarker { Name = name, Element = element, Surface = surface, Position = new Vector3(x, y, z), YawDeg = yawDeg });
        }

        void AddBox(string name, float cx, float cz, float sx, float sz, float topY, float thickness, PgSurface surface, string material)
        {
            Boxes.Add(new PgBox { Name = name, Centre = new Vector2(cx, cz), Size = new Vector2(sx, sz), TopY = topY, Height = thickness, Surface = surface, Material = material });
        }

        void Define()
        {
            PgTrack tr = Track;
            PgElevation el = Elevation;
            string dry = PgSurface.Dry.Id, wet = PgSurface.Wet.Id, gravel = PgSurface.Gravel.Id, grass = PgSurface.Grass.Id;

            // ---- road sections (surface per arc-length range)
            float wetA = tr.Segs[PgTrack.SegWet].S0 + 10f, wetB = wetA + 55f;
            float gravA = tr.Segs[PgTrack.SegGravel].S0 + 10f, gravB = gravA + 55f;
            Sections.Add(new PgSection { Name = "Road_A_dry", S0 = 0f, S1 = wetA, Surface = PgSurface.Dry });
            Sections.Add(new PgSection { Name = "Road_Wet", S0 = wetA, S1 = wetB, Surface = PgSurface.Wet });
            Sections.Add(new PgSection { Name = "Road_B_dry", S0 = wetB, S1 = gravA, Surface = PgSurface.Dry });
            Sections.Add(new PgSection { Name = "Road_Gravel", S0 = gravA, S1 = gravB, Surface = PgSurface.Gravel });
            Sections.Add(new PgSection { Name = "Road_C_dry", S0 = gravB, S1 = tr.Length, Surface = PgSurface.Dry });

            // ---- roundabout geometry (the circuit drives a quarter of the ring; the rest of the ring is built as an extra drivable arc)
            IslandCentre = tr.ArcCentre(PgTrack.SegRoundabout);
            RingExtraStartS = tr.Segs[PgTrack.SegRoundabout].S0 + tr.Segs[PgTrack.SegRoundabout].Length;
            HairpinCentre = tr.ArcCentre(PgTrack.SegHairpin);

            // ---- boxes
            AddBox("Slab_Grass", 50f, -75f, 500f, 550f, SlabTop, 1f, PgSurface.Grass, "grass");
            AddBox("Pad", (PadMinX + PadMaxX) * 0.5f, (PadMinZ + PadMaxZ) * 0.5f, PadMaxX - PadMinX, PadMaxZ - PadMinZ, 0f, 1f, PgSurface.Dry, "dry");
            AddBox("Lab_Wet_Brake", -40f, -18f, 8f, 40f, 0.01f, 0.5f, PgSurface.Wet, "wet");
            AddBox("Lab_Wet_Split", 37f, -18f, 6f, 40f, 0.01f, 0.5f, PgSurface.Wet, "wet");
            AddBox("Lab_Gravel", -21f, -28f, 14f, 20f, 0.02f, 0.5f, PgSurface.Gravel, "gravel");
            Boxes.Add(new PgBox { Name = "Barrier_Main", Centre = new Vector2(-35f, 50f), Size = new Vector2(24f, 1.2f), TopY = 1.0f, Height = 1.0f, Material = "wall_b", Wall = true });

            // ---- markers: spawn, pad, lab
            AddPathMarker("Marker_Spawn", 0f, "spawn", dry);
            AddPathMarker("Marker_Start_Finish", 0f, "start_finish", dry);
            AddFlatMarker("Marker_Pad_Flat_A", 30f, 20f, 0f, 0f, "flat_area", dry);
            AddFlatMarker("Marker_Pad_Flat_B", -15f, 60f, 0f, 0f, "flat_area", dry);
            AddFlatMarker("Marker_Surface_Dry", 20f, 30f, 0f, 0f, "surface_dry", dry);
            AddFlatMarker("Marker_Surface_Wet", -40f, -18f, 0f, 0.01f, "surface_wet", wet);
            AddFlatMarker("Marker_Surface_Gravel", -21f, -28f, 0f, 0.02f, "surface_gravel", gravel);
            AddFlatMarker("Marker_Surface_Grass", -90f, 0f, 0f, SlabTop, "surface_grass", grass);
            AddFlatMarker("Marker_Surface_Straddle", 40f, -17f, 0f, 0.01f, "surface_split_wet_left_dry_right", wet + "|" + dry);
            AddFlatMarker("Marker_Brake_Dry_Start", -50f, -34f, 0f, 0f, "brake_lane_dry", dry);
            AddFlatMarker("Marker_Brake_Wet_Start", -40f, -34f, 0f, 0.01f, "brake_lane_wet", wet);
            AddFlatMarker("Marker_Barrier_Approach", -35f, 28f, 0f, 0f, "barrier_approach", dry);
            AddFlatMarker("Marker_Barrier_Main", -35f, 50f, 0f, 0f, "barrier", dry);

            // ---- markers: corners
            AddPathMarker("Marker_Corner_R1", SegMid(PgTrack.SegCornerR1), "corner_right_90", dry);
            AddPathMarker("Marker_Corner_R2", SegMid(PgTrack.SegCornerR2), "corner_right_90", dry);
            AddPathMarker("Marker_Corner_L1", SegMid(PgTrack.SegCornerL1), "corner_left_90", dry);
            AddPathMarker("Marker_Corner_R3", SegMid(PgTrack.SegCornerR3), "corner_right_90", dry);
            AddPathMarker("Marker_Corner_L2", SegMid(PgTrack.SegCornerL2), "corner_left_90", dry);
            AddPathMarker("Marker_Hairpin_Apex", SegMid(PgTrack.SegHairpin), "hairpin_right_180", dry);

            // ---- markers: hill
            float h0 = el.HillStart;
            AddPathMarker("Marker_Hill_Start", h0, "hill", dry);
            AddPathMarker("Marker_Hill_Up", h0 + PgElevation.HillRampIn + 10f, "hill_upslope_10pct", dry);
            AddPathMarker("Marker_Hill_Crest", h0 + PgElevation.HillRampIn + PgElevation.HillUp + PgElevation.HillCrest * 0.5f, "hill_crest", dry);
            AddPathMarker("Marker_Hill_Down", h0 + PgElevation.HillRampIn + PgElevation.HillUp + PgElevation.HillCrest + 10f, "hill_downslope_10pct", dry);
            AddPathMarker("Marker_Hill_End", h0 + PgElevation.HillLength, "hill", dry);

            // ---- markers: bumps
            AddPathMarker("Marker_Bumps_Start", el.RidgeFirst - 8f, "bump_section", dry);
            AddPathMarker("Marker_Bump_Ridge", el.RidgeCentre(3), "bump_ridge_top", dry);
            AddPathMarker("Marker_Bump_Between", el.RidgeCentre(3) + PgElevation.RidgeSpacing * 0.5f, "bump_between_ridges", dry);
            AddPathMarker("Marker_Bump_Big", el.BigBumpCentre, "bump_large", dry);
            AddPathMarker("Marker_Bumps_End", el.BumpZoneEnd + 6f, "bump_section", dry);

            // ---- markers: roundabout
            AddFlatMarker("Marker_Roundabout_Center", IslandCentre.x, IslandCentre.y, 0f, KerbHeight, "roundabout_centre", grass);
            AddFlatMarker("Marker_Roundabout_Island_Top", IslandCentre.x, IslandCentre.y, 0f, KerbHeight, "roundabout_island_top", grass);
            // west side of the ring (the unused three quarters): ring flows clockwise, so the car heads north there; the kerb marker straddles the kerb edge
            AddFlatMarker("Marker_Roundabout_Ring", IslandCentre.x - RingRadius, IslandCentre.y, 0f, RoadYOffset, "roundabout_ring", dry);
            AddFlatMarker("Marker_Roundabout_Kerb", IslandCentre.x - IslandRadius, IslandCentre.y, 0f, RoadYOffset, "roundabout_kerb_edge", dry + "|" + grass);
            AddPathMarker("Marker_Roundabout_Entry", tr.Segs[PgTrack.SegRoundabout].S0 - 6f, "roundabout", dry);

            // ---- markers: surfaces on the road
            AddPathMarker("Marker_Surface_RoadDry", tr.Segs[PgTrack.SegSBend].S0 + 20f, "surface_road_dry", dry);
            AddPathMarker("Marker_Surface_RoadWet", (wetA + wetB) * 0.5f, "surface_road_wet", wet);
            AddPathMarker("Marker_Surface_RoadGravel", (gravA + gravB) * 0.5f, "surface_road_gravel", gravel);

            // ---- checkpoints (reset points)
            float[] cps = { 100f, 240f, 380f, 450f, 610f, 720f, 800f, 900f };
            for (int i = 0; i < cps.Length; i++)
            {
                tr.Sample(cps[i], out Vector2 p, out float psi);
                var cp = new PgCheckpoint
                {
                    Name = "Marker_Checkpoint_" + (i + 1), S = cps[i], Position = new Vector3(p.x, el.HeightAt(cps[i]) + RoadYOffset, p.y), YawDeg = psi * Mathf.Rad2Deg,
                    PitchDeg = Mathf.Atan(el.SlopeAt(cps[i])) * Mathf.Rad2Deg,
                };
                Checkpoints.Add(cp);
                Markers.Add(new PgMarker { Name = cp.Name, Element = "checkpoint", Surface = dry, Position = cp.Position, YawDeg = cp.YawDeg, PitchDeg = cp.PitchDeg });
            }
            PgMarker sf = Marker("Marker_Start_Finish");
            StartFinish = new PgCheckpoint { Name = sf.Name, S = 0f, Position = sf.Position, YawDeg = sf.YawDeg, PitchDeg = sf.PitchDeg };

            LayoutHash = ComputeHash();
        }

        // -------------------------------------------------------------- derived data

        /// <summary>Arc-length stations for a road piece: 2 m apart, 0.1 m inside the bump zone (the ridges are 0.6 m wide).</summary>
        public List<float> Stations(float a, float b)
        {
            var list = new List<float>();
            float s = a;
            list.Add(s);
            while (s < b - 1e-4f)
            {
                float step = 2f;
                if (Elevation.InFineZone(s + 1e-4f)) step = 0.1f;
                else if (s < Elevation.BumpZoneStart && s + step > Elevation.BumpZoneStart) step = Elevation.BumpZoneStart - s;
                s = Mathf.Min(s + step, b);
                list.Add(s);
            }
            return list;
        }

        /// <summary>Centre-line polyline for the PathBot, in the TestCircuit data layout (points about 2 m apart, closed loop, per-point target speed).</summary>
        public TestCircuit ToCircuit(float lateralAccel = 4.5f, float brakeDecel = 3.5f, float maxSpeed = 16f, float minSpeed = 5f)
        {
            PgTrack tr = Track;
            int n = Mathf.RoundToInt(tr.Length / TestCircuit.Ds);
            var c = new TestCircuit { P = new Vector2[n], T = new Vector2[n], S = new float[n], TargetSpeed = new float[n], Length = tr.Length };
            var psis = new float[n];
            for (int i = 0; i < n; i++)
            {
                float s = i * tr.Length / n;
                tr.Sample(s, out Vector2 p, out float psi);
                c.P[i] = p; c.S[i] = s; psis[i] = psi; c.T[i] = PgTrack.Dir(psi);
                c.Min = i == 0 ? p : Vector2.Min(c.Min, p);
                c.Max = i == 0 ? p : Vector2.Max(c.Max, p);
            }
            float ds = tr.Length / n;
            var kappa = new float[n];
            for (int i = 0; i < n; i++)
            {
                float turn = Mathf.Abs(Mathf.DeltaAngle(psis[(i + n - 1) % n] * Mathf.Rad2Deg, psis[(i + 1) % n] * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
                kappa[i] = turn / (2f * ds);
            }
            for (int i = 0; i < n; i++)
            {
                float k = 0f;
                for (int j = -4; j <= 4; j++) k = Mathf.Max(k, kappa[(i + j + n) % n]);
                float v = k < 1e-4f ? maxSpeed : Mathf.Clamp(Mathf.Sqrt(lateralAccel / k), minSpeed, maxSpeed);
                float s = c.S[i];
                if (s >= Elevation.BumpZoneStart - 2f && s <= Elevation.BumpZoneEnd + 2f) v = Mathf.Min(v, 6.5f);                  // ridges and the large bump
                if (s >= Elevation.HillStart && s <= Elevation.HillStart + PgElevation.HillLength) v = Mathf.Min(v, 12f);          // hill and crest
                foreach (PgSection sec in Sections) if (sec.Surface != PgSurface.Dry && s >= sec.S0 - 4f && s <= sec.S1) v = Mathf.Min(v, 10f);   // less grip
                c.TargetSpeed[i] = v;
            }
            for (int pass = 0; pass < 2 * n; pass++)
            {
                int i = (n - 1 - pass % n + n) % n;
                int nxt = (i + 1) % n;
                float allowed = Mathf.Sqrt(c.TargetSpeed[nxt] * c.TargetSpeed[nxt] + 2f * brakeDecel * ds);
                if (c.TargetSpeed[i] > allowed) c.TargetSpeed[i] = allowed;
            }
            return c;
        }

        /// <summary>Spawn / reset pose of a marker with the car origin at its static ride height (staticY is negative, TestRig compression).</summary>
        public static void Pose(PgMarker m, float staticY, out Vector3 pos, out Quaternion rot)
        {
            rot = m.Rotation;
            pos = m.Position + (rot * Vector3.up) * staticY;
        }

        public static void Pose(PgCheckpoint c, float staticY, out Vector3 pos, out Quaternion rot)
        {
            rot = c.Rotation;
            pos = c.Position + (rot * Vector3.up) * staticY;
        }

        string ComputeHash()
        {
            var sb = new StringBuilder();
            CultureInfo ci = CultureInfo.InvariantCulture;
            foreach (PgTrack.Seg g in Track.Segs) sb.Append(g.Name).Append(g.Kind).Append(g.Radius.ToString("F3", ci)).Append(g.Length.ToString("F3", ci)).Append(';');
            sb.Append(PgElevation.HillLength).Append(PgElevation.HillSlope).Append(PgElevation.RidgeCount).Append(PgElevation.RidgeHeight).Append(PgElevation.BigBumpHeight).Append(';');
            foreach (PgSection s in Sections) sb.Append(s.Name).Append(s.S0.ToString("F2", ci)).Append(s.S1.ToString("F2", ci)).Append(s.Surface.Id).Append(';');
            foreach (PgBox b in Boxes) sb.Append(b.Name).Append(b.Centre.x.ToString("F2", ci)).Append(b.Centre.y.ToString("F2", ci)).Append(b.Size.x.ToString("F2", ci)).Append(b.Size.y.ToString("F2", ci)).Append(b.TopY.ToString("F3", ci)).Append(';');
            foreach (PgMarker m in Markers) sb.Append(m.Name).Append(m.Position.x.ToString("F2", ci)).Append(m.Position.y.ToString("F3", ci)).Append(m.Position.z.ToString("F2", ci)).Append(m.YawDeg.ToString("F1", ci)).Append(';');
            foreach (PgSurface s in PgSurface.All) sb.Append(s.Id).Append(s.FrictionScale).Append(s.RollingResistance).Append(';');
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder();
                for (int i = 0; i < 8; i++) hex.Append(h[i].ToString("x2"));
                return hex.ToString();
            }
        }
    }
}
