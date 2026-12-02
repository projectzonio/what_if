using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Builds 3D asphalt, bridge decks with pillars, tyre-stack / W-beam guardrail barriers (with taller invisible colliders on elevated spans),
    /// pit box, and pedestrian walkway for a <see cref="KartTrackDef"/> on floor 5 (WI-017 / WI-078 / WI-081).
    /// </summary>
    public static class KartTrackBuilder
    {
        const float AsphaltHeight = 0.02f;
        const float WalkwayHeight = 0.015f;
        const float WalkwayWidth = 2.0f;
        const float BarrierColliderThickness = 0.40f;
        const float ElevatedBarrierColliderHeight = 1.20f;   // návrh, nezměřeno (vyšší než vizuál 0,75 m, aby motokára nespadla z mostu)
        const float ElevatedMinY = 1.0f;                     // návrh, nezměřeno
        const float DefaultDeckThickness = 0.60f;            // návrh, nezměřeno
        const float DeckOverhang = 0.55f;                    // návrh, nezměřeno (nese svodidlo na okraji mostovky)
        const float TyreStackRadius = 0.30f;                 // návrh, nezměřeno (průměr 0,6 m)
        const float TyreStackHeight = 0.70f;                 // návrh, nezměřeno (4 pneumatiky na sobě)
        const float TyreStackSpacing = 0.68f;                // návrh, nezměřeno
        const float GuardrailPostSpacing = 2.0f;             // návrh, nezměřeno
        const float GuardrailHeight = 0.75f;                 // návrh, nezměřeno
        const float PitSouthGapMeters = 1.5f;                // vzdálenost mezi pit.z (13,5) a hranou jižní rovinky (12,0)

        public static GameObject Build(GameObject floorRoot, FloorDef floor, KartTrackDef track, WorkshopMaterials mats)
        {
            if (track == null || track.centerlineX == null || track.centerlineX.Length < 4) return null;

            float e = (float)floor.elevation;
            float hw = track.width * 0.5f;
            float bh = track.barrierHeight > 0f ? track.barrierHeight : GuardrailHeight;
            var trackRoot = new GameObject("KartTrack");
            trackRoot.transform.SetParent(floorRoot.transform, false);

            BuildAsphalt(trackRoot, track, e, hw, mats.Asphalt);
            BuildBridgeDecksAndPillars(trackRoot, track, e, hw, mats.BridgeDeck, out int bridgeCount, out int pillarCount);
            BuildBarriers(trackRoot, track, e, hw, bh, mats, out int tyreStacks, out int guardrailPosts, out int barrierObjects, out int barrierDrawCalls);
            BuildPitBox(trackRoot, track.pitBox, track.pitEntryWidth, e, bh, mats.Pit, mats.Barrier);
            BuildWalkway(trackRoot, track, e, mats.Walkway);

            int totalDrawCalls = 1 + (bridgeCount > 0 ? 1 : 0) + (pillarCount > 0 ? 1 : 0) + barrierDrawCalls + 2 + 1;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "WORKSHOP KART v2 built: length={0:F2}m bridges={1} pillars={2} tyreStacks={3} guardrailPosts={4} barrierObjects={5} estimatedDrawCalls={6}",
                track.lengthMeters, bridgeCount, pillarCount, tyreStacks, guardrailPosts, barrierObjects, totalDrawCalls));

            return trackRoot;
        }

        static float GetY(KartTrackDef track, int idx)
        {
            return (track.centerlineY != null && idx < track.centerlineY.Length) ? track.centerlineY[idx] : 0f;
        }

        static string GetBarrierKind(string[] kinds, int idx)
        {
            if (kinds != null && idx < kinds.Length && !string.IsNullOrEmpty(kinds[idx]))
                return kinds[idx];
            return "guardrail";
        }

        static bool IsPitOpening(PitBoxDef pit, Vector3 mid, float midY, float hw)
        {
            return pit != null
                && midY < ElevatedMinY
                && mid.x >= pit.x && mid.x <= pit.x + pit.width
                && Mathf.Abs(mid.z - (pit.z - hw - PitSouthGapMeters)) < 4.5f;
        }

        static void BuildAsphalt(GameObject root, KartTrackDef track, float e, float hw, Material mat)
        {
            float[] cx = track.centerlineX;
            float[] cz = track.centerlineZ;
            int segs = cx.Length - 1;
            var verts = new List<Vector3>(segs * 4);
            var norms = new List<Vector3>(segs * 4);
            var tris = new List<int>(segs * 6);

            for (int i = 0; i < segs; i++)
            {
                ComputeSegmentFrame(cx, cz, i, segs, out Vector3 p0, out Vector3 p1, out Vector3 left0, out Vector3 left1);
                p0.y = e + GetY(track, i) + AsphaltHeight;
                p1.y = e + GetY(track, i + 1) + AsphaltHeight;

                Vector3 v0 = p0 + left0 * hw;
                Vector3 v1 = p0 - left0 * hw;
                Vector3 v2 = p1 - left1 * hw;
                Vector3 v3 = p1 + left1 * hw;
                Vector3 n = Vector3.Cross(v3 - v0, v2 - v0).normalized;

                int baseIdx = verts.Count;
                verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);
                for (int k = 0; k < 4; k++) norms.Add(n);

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

        static void BuildBridgeDecksAndPillars(
            GameObject root, KartTrackDef track, float e, float hw, Material mat,
            out int bridgeCount, out int pillarCount)
        {
            bridgeCount = track.bridges != null ? track.bridges.Length : 0;
            pillarCount = 0;

            float deckT = DefaultDeckThickness;
            if (bridgeCount > 0 && track.bridges[0] != null && track.bridges[0].deckThickness > 0f)
                deckT = track.bridges[0].deckThickness;

            float[] cx = track.centerlineX;
            float[] cz = track.centerlineZ;
            int segs = cx.Length - 1;
            float deckHw = hw + DeckOverhang;

            var dVerts = new List<Vector3>(segs * 12);
            var dNorms = new List<Vector3>(segs * 12);
            var dTris = new List<int>(segs * 18);

            for (int i = 0; i < segs; i++)
            {
                float y0 = GetY(track, i);
                float y1 = GetY(track, i + 1);
                if (y0 <= 0.01f && y1 <= 0.01f) continue;

                ComputeSegmentFrame(cx, cz, i, segs, out Vector3 p0, out Vector3 p1, out Vector3 left0, out Vector3 left1);
                float top0 = e + y0;
                float top1 = e + y1;
                float bot0 = Mathf.Max(e, top0 - deckT);
                float bot1 = Mathf.Max(e, top1 - deckT);

                Vector3 t0L = new Vector3(p0.x + left0.x * deckHw, top0, p0.z + left0.z * deckHw);
                Vector3 t0R = new Vector3(p0.x - left0.x * deckHw, top0, p0.z - left0.z * deckHw);
                Vector3 t1L = new Vector3(p1.x + left1.x * deckHw, top1, p1.z + left1.z * deckHw);
                Vector3 t1R = new Vector3(p1.x - left1.x * deckHw, top1, p1.z - left1.z * deckHw);

                Vector3 b0L = new Vector3(t0L.x, bot0, t0L.z);
                Vector3 b0R = new Vector3(t0R.x, bot0, t0R.z);
                Vector3 b1L = new Vector3(t1L.x, bot1, t1L.z);
                Vector3 b1R = new Vector3(t1R.x, bot1, t1R.z);

                // Top shoulders (outside asphalt), underside, left/right side fascia
                AddQuad(dVerts, dNorms, dTris, t0L, t1L, t1R, t0R);
                AddQuad(dVerts, dNorms, dTris, b0L, b0R, b1R, b1L);
                AddQuad(dVerts, dNorms, dTris, b0L, b1L, t1L, t0L);
                AddQuad(dVerts, dNorms, dTris, b1R, b0R, t0R, t1R);
            }

            if (dVerts.Count > 0)
            {
                var deckMesh = new Mesh { name = "BridgeDecks", indexFormat = IndexFormat.UInt32 };
                deckMesh.SetVertices(dVerts);
                deckMesh.SetNormals(dNorms);
                deckMesh.SetTriangles(dTris, 0);
                deckMesh.RecalculateBounds();
                AttachMesh(root, "BridgeDecks", deckMesh, mat, true);
            }

            if (track.bridges == null || track.bridges.Length == 0) return;

            var pVerts = new List<Vector3>(1024);
            var pNorms = new List<Vector3>(1024);
            var pTris = new List<int>(2048);

            for (int b = 0; b < track.bridges.Length; b++)
            {
                var br = track.bridges[b];
                if (br == null || br.pillars == null) continue;
                for (int p = 0; p < br.pillars.Length; p++)
                {
                    var pil = br.pillars[p];
                    if (pil == null || pil.topY <= pil.baseY) continue;
                    AddCylinder(pVerts, pNorms, pTris,
                        new Vector3(pil.x, e + pil.baseY, pil.z),
                        pil.radius > 0f ? pil.radius : 0.45f,
                        pil.topY - pil.baseY,
                        12);
                    pillarCount++;
                }
            }

            if (pVerts.Count > 0)
            {
                var pilMesh = new Mesh { name = "BridgePillars", indexFormat = IndexFormat.UInt32 };
                pilMesh.SetVertices(pVerts);
                pilMesh.SetNormals(pNorms);
                pilMesh.SetTriangles(pTris, 0);
                pilMesh.RecalculateBounds();
                AttachMesh(root, "BridgePillars", pilMesh, mat, true);
            }
        }

        static void BuildBarriers(
            GameObject root, KartTrackDef track, float e, float hw, float bh, WorkshopMaterials mats,
            out int tyreStacks, out int guardrailPosts, out int barrierObjects, out int drawCalls)
        {
            float[] cx = track.centerlineX;
            float[] cz = track.centerlineZ;
            int segs = cx.Length - 1;
            PitBoxDef pit = track.pitBox;

            // 1) Smooth continuous invisible colliders (0.75 m on ground, 1.20 m on elevated spans).
            var cVerts = new List<Vector3>(segs * 32);
            var cNorms = new List<Vector3>(segs * 32);
            var cTris = new List<int>(segs * 48);

            // 2) W-beam guardrail + posts combined mesh.
            var gVerts = new List<Vector3>(segs * 32);
            var gNorms = new List<Vector3>(segs * 32);
            var gTris = new List<int>(segs * 48);

            float leftLen = 0f, rightLen = 0f, gapLen = 0f;
            float leftTyreAcc = 0f, rightTyreAcc = 0f;
            float leftPostAcc = 0f, rightPostAcc = 0f;
            tyreStacks = 0;
            guardrailPosts = 0;

            var tyreRoot = new GameObject("TrackTyreStacks");
            tyreRoot.transform.SetParent(root.transform, false);
            Mesh tyreStackMesh = BuildTyreStackMesh();
            Material[] redMats = { mats.Tire, mats.TyreStripeRed };
            Material[] whiteMats = { mats.Tire, mats.TyreStripeWhite };

            for (int i = 0; i < segs; i++)
            {
                ComputeSegmentFrame(cx, cz, i, segs, out Vector3 p0, out Vector3 p1, out Vector3 left0, out Vector3 left1);
                float y0 = GetY(track, i);
                float y1 = GetY(track, i + 1);
                p0.y = e + y0;
                p1.y = e + y1;
                Vector3 mid = (p0 + p1) * 0.5f;
                float midY = 0.5f * (y0 + y1);
                float segLen = Vector3.Distance(p0, p1);
                bool elevated = y0 > ElevatedMinY || y1 > ElevatedMinY;
                float colH = elevated ? ElevatedBarrierColliderHeight : Mathf.Max(bh, GuardrailHeight);

                bool pitGap = IsPitOpening(pit, mid, midY, hw);
                if (!pitGap)
                {
                    leftLen += segLen;
                    AddSlopedWallPrism(cVerts, cNorms, cTris,
                        p0 + left0 * hw, p1 + left1 * hw,
                        p0 + left0 * (hw + BarrierColliderThickness), p1 + left1 * (hw + BarrierColliderThickness),
                        colH);

                    string lKind = GetBarrierKind(track.leftBarriers, i);
                    if (string.Equals(lKind, "tyres", StringComparison.OrdinalIgnoreCase))
                    {
                        PlaceTyreStacksOnSegment(tyreRoot.transform, tyreStackMesh, redMats, whiteMats,
                            p0, p1, left0, left1, hw + 0.32f, segLen, ref leftTyreAcc, ref tyreStacks);
                        leftPostAcc = 0f;
                    }
                    else
                    {
                        AddGuardrailSegment(gVerts, gNorms, gTris, p0, p1, left0, left1, hw, 1f, segLen, ref leftPostAcc, ref guardrailPosts);
                        leftTyreAcc = 0f;
                    }
                }
                else
                {
                    gapLen += segLen;
                    leftTyreAcc = 0f;
                    leftPostAcc = 0f;
                }

                rightLen += segLen;
                AddSlopedWallPrism(cVerts, cNorms, cTris,
                    p0 - left0 * (hw + BarrierColliderThickness), p1 - left1 * (hw + BarrierColliderThickness),
                    p0 - left0 * hw, p1 - left1 * hw,
                    colH);

                string rKind = GetBarrierKind(track.rightBarriers, i);
                if (string.Equals(rKind, "tyres", StringComparison.OrdinalIgnoreCase))
                {
                    PlaceTyreStacksOnSegment(tyreRoot.transform, tyreStackMesh, redMats, whiteMats,
                        p0, p1, -left0, -left1, hw + 0.32f, segLen, ref rightTyreAcc, ref tyreStacks);
                    rightPostAcc = 0f;
                }
                else
                {
                    AddGuardrailSegment(gVerts, gNorms, gTris, p0, p1, -left0, -left1, hw, -1f, segLen, ref rightPostAcc, ref guardrailPosts);
                    rightTyreAcc = 0f;
                }
            }

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "WORKSHOP KART barriers left={0:F2}m right={1:F2}m gap={2:F2}m",
                leftLen, rightLen, gapLen));

            if (cVerts.Count > 0)
            {
                var colMesh = new Mesh { name = "KartBarrierColliders", indexFormat = IndexFormat.UInt32 };
                colMesh.SetVertices(cVerts);
                colMesh.SetNormals(cNorms);
                colMesh.SetTriangles(cTris, 0);
                colMesh.RecalculateBounds();
                var colGo = new GameObject("TrackBarrierColliders");
                colGo.transform.SetParent(root.transform, false);
                colGo.AddComponent<MeshCollider>().sharedMesh = colMesh;
            }

            drawCalls = 0;
            if (gVerts.Count > 0)
            {
                var gMesh = new Mesh { name = "KartGuardrails", indexFormat = IndexFormat.UInt32 };
                gMesh.SetVertices(gVerts);
                gMesh.SetNormals(gNorms);
                gMesh.SetTriangles(gTris, 0);
                gMesh.RecalculateBounds();
                AttachMesh(root, "TrackGuardrails", gMesh, mats.Guardrail, false);
                drawCalls++;
            }

            if (tyreStacks > 0)
            {
                StaticBatchingUtility.Combine(tyreRoot);
                drawCalls += 3; // dark rubber + red stripe + white stripe static batches
            }
            barrierObjects = tyreStacks + (gVerts.Count > 0 ? 1 : 0) + 1;
        }

        static void PlaceTyreStacksOnSegment(
            Transform parent, Mesh mesh, Material[] redMats, Material[] whiteMats,
            Vector3 p0, Vector3 p1, Vector3 out0, Vector3 out1, float offset, float segLen,
            ref float acc, ref int count)
        {
            if (segLen < 1e-4f) return;
            float s = acc;
            while (s < segLen)
            {
                float t = s / segLen;
                Vector3 c = Vector3.Lerp(p0, p1, t);
                Vector3 o = Vector3.Lerp(out0, out1, t).normalized;
                var go = new GameObject("TyreStack_" + count);
                go.transform.SetParent(parent, false);
                go.transform.position = c + o * offset;
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = ((count / 2) % 2 == 0) ? redMats : whiteMats;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                count++;
                s += TyreStackSpacing;
            }
            acc = s - segLen;
        }

        static Mesh BuildTyreStackMesh()
        {
            var verts = new List<Vector3>(256);
            var norms = new List<Vector3>(256);
            var trisBase = new List<int>(384);
            var trisStripe = new List<int>(128);

            const int tyres = 4;
            float h = TyreStackHeight / tyres;
            for (int t = 0; t < tyres; t++)
            {
                float y0 = t * h;
                float rOuter = TyreStackRadius;
                float rWaist = TyreStackRadius * 0.90f;
                var targetTris = (t == 2) ? trisStripe : trisBase;
                AddCylinder(verts, norms, targetTris, new Vector3(0f, y0 + 0.01f, 0f), rOuter, h - 0.02f, 12);
                if (t < tyres - 1)
                    AddCylinder(verts, norms, trisBase, new Vector3(0f, y0 + h - 0.01f, 0f), rWaist, 0.02f, 12);
            }

            var mesh = new Mesh { name = "TyreStackShared", subMeshCount = 2 };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(trisBase, 0);
            mesh.SetTriangles(trisStripe, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        static void AddGuardrailSegment(
            List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 p0, Vector3 p1, Vector3 out0, Vector3 out1, float hw, float sideSign,
            float segLen, ref float postAcc, ref int postCount)
        {
            // W-beam rail: inner face at hw, outer face at hw + 0.10, spanning y = 0.36..0.72 above road.
            // Two horizontal ribs (lower & upper) with a recessed center channel for a W/A-beam profile.
            float rIn = hw + 0.04f;
            float rMid = hw + 0.09f;
            float rOut = hw + 0.14f;

            Vector3 a0 = p0 + out0 * rIn, a1 = p1 + out1 * rIn;
            Vector3 m0 = p0 + out0 * rMid, m1 = p1 + out1 * rMid;
            Vector3 b0 = p0 + out0 * rOut, b1 = p1 + out1 * rOut;

            bool flip = sideSign < 0f;
            AddRibbonBand(verts, norms, tris, a0, a1, m0, m1, 0.36f, 0.48f, flip);
            AddRibbonBand(verts, norms, tris, m0, m1, b0, b1, 0.48f, 0.60f, flip);
            AddRibbonBand(verts, norms, tris, a0, a1, m0, m1, 0.60f, 0.72f, flip);

            // Posts every GuardrailPostSpacing meters behind the rail.
            if (segLen < 1e-4f) return;
            float s = postAcc;
            while (s < segLen)
            {
                float t = s / segLen;
                Vector3 c = Vector3.Lerp(p0, p1, t);
                Vector3 o = Vector3.Lerp(out0, out1, t).normalized;
                Vector3 fwd = (p1 - p0);
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
                fwd.Normalize();

                Vector3 postCenter = c + o * (hw + 0.20f);
                AddOrientedBox(verts, norms, tris, postCenter, fwd, o, 0.10f, 0.12f, GuardrailHeight);
                postCount++;
                s += GuardrailPostSpacing;
            }
            postAcc = s - segLen;
        }

        static void AddRibbonBand(
            List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 inner0, Vector3 inner1, Vector3 outer0, Vector3 outer1,
            float yLow, float yHigh, bool flip)
        {
            Vector3 i0b = new Vector3(inner0.x, inner0.y + yLow, inner0.z);
            Vector3 i0t = new Vector3(inner0.x, inner0.y + yHigh, inner0.z);
            Vector3 i1b = new Vector3(inner1.x, inner1.y + yLow, inner1.z);
            Vector3 i1t = new Vector3(inner1.x, inner1.y + yHigh, inner1.z);

            Vector3 o0b = new Vector3(outer0.x, outer0.y + yLow, outer0.z);
            Vector3 o0t = new Vector3(outer0.x, outer0.y + yHigh, outer0.z);
            Vector3 o1b = new Vector3(outer1.x, outer1.y + yLow, outer1.z);
            Vector3 o1t = new Vector3(outer1.x, outer1.y + yHigh, outer1.z);

            if (!flip)
            {
                AddQuad(verts, norms, tris, i0b, i0t, i1t, i1b);
                AddQuad(verts, norms, tris, o1b, o1t, o0t, o0b);
                AddQuad(verts, norms, tris, i0t, o0t, o1t, i1t);
            }
            else
            {
                AddQuad(verts, norms, tris, i1b, i1t, i0t, i0b);
                AddQuad(verts, norms, tris, o0b, o0t, o1t, o1b);
                AddQuad(verts, norms, tris, i1t, o1t, o0t, i0t);
            }
        }

        static void AddOrientedBox(
            List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 baseCenter, Vector3 fwd, Vector3 outDir, float halfFwd, float halfOut, float height)
        {
            Vector3 p00 = baseCenter - fwd * halfFwd - outDir * halfOut;
            Vector3 p10 = baseCenter + fwd * halfFwd - outDir * halfOut;
            Vector3 p11 = baseCenter + fwd * halfFwd + outDir * halfOut;
            Vector3 p01 = baseCenter - fwd * halfFwd + outDir * halfOut;

            Vector3 u = new Vector3(0f, height, 0f);
            AddQuad(verts, norms, tris, p00, p00 + u, p10 + u, p10);
            AddQuad(verts, norms, tris, p10, p10 + u, p11 + u, p11);
            AddQuad(verts, norms, tris, p11, p11 + u, p01 + u, p01);
            AddQuad(verts, norms, tris, p01, p01 + u, p00 + u, p00);
            AddQuad(verts, norms, tris, p00 + u, p01 + u, p11 + u, p10 + u);
        }

        static void BuildPitBox(GameObject root, PitBoxDef pit, float entryWidth, float e, float bh, Material pitMat, Material wallMat)
        {
            if (pit == null || pit.width <= 0f || pit.depth <= 0f) return;

            // Connect PitPad directly to the north edge of the south straight (z = 12.0 m) regardless of v2 barrierHeight (0.75 m).
            float asphaltEdgeZ = pit.z - PitSouthGapMeters;
            var pad = new BoxMesh();
            pad.Box(pit.x, e, asphaltEdgeZ, pit.x + pit.width, e + AsphaltHeight, pit.z + pit.depth);
            AttachMesh(root, "PitPad", pad.ToMesh("PitPad"), pitMat, true);

            var walls = new BoxMesh();
            float t = BarrierColliderThickness;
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

        static void AddSlopedWallPrism(
            List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1, float height)
        {
            Vector3 a0t = new Vector3(a0.x, a0.y + height, a0.z);
            Vector3 a1t = new Vector3(a1.x, a1.y + height, a1.z);
            Vector3 b0t = new Vector3(b0.x, b0.y + height, b0.z);
            Vector3 b1t = new Vector3(b1.x, b1.y + height, b1.z);

            AddQuad(verts, norms, tris, a0, a0t, a1t, a1);
            AddQuad(verts, norms, tris, b1, b1t, b0t, b0);
            AddQuad(verts, norms, tris, a0t, b0t, b1t, a1t);
        }

        static void AddCylinder(
            List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 baseCenter, float radius, float height, int sides)
        {
            float step = Mathf.PI * 2f / sides;
            Vector3 topCenter = baseCenter + new Vector3(0f, height, 0f);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * step;
                float a1 = (i + 1) * step;
                Vector3 n0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 n1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));

                Vector3 b0 = baseCenter + n0 * radius;
                Vector3 b1 = baseCenter + n1 * radius;
                Vector3 t0 = topCenter + n0 * radius;
                Vector3 t1 = topCenter + n1 * radius;

                int idx = verts.Count;
                verts.Add(b0); verts.Add(t0); verts.Add(t1); verts.Add(b1);
                norms.Add(n0); norms.Add(n0); norms.Add(n1); norms.Add(n1);
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);

                // Top cap triangle
                int capIdx = verts.Count;
                verts.Add(topCenter); verts.Add(t1); verts.Add(t0);
                norms.Add(Vector3.up); norms.Add(Vector3.up); norms.Add(Vector3.up);
                tris.Add(capIdx); tris.Add(capIdx + 1); tris.Add(capIdx + 2);
            }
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
