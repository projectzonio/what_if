using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Builds asphalt, barrier, pit-box, and pedestrian walkway meshes and colliders for a <see cref="KartTrackDef"/> on a karting hall floor (WI-017 / WI-078).
    /// </summary>
    public static class KartTrackBuilder
    {
        const float AsphaltHeight = 0.02f;
        const float WalkwayHeight = 0.015f;
        const float WalkwayWidth = 2.0f;
        const float BarrierThickness = 0.40f;

        public static GameObject Build(GameObject floorRoot, FloorDef floor, KartTrackDef track, WorkshopMaterials mats)
        {
            if (track == null || track.centerlineX == null || track.centerlineX.Length < 4) return null;

            float e = (float)floor.elevation;
            float hw = track.width * 0.5f;
            float bh = track.barrierHeight;
            var trackRoot = new GameObject("KartTrack");
            trackRoot.transform.SetParent(floorRoot.transform, false);

            BuildAsphalt(trackRoot, track, e, hw, mats.Asphalt);
            BuildBarriers(trackRoot, track, e, hw, bh, mats.Barrier);
            BuildPitBox(trackRoot, track.pitBox, track.pitEntryWidth, e, bh, mats.Pit, mats.Barrier);
            BuildWalkway(trackRoot, track, e, mats.Walkway);
            return trackRoot;
        }

        static void BuildAsphalt(GameObject root, KartTrackDef track, float e, float hw, Material mat)
        {
            float[] cx = track.centerlineX;
            float[] cz = track.centerlineZ;
            int segs = cx.Length - 1;
            var verts = new List<Vector3>(segs * 4);
            var norms = new List<Vector3>(segs * 4);
            var tris = new List<int>(segs * 6);

            float y = e + AsphaltHeight;
            for (int i = 0; i < segs; i++)
            {
                ComputeSegmentFrame(cx, cz, i, segs, out Vector3 p0, out Vector3 p1, out Vector3 left0, out Vector3 left1);
                p0.y = y; p1.y = y;

                int baseIdx = verts.Count;
                verts.Add(p0 + left0 * hw);
                verts.Add(p0 - left0 * hw);
                verts.Add(p1 - left1 * hw);
                verts.Add(p1 + left1 * hw);
                for (int k = 0; k < 4; k++) norms.Add(Vector3.up);

                tris.Add(baseIdx); tris.Add(baseIdx + 2); tris.Add(baseIdx + 1);
                tris.Add(baseIdx); tris.Add(baseIdx + 3); tris.Add(baseIdx + 2);
            }

            var mesh = new Mesh { name = "KartAsphalt", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            AttachMesh(root, "TrackAsphalt", mesh, mat, true);
        }

        static void BuildBarriers(GameObject root, KartTrackDef track, float e, float hw, float bh, Material mat)
        {
            float[] cx = track.centerlineX;
            float[] cz = track.centerlineZ;
            int segs = cx.Length - 1;
            var verts = new List<Vector3>(segs * 48);
            var norms = new List<Vector3>(segs * 48);
            var tris = new List<int>(segs * 72);

            PitBoxDef pit = track.pitBox;
            float y0 = e;
            float y1 = e + bh;
            float leftLen = 0f, rightLen = 0f, gapLen = 0f;

            for (int i = 0; i < segs; i++)
            {
                ComputeSegmentFrame(cx, cz, i, segs, out Vector3 p0, out Vector3 p1, out Vector3 left0, out Vector3 left1);
                Vector3 mid = (p0 + p1) * 0.5f;
                float segLen = Vector3.Distance(p0, p1);

                bool inPitOpening = pit != null
                    && mid.x >= pit.x && mid.x <= pit.x + pit.width
                    && Mathf.Abs(mid.z - (pit.z - hw - bh)) < 4.5f;

                if (!inPitOpening)
                {
                    AddWallQuadPrism(verts, norms, tris, p0 + left0 * hw, p1 + left1 * hw, p0 + left0 * (hw + BarrierThickness), p1 + left1 * (hw + BarrierThickness), y0, y1);
                    leftLen += segLen;
                }
                else
                {
                    gapLen += segLen;
                }
                AddWallQuadPrism(verts, norms, tris, p0 - left0 * (hw + BarrierThickness), p1 - left1 * (hw + BarrierThickness), p0 - left0 * hw, p1 - left1 * hw, y0, y1);
                rightLen += segLen;
            }

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "WORKSHOP KART barriers left={0:F2}m right={1:F2}m gap={2:F2}m",
                leftLen, rightLen, gapLen));

            var mesh = new Mesh { name = "KartBarriers", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            AttachMesh(root, "TrackBarriers", mesh, mat, true);
        }

        static void BuildPitBox(GameObject root, PitBoxDef pit, float entryWidth, float e, float bh, Material pitMat, Material wallMat)
        {
            if (pit == null || pit.width <= 0f || pit.depth <= 0f) return;

            float asphaltEdgeZ = pit.z - bh;
            var pad = new BoxMesh();
            pad.Box(pit.x, e, asphaltEdgeZ, pit.x + pit.width, e + AsphaltHeight, pit.z + pit.depth);
            AttachMesh(root, "PitPad", pad.ToMesh("PitPad"), pitMat, true);

            var walls = new BoxMesh();
            float t = BarrierThickness;
            float doorHalf = Mathf.Clamp(entryWidth * 0.5f, 0.75f, pit.width * 0.45f);
            float doorLeft = Mathf.Max(pit.x, pit.spawnX - doorHalf);
            float doorRight = Mathf.Min(pit.x + pit.width, pit.spawnX + doorHalf);

            // North wall split by pedestrian doorway from elevator walkway; South side stays open toward the pit straight.
            walls.Box(pit.x, e, pit.z + pit.depth, doorLeft, e + bh, pit.z + pit.depth + t);
            walls.Box(doorRight, e, pit.z + pit.depth, pit.x + pit.width, e + bh, pit.z + pit.depth + t);
            walls.Box(pit.x - t, e, asphaltEdgeZ, pit.x, e + bh, pit.z + pit.depth + t);
            walls.Box(pit.x + pit.width, e, asphaltEdgeZ, pit.x + pit.width + t, e + bh, pit.z + pit.depth + t);
            AttachMesh(root, "PitWalls", walls.ToMesh("PitWalls"), wallMat, true);
        }

        static void BuildWalkway(GameObject root, KartTrackDef track, float e, Material mat)
        {
            float[] wx = track.walkwayX;
            float[] wz = track.walkwayZ;
            if (wx == null || wz == null || wx.Length < 2 || wx.Length != wz.Length) return;

            var walk = new BoxMesh();
            float hw = WalkwayWidth * 0.5f;
            float y0 = e;
            float y1 = e + WalkwayHeight;
            for (int i = 0; i < wx.Length - 1; i++)
            {
                float x0 = Mathf.Min(wx[i], wx[i + 1]) - hw;
                float x1 = Mathf.Max(wx[i], wx[i + 1]) + hw;
                float z0 = Mathf.Min(wz[i], wz[i + 1]) - hw;
                float z1 = Mathf.Max(wz[i], wz[i + 1]) + hw;
                walk.Box(x0, y0, z0, x1, y1, z1);
            }
            AttachMesh(root, "PitWalkway", walk.ToMesh("PitWalkway"), mat, false);
        }

        static void ComputeSegmentFrame(
            float[] cx, float[] cz, int i, int segs,
            out Vector3 p0, out Vector3 p1, out Vector3 left0, out Vector3 left1)
        {
            p0 = new Vector3(cx[i], 0f, cz[i]);
            p1 = new Vector3(cx[i + 1], 0f, cz[i + 1]);
            int iPrev = (i - 1 + segs) % segs;
            int iNext = (i + 2) % segs;
            Vector3 pPrev = new Vector3(cx[iPrev], 0f, cz[iPrev]);
            Vector3 pNext = new Vector3(cx[iNext], 0f, cz[iNext]);

            Vector3 dSeg = (p1 - p0).normalized;
            Vector3 dPrev = (p0 - pPrev).normalized;
            Vector3 dNext = (pNext - p1).normalized;

            Vector3 t0 = (dPrev + dSeg).sqrMagnitude > 1e-4f ? (dPrev + dSeg).normalized : dSeg;
            Vector3 t1 = (dSeg + dNext).sqrMagnitude > 1e-4f ? (dSeg + dNext).normalized : dSeg;
            left0 = new Vector3(-t0.z, 0f, t0.x);
            left1 = new Vector3(-t1.z, 0f, t1.x);
        }

        static void AddWallQuadPrism(
            List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1, float y0, float y1)
        {
            Vector3 a0b = new Vector3(a0.x, y0, a0.z), a0t = new Vector3(a0.x, y1, a0.z);
            Vector3 a1b = new Vector3(a1.x, y0, a1.z), a1t = new Vector3(a1.x, y1, a1.z);
            Vector3 b0b = new Vector3(b0.x, y0, b0.z), b0t = new Vector3(b0.x, y1, b0.z);
            Vector3 b1b = new Vector3(b1.x, y0, b1.z), b1t = new Vector3(b1.x, y1, b1.z);

            AddQuad(verts, norms, tris, a0b, a0t, a1t, a1b);
            AddQuad(verts, norms, tris, b1b, b1t, b0t, b0b);
            AddQuad(verts, norms, tris, a0t, b0t, b1t, a1t);
        }

        static void AddQuad(List<Vector3> verts, List<Vector3> norms, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            for (int k = 0; k < 4; k++) norms.Add(n);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
        }

        static void AttachMesh(GameObject root, string name, Mesh mesh, Material mat, bool collider)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }
    }
}
