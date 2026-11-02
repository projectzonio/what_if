using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-117: car-centred, north-up minimap of the generated world for --stream-run manual / minimap-shot (OnGUI, like Kn5MapTools.DrawRoadMinimap, but over the road GRAPH, not a KN5 raster).
    // One RGBA32 texture over the whole spec square at <= 5 m/px, rasterised once at load: local / primary / motorway in three shades (widest on top), bridge edges in orange,
    // the active route baked in as a cyan line. Per frame: one textured quad, the arrow and a handful of icon labels (bridges B, interchange IC, spawn feature S).
    // M toggles it; on by default. Works on any graph (rules from Span / Class / Kind, no coordinates).
    public sealed class WorldGenMinimap : MonoBehaviour
    {
        public const float TargetMPerPx = 5f, WindowM = 1000f;
        static readonly Color32 Clear = new Color32(0, 0, 0, 0), Local = new Color32(205, 205, 210, 255), Primary = new Color32(255, 226, 130, 255), Motorway = new Color32(255, 150, 90, 255),
            BridgeCol = new Color32(255, 70, 190, 255), RouteCol = new Color32(40, 225, 255, 255);

        public Texture2D Texture { get; private set; }
        public double BuildMs;
        public int Size;
        public bool Visible = true;
        public Func<Vector3> CarPos;
        public Func<Quaternion> CarRot;

        struct Icon { public float X, Z; public string Label; public Color Col; }
        readonly List<Icon> icons = new List<Icon>();
        float minX, minZ, span;
        Texture2D arrow;
        GUIStyle small;

        public static WorldGenMinimap Create(GameObject host, WorldGenMap world, IList<Vector3> route, string spawnFeature, Func<Vector3> carPos, Func<Quaternion> carRot)
        {
            var m = host.AddComponent<WorldGenMinimap>();
            m.CarPos = carPos; m.CarRot = carRot;
            m.Build(world, route, spawnFeature);
            return m;
        }

        void Build(WorldGenMap world, IList<Vector3> route, string spawnFeature)
        {
            var sw = Stopwatch.StartNew();
            WG.RoadGraph g = world.Graph;
            span = (float)(world.Spec.SizeKm * 1000.0);
            foreach (WG.GNode n in g.Nodes)   // the spec square is centred on the origin (Spec.Half); widen if a node falls outside (any graph)
            {
                float need = (float)Math.Max(Math.Abs(n.P.X), Math.Abs(n.P.Z)) * 2f + 20f;
                if (need > span) span = need;
            }
            minX = -span * 0.5f; minZ = -span * 0.5f;
            Size = Mathf.Min(4096, Mathf.CeilToInt(span / TargetMPerPx));
            float mPerPx = span / Size;
            var px = new Color32[Size * Size];
            for (int pass = 0; pass < 3; pass++)   // local, then primary / secondary / link, then motorway on top
                foreach (WG.GEdge e in g.Edges)
                {
                    int rank = e.Class == "motorway" ? 2 : (e.Class == "primary" || e.Class == "secondary" || e.Class == "link") ? 1 : 0;
                    if (rank != pass) continue;
                    Color32 col = e.Span == "bridge" ? BridgeCol : (rank == 2 ? Motorway : rank == 1 ? Primary : Local);
                    float half = Mathf.Max(1.1f, (float)e.WidthM * 0.5f / mPerPx);
                    for (int i = 0; i + 1 < e.Pts.Length; i++) Line(px, (float)e.Pts[i].X, (float)e.Pts[i].Z, (float)e.Pts[i + 1].X, (float)e.Pts[i + 1].Z, half, col, mPerPx);
                }
            if (route != null)
                for (int i = 0; i + 1 < route.Count; i += 2)
                {
                    Vector3 a = route[i], b = route[Math.Min(i + 2, route.Count - 1)];
                    Line(px, a.x, a.z, b.x, b.z, 1.6f, RouteCol, mPerPx);
                }
            Texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "WorldGenMinimap", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Texture.SetPixels32(px);
            Texture.Apply(false, true);

            WorldGenMap.Feature sf = spawnFeature != null ? world.FindFeature(spawnFeature) : null;
            if (sf != null)
            {
                WG.V2 p = sf.Node >= 0 ? g.Nodes[sf.Node].P : g.Edges[sf.Edge].Pts[sf.Mid];
                icons.Add(new Icon { X = (float)p.X, Z = (float)p.Z, Label = "S", Col = new Color(0.3f, 1f, 0.4f) });
            }
            foreach (WG.GEdge e in g.Edges)
                if (e.Span == "bridge" && e.Pts.Length > 1) icons.Add(new Icon { X = (float)e.Pts[e.Pts.Length / 2].X, Z = (float)e.Pts[e.Pts.Length / 2].Z, Label = e.Layer == 0 ? "V" : "B", Col = new Color(1f, 0.27f, 0.75f) });
            WorldGenMap.Feature ic = world.FindFeature("interchange");
            if (ic != null && ic.Node >= 0) icons.Add(new Icon { X = (float)g.Nodes[ic.Node].P.X, Z = (float)g.Nodes[ic.Node].P.Z, Label = "IC", Col = new Color(1f, 0.6f, 0.2f) });
            BuildMs = sw.Elapsed.TotalMilliseconds;
        }

        // stamp a capsule of radius `half` px around the segment (world metres in, texel space inside); later calls overwrite earlier ones
        void Line(Color32[] px, float x0, float z0, float x1, float z1, float half, Color32 col, float mPerPx)
        {
            float ax = (x0 - minX) / mPerPx, ay = (z0 - minZ) / mPerPx, bx = (x1 - minX) / mPerPx, by = (z1 - minZ) / mPerPx;
            int xa = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, bx) - half - 1f)), xb = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(ax, bx) + half + 1f));
            int ya = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, by) - half - 1f)), yb = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(ay, by) + half + 1f));
            float dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
            for (int y = ya; y <= yb; y++)
                for (int x = xa; x <= xb; x++)
                {
                    float t = l2 > 1e-6f ? Mathf.Clamp01(((x + 0.5f - ax) * dx + (y + 0.5f - ay) * dy) / l2) : 0f;
                    float ex = x + 0.5f - (ax + dx * t), ey = y + 0.5f - (ay + dy * t);
                    if (ex * ex + ey * ey <= half * half) px[y * Size + x] = col;
                }
        }

        void Update() { if (UnityEngine.Input.GetKeyDown(KeyCode.M)) Visible = !Visible; }

        void OnGUI()
        {
            if (!Visible || Texture == null || CarPos == null) return;
            if (small == null) small = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold };
            float size = 300f;
            var panel = new Rect(Screen.width - size - 12f, 12f, size, size);
            Vector3 c = CarPos();
            float k = size / WindowM;
            if (Event.current.type == EventType.Repaint)
            {
                var uv = new Rect((c.x - WindowM * 0.5f - minX) / span, (c.z - WindowM * 0.5f - minZ) / span, WindowM / span, WindowM / span);
                GUI.color = new Color(0f, 0f, 0f, 0.35f);
                GUI.DrawTexture(panel, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.DrawTextureWithTexCoords(panel, Texture, uv);
                var centre = new Vector2(panel.x + size * 0.5f, panel.y + size * 0.5f);
                foreach (Icon ic in icons)
                {
                    float sx = Mathf.Clamp((ic.X - c.x) * k, -size * 0.5f + 8f, size * 0.5f - 8f), sy = Mathf.Clamp(-(ic.Z - c.z) * k, -size * 0.5f + 8f, size * 0.5f - 8f);
                    bool inside = Mathf.Abs((ic.X - c.x) * k) < size * 0.5f - 8f && Mathf.Abs((ic.Z - c.z) * k) < size * 0.5f - 8f;
                    GUI.color = new Color(ic.Col.r, ic.Col.g, ic.Col.b, inside ? 1f : 0.55f);
                    GUI.DrawTexture(new Rect(centre.x + sx - 8f, centre.y + sy - 8f, 16f, 16f), Texture2D.whiteTexture);
                    GUI.color = Color.black;
                    GUI.Label(new Rect(centre.x + sx - 8f + 1f, centre.y + sy - 10f, 30f, 20f), ic.Label, small);
                }
                if (arrow == null) arrow = MakeArrow();
                Vector3 f = (CarRot != null ? CarRot() : Quaternion.identity) * Vector3.forward; f.y = 0f;
                float ang = f.sqrMagnitude > 1e-6f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : 0f;
                Matrix4x4 keep = GUI.matrix;
                GUIUtility.RotateAroundPivot(ang, centre);
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(centre.x - 12f, centre.y - 12f, 24f, 24f), arrow);
                GUI.matrix = keep;
                GUI.color = Color.white;
                GUI.Label(new Rect(panel.x + 6f, panel.y + 4f, 60f, 20f), "N", small);
            }
            GUI.color = Color.white;
        }

        // white arrow with a dark outline, pointing up
        static Texture2D MakeArrow()
        {
            const int n = 32;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x - n * 0.5f + 0.5f, v = y - n * 0.5f + 0.5f;   // +v = forward
                    bool body = Tri(u, v, 0f, 14f, -9f, -11f, 9f, -11f, 0f, -4f, 0f), outline = !body && Tri(u, v, 0f, 14f, -9f, -11f, 9f, -11f, 0f, -4f, 2f);
                    px[y * n + x] = body ? new Color32(255, 255, 255, 255) : outline ? new Color32(0, 0, 0, 220) : Clear;
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "WorldGenMinimapArrow", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        // the arrow = tip, left, notch / tip, notch, right; `grow` px outwards
        static bool Tri(float u, float v, float tx, float ty, float lx, float ly, float rx, float ry, float nx, float ny, float grow)
        {
            return InT(u, v, tx, ty, lx, ly, nx, ny, grow) || InT(u, v, tx, ty, nx, ny, rx, ry, grow);
        }

        static bool InT(float px, float py, float ax, float ay, float bx, float by, float cx, float cy, float grow)
        {
            float d1 = E(px, py, ax, ay, bx, by), d2 = E(px, py, bx, by, cx, cy), d3 = E(px, py, cx, cy, ax, ay);
            float la = Mathf.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)), lb = Mathf.Sqrt((cx - bx) * (cx - bx) + (cy - by) * (cy - by)), lc = Mathf.Sqrt((ax - cx) * (ax - cx) + (ay - cy) * (ay - cy));
            if ((bx - ax) * (cy - ay) - (by - ay) * (cx - ax) <= 0f) { d1 = -d1; d2 = -d2; d3 = -d3; }
            return d1 / la >= -grow && d2 / lb >= -grow && d3 / lc >= -grow;
        }

        static float E(float px, float py, float ax, float ay, float bx, float by) { return (bx - ax) * (py - ay) - (by - ay) * (px - ax); }

        public string Describe() { return "minimap " + Size + "x" + Size + " RGBA32 (" + (span / Size).ToString("F2", CultureInfo.InvariantCulture) + " m/px over " + span.ToString("F0", CultureInfo.InvariantCulture) + " m), built in " + BuildMs.ToString("F0", CultureInfo.InvariantCulture) + " ms, " + icons.Count + " icons"; }
    }
}
