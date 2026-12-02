using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WhatIf.Workshop.Client
{
    /// <summary>One flat-colour material per element type (WI-015: low-poly, "jeden materiál na typ"). Built at run time from one shader reference serialized in the scene.</summary>
    public sealed class WorkshopMaterials
    {
        public readonly Material Slab, Ceiling, Column, Core, DoorPanel, DoorFrame, Stair, Facade, Ground, Asphalt, Barrier, Pit, Walkway;
        public readonly Material Tire, Guardrail, TyreStripeRed, TyreStripeWhite, BridgeDeck;

        public WorkshopMaterials(
            Shader shader,
            Material tire = null,
            Material guardrail = null,
            Material stripeRed = null,
            Material stripeWhite = null,
            Material bridgeDeck = null)
        {
            Slab = Make(shader, new Color(0.55f, 0.55f, 0.57f));
            Ceiling = Make(shader, new Color(0.82f, 0.82f, 0.84f));
            Column = Make(shader, new Color(0.72f, 0.72f, 0.74f));
            Core = Make(shader, new Color(0.42f, 0.48f, 0.58f));
            DoorPanel = Make(shader, new Color(0.16f, 0.17f, 0.20f));
            DoorFrame = Make(shader, new Color(0.95f, 0.62f, 0.10f));
            Stair = Make(shader, new Color(0.25f, 0.65f, 0.35f));
            Facade = Make(shader, new Color(0.62f, 0.70f, 0.78f));
            Ground = Make(shader, new Color(0.30f, 0.42f, 0.28f));
            Asphalt = Make(shader, new Color(0.18f, 0.19f, 0.21f));
            Barrier = Make(shader, new Color(0.82f, 0.24f, 0.18f));
            Pit = Make(shader, new Color(0.36f, 0.42f, 0.50f));
            Walkway = Make(shader, new Color(0.88f, 0.78f, 0.28f));

            // Clone tire.mat so instancing can be enabled without mutating the read-only asset in Assets/Materials/Car/.
            Tire = tire != null ? new Material(tire) { enableInstancing = true } : Make(shader, new Color(0.10f, 0.10f, 0.11f));
            Guardrail = guardrail != null ? guardrail : Make(shader, new Color(0.72f, 0.74f, 0.77f), 0.75f, 0.55f);
            TyreStripeRed = stripeRed != null ? stripeRed : Make(shader, new Color(0.82f, 0.16f, 0.14f));
            TyreStripeWhite = stripeWhite != null ? stripeWhite : Make(shader, new Color(0.90f, 0.90f, 0.90f));
            BridgeDeck = bridgeDeck != null ? bridgeDeck : Make(shader, new Color(0.46f, 0.48f, 0.52f));
        }

        static Material Make(Shader s, Color c, float metallic = 0f, float smoothness = 0f)
        {
            var m = new Material(s);
            // URP/Lit property names; harmless when a property does not exist on the shader.
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            return m;
        }
    }

    /// <summary>Accumulates axis-aligned boxes into one mesh (flat normals, 24 vertices per box).</summary>
    sealed class BoxMesh
    {
        readonly List<Vector3> _v = new List<Vector3>();
        readonly List<Vector3> _n = new List<Vector3>();
        readonly List<int> _t = new List<int>();

        public int Count { get; private set; }

        public void Box(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            if (x1 <= x0 || y1 <= y0 || z1 <= z0) return;
            Count++;
            Face(new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.back);
            Face(new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.forward);
            Face(new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.left);
            Face(new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.right);
            Face(new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), Vector3.up);
            Face(new Vector3(x0, y0, z1), new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), Vector3.down);
        }

        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            int i = _v.Count;
            _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
            for (int k = 0; k < 4; k++) _n.Add(n);
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2); _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
        }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(_v); m.SetNormals(_n); m.SetTriangles(_t, 0);
            m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>
    /// Builds ONE floor of the Workshop building from its FloorDef + building header (WI-015). Teleport elevator => only the current floor exists; the previous
    /// one is destroyed before the next is built. Coordinates are the building's: x east, z north, y = floor.elevation (slab TOP at elevation, feet stand on it).
    /// Shown: slab, ceiling slab, columns, solid core, elevator doors (dark panel + orange frame), stair doors (green frame), perimeter facade with a window band.
    /// Slots are not drawn (not part of the ticket's bare floor).
    /// </summary>
    public static class FloorBuilder
    {
        public const float DoorWidth = 2.0f, DoorHeight = 2.4f, FrameThickness = 0.30f, FrameDepth = 0.12f;   // návrh, nezměřeno (vizuální rozměry dveří)
        public const float FacadeThickness = 0.3f, WindowSill = 1.0f, WindowHeadroom = 1.0f;

        public static GameObject Build(BuildingDef header, FloorDef floor, WorkshopMaterials mats, KartTrackDef track = null)
        {
            var root = new GameObject("Floor " + floor.index + " (" + floor.bandId + ")");
            float W = (float)header.width, D = (float)header.depth;
            float e = (float)floor.elevation, h = (float)floor.height;
            float slab = (float)(floor.slabThickness > 0 ? floor.slabThickness : header.slabThickness);
            float top = e + h - slab;   // underside of the ceiling slab

            var slabM = new BoxMesh(); slabM.Box(0, e - slab, 0, W, e, D);
            var ceilM = new BoxMesh(); ceilM.Box(0, top, 0, W, e + h, D);
            var colM = new BoxMesh();
            if (floor.columns != null)
                foreach (var c in floor.columns)
                {
                    float hs = (float)c.size * 0.5f, cx = (float)c.x, cz = (float)c.z;
                    colM.Box(cx - hs, e, cz - hs, cx + hs, top, cz + hs);
                }
            var coreM = new BoxMesh(); var panelM = new BoxMesh(); var frameM = new BoxMesh(); var stairM = new BoxMesh();
            var core = header.core;
            if (core != null)
            {
                coreM.Box((float)core.x, e, (float)core.z, (float)(core.x + core.width), top, (float)(core.z + core.depth));
                foreach (var s in core.shafts)
                    Door(s, e, s.kind == ShaftKinds.Elevator ? panelM : null, s.kind == ShaftKinds.Elevator ? frameM : stairM);
            }
            // facade: sill strip and lintel strip around the perimeter, the window band in between stays open (collider closes it)
            var facM = new BoxMesh();
            float t = FacadeThickness, sillTop = e + WindowSill, lintel = Mathf.Max(sillTop + 0.5f, top - WindowHeadroom);
            foreach (var band in new[] { new Vector2(e, sillTop), new Vector2(lintel, top) })
            {
                facM.Box(0, band.x, 0, W, band.y, t);
                facM.Box(0, band.x, D - t, W, band.y, D);
                facM.Box(0, band.x, t, t, band.y, D - t);
                facM.Box(W - t, band.x, t, W, band.y, D - t);
            }

            Part(root, "Slab", slabM, mats.Slab, true);
            Part(root, "Ceiling", ceilM, mats.Ceiling, true);
            Part(root, "Columns", colM, mats.Column, true);
            Part(root, "Core", coreM, mats.Core, true);
            Part(root, "DoorPanels", panelM, mats.DoorPanel, false);
            Part(root, "DoorFrames", frameM, mats.DoorFrame, false);
            Part(root, "StairFrames", stairM, mats.Stair, false);
            Part(root, "Facade", facM, mats.Facade, false);

            // invisible perimeter wall: full height, so nobody walks out through the window band
            var wall = new GameObject("PerimeterCollider"); wall.transform.SetParent(root.transform, false);
            AddWall(wall, new Vector3(W * 0.5f, e + h * 0.5f, t * 0.5f), new Vector3(W, h, t));
            AddWall(wall, new Vector3(W * 0.5f, e + h * 0.5f, D - t * 0.5f), new Vector3(W, h, t));
            AddWall(wall, new Vector3(t * 0.5f, e + h * 0.5f, D * 0.5f), new Vector3(t, h, D));
            AddWall(wall, new Vector3(W - t * 0.5f, e + h * 0.5f, D * 0.5f), new Vector3(t, h, D));
            if (track != null) KartTrackBuilder.Build(root, floor, track, mats);
            return root;
        }

        static void AddWall(GameObject go, Vector3 center, Vector3 size)
        {
            var b = go.AddComponent<BoxCollider>(); b.center = center; b.size = size;
        }

        static void Part(GameObject root, string name, BoxMesh bm, Material mat, bool collider)
        {
            if (bm.Count == 0) return;
            var go = new GameObject(name); go.transform.SetParent(root.transform, false);
            var mesh = bm.ToMesh(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        // Door at (doorX, doorZ) on the face given by doorSide, pushed FrameDepth outwards. A shaft not flush with the core would hide it inside the core box.
        static void Door(ShaftDef s, float e, BoxMesh panel, BoxMesh frame)
        {
            float dx = (float)s.doorX, dz = (float)s.doorZ, hw = DoorWidth * 0.5f, ft = FrameThickness, fd = FrameDepth;
            bool alongX = s.doorSide == DoorSides.South || s.doorSide == DoorSides.North;
            float sign = (s.doorSide == DoorSides.South || s.doorSide == DoorSides.West) ? -1f : 1f;
            // local box in (a = along the wall, n = outward distance from the wall face), mapped to world
            void B(BoxMesh m, float a0, float a1, float y0, float y1, float n0, float n1)
            {
                float lo = Mathf.Min(sign * n0, sign * n1), hi = Mathf.Max(sign * n0, sign * n1);
                if (alongX) m.Box(dx + a0, e + y0, dz + lo, dx + a1, e + y1, dz + hi);
                else m.Box(dx + lo, e + y0, dz + a0, dx + hi, e + y1, dz + a1);
            }
            if (panel != null) B(panel, -hw, hw, 0, DoorHeight, 0, fd * 0.5f);
            B(frame, -hw - ft, -hw, 0, DoorHeight + ft, 0, fd);
            B(frame, hw, hw + ft, 0, DoorHeight + ft, 0, fd);
            B(frame, -hw - ft, hw + ft, DoorHeight, DoorHeight + ft, 0, fd);
        }
    }
}
