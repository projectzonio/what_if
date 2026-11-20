using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NightRacer.StreamingRuntime;
using ChartCell = NightRacer.Streaming.SectorId;
using NightRacer.PlanetViewer;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.Flight
{
    /// <summary>
    /// RG-197 Two-Layer Split planetary map (RG-196 Option C):
    /// - Corner North-Up Moving Radar (260x260 px, 20-80 km range)
    /// - Full-Screen 3D Orbital Globe rendered to RenderTexture (0 ms GPU cost when closed),
    ///   baked from a 6x512x512 equal-angle cubemap across 4 worker threads,
    ///   with auto-pinned top 8 mountain peaks, major settlements, great-circle route,
    ///   Approach Jump (25 km / 8 km), and kinematic Cruise Warp (1x/4x/16x).
    /// </summary>
    public sealed class PlanetGlobeMap : MonoBehaviour
    {
        public enum MapMode { Radar, Globe, Off }

        public struct CityPin
        {
            public PVec3 Dir;
            public double HeightM;
            public string Name;
            public SettlementClass Class;
        }

        struct RoadSeg
        {
            public PVec3 A;
            public PVec3 B;
            public byte Layer;
        }

        sealed class DetailArea
        {
            public readonly RegionId Id;
            public readonly PVec3 Center, East, North;

            public DetailArea(RegionId id)
            {
                Id = id;
                Center = CubeSphere.RegionCentre(id);
                PlanetNavigation.TangentNorthEast(Center, out East, out North);
            }

            public PVec3 Direction(Vector2 p) => (Center * CubeSphere.Radius + East * p.x + North * p.y).Normalized();

            public Vector2 Project(PVec3 dir)
            {
                double scale = CubeSphere.Radius / PVec3.Dot(Center, dir);
                return new Vector2((float)(scale * PVec3.Dot(dir, East)), (float)(scale * PVec3.Dot(dir, North)));
            }
        }

        sealed class LocalMap
        {
            public DetailArea Area;
            public Vector2 Position;
            public float SpanM;
            public PVec3 Center => Area.Direction(Position);
            public Rect Bounds(float margin = 0)
            {
                float half = SpanM * 0.5f + margin;
                return new Rect(Position - Vector2.one * half, Vector2.one * (2f * half));
            }
        }

        readonly struct RoadTriangle
        {
            public readonly Vector2 A, B, C, Forward;
            public readonly Vector3 Height;
            public readonly Rect Bounds;
            public readonly bool Street;

            public RoadTriangle(Vector2 a, Vector2 b, Vector2 c, Vector3 height, Vector3 station, bool street)
            {
                A = a; B = b; C = c;
                Height = height;
                Street = street;
                Bounds = Rect.MinMaxRect(Mathf.Min(a.x, b.x, c.x), Mathf.Min(a.y, b.y, c.y),
                    Mathf.Max(a.x, b.x, c.x), Mathf.Max(a.y, b.y, c.y));
                Vector2 ab = b - a, ac = c - a;
                // The ribbon UV's second coordinate is distance along the road. Junction patches have zero UVs.
                Vector2 tangent = new Vector2(ac.y, -ac.x) * (station.y - station.x) +
                    new Vector2(-ab.y, ab.x) * (station.z - station.x);
                Forward = (tangent.sqrMagnitude > 0.0001f ? tangent : ab).normalized;
            }

            public RoadTriangle(Vector2 a, Vector2 b, Vector2 c, Vector3 height, Vector2 forward, bool street)
            {
                A = a; B = b; C = c; Height = height; Forward = forward; Street = street;
                Bounds = Rect.MinMaxRect(Mathf.Min(a.x, b.x, c.x), Mathf.Min(a.y, b.y, c.y),
                    Mathf.Max(a.x, b.x, c.x), Mathf.Max(a.y, b.y, c.y));
            }

            static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

            public bool Contains(Vector2 p, float tolerance, out float height)
            {
                Vector2 ab = B - A, ac = C - A, ap = p - A;
                float area = Cross(ab, ac);
                float u = Cross(ap, ac) / area, v = Cross(ab, ap) / area, w = 1f - u - v;
                height = Height.x * w + Height.y * u + Height.z * v;
                if (tolerance == 0) return u >= 0f && v >= 0f && w >= 0f;
                float t = tolerance / Mathf.Abs(area);
                return u >= -t * ac.magnitude && v >= -t * ab.magnitude && w >= -t * (C - B).magnitude;
            }

            public Vector2 ClosestEdge(Vector2 p)
            {
                Vector2 a = OnEdge(p, A, B), b = OnEdge(p, B, C), c = OnEdge(p, C, A);
                float da = (p - a).sqrMagnitude, db = (p - b).sqrMagnitude, dc = (p - c).sqrMagnitude;
                return da <= db && da <= dc ? a : db <= dc ? b : c;
            }

            static Vector2 OnEdge(Vector2 p, Vector2 a, Vector2 b)
            {
                Vector2 edge = b - a;
                return a + edge * Mathf.Clamp01(Vector2.Dot(p - a, edge) / edge.sqrMagnitude);
            }
        }

        readonly struct DetailTileId : IEquatable<DetailTileId>
        {
            public readonly RegionId Area;
            public readonly int Level, X, Y;
            public float Size => DetailTileSpanM / (1 << Level);
            public Rect Bounds => new Rect(X * Size, Y * Size, Size, Size);

            public DetailTileId(RegionId area, int level, int x, int y)
            {
                Area = area; Level = level; X = x; Y = y;
            }

            public DetailTileId Parent => new DetailTileId(Area, 0, X >> Level, Y >> Level);
            public bool Equals(DetailTileId other) => Area.Equals(other.Area) && Level == other.Level && X == other.X && Y == other.Y;
            public override bool Equals(object obj) => obj is DetailTileId other && Equals(other);
            public override int GetHashCode() => ((Area.GetHashCode() * 31 + Level) * 31 + X) * 31 + Y;
        }

        sealed class DetailTile
        {
            public DetailTileId Id;
            public List<RoadTriangle> Roads;
            public Color32[] Pixels;
            public Texture2D Texture;
            public int Used;
            public double BuildMs;
        }

        const int RoadCacheFormat = 1, RoadGeneratorRevision = 1;
        const long RoadCacheLimit = 1024L * 1024 * 1024;
        string roadCachePath, roadBundlePath;
        bool roadBakeActive;

        public void ConfigureRoadCache(string cache, string bundle)
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            roadCachePath = Path.GetFullPath(string.IsNullOrEmpty(cache) ? Path.Combine(root, "RoadMapCache") : cache);
            roadBundlePath = Path.GetFullPath(string.IsNullOrEmpty(bundle) ? Path.Combine(root, "RoadMapBundle") : bundle);
        }

        static string TileKey(DetailTileId id, ulong seed, PlanetTerrainProfile profile)
        {
            return $"v{RoadCacheFormat}-r{RoadGeneratorRevision}-s{seed}-p{(int)profile}-{id.Area}-l{id.Level}-x{id.X}-y{id.Y}";
        }

        static DetailTile ReadRoadTile(string directory, DetailTileId id, string key, out long bytes, bool repaired = false)
        {
            bytes = 0;
            if (string.IsNullOrEmpty(directory)) return null;
            try
            {
                using (var file = File.OpenRead(Path.Combine(directory, key + (repaired ? ".repair.tile" : ".tile"))))
                using (var reader = new BinaryReader(file))
                {
                    if (reader.ReadInt32() != RoadCacheFormat || reader.ReadString() != key) return null;
                    int pixels = reader.ReadInt32();
                    if (pixels != DetailTextureSize * DetailTextureSize * 4) return null;
                    byte[] raw = reader.ReadBytes(pixels);
                    if (raw.Length != pixels) return null;
                    int count = reader.ReadInt32();
                    if (count < 0 || count > 2000000 || (id.Level != 0 && count != 0) || file.Length - file.Position != (long)count * 45) return null;
                    var colors = new Color32[pixels / 4];
                    for (int i = 0; i < colors.Length; i++) colors[i] = new Color32(raw[i * 4], raw[i * 4 + 1], raw[i * 4 + 2], raw[i * 4 + 3]);
                    var roads = id.Level == 0 ? new List<RoadTriangle>(count) : null;
                    for (int i = 0; i < count; i++)
                    {
                        var a = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                        var b = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                        var c = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                        var h = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        var forward = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                        roads.Add(new RoadTriangle(a, b, c, h, forward, reader.ReadBoolean()));
                    }
                    bytes = file.Length;
                    return new DetailTile { Id = id, Roads = roads, Pixels = colors };
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }

        static long WriteRoadTile(string directory, string key, DetailTile tile)
        {
            if (string.IsNullOrEmpty(directory)) return 0;
            string temp = null;
            try
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, key + ".tile");
                if (File.Exists(path)) path = Path.Combine(directory, key + ".repair.tile");
                if (File.Exists(path)) return 0;
                long total = 0;
                foreach (string name in Directory.EnumerateFiles(directory, "*.tile")) total += new FileInfo(name).Length;
                long estimate = 300000L + (tile.Roads == null ? 0 : tile.Roads.Count * 45L);
                if (total + estimate > RoadCacheLimit) return 0;
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(file))
                {
                    writer.Write(RoadCacheFormat); writer.Write(key); writer.Write(tile.Pixels.Length * 4);
                    foreach (var p in tile.Pixels) { writer.Write(p.r); writer.Write(p.g); writer.Write(p.b); writer.Write(p.a); }
                    writer.Write(tile.Roads == null ? 0 : tile.Roads.Count);
                    if (tile.Roads != null) foreach (var r in tile.Roads)
                    {
                        writer.Write(r.A.x); writer.Write(r.A.y); writer.Write(r.B.x); writer.Write(r.B.y); writer.Write(r.C.x); writer.Write(r.C.y);
                        writer.Write(r.Height.x); writer.Write(r.Height.y); writer.Write(r.Height.z); writer.Write(r.Forward.x); writer.Write(r.Forward.y); writer.Write(r.Street);
                    }
                }
                long bytes = new FileInfo(temp).Length;
                File.Move(temp, path); temp = null;
                return bytes;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return 0; }
            finally { if (temp != null) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        static DetailTile LoadOrBuildTile(DetailTileId id, DetailArea area, AnchorWorld anchors, List<RoadTriangle> parent,
            CancellationToken cancel, ulong seed, PlanetTerrainProfile profile, string bundle, string cache)
        {
            var watch = Stopwatch.StartNew();
            string key = TileKey(id, seed, profile), source = "bundle";
            DetailTile tile = ReadRoadTile(bundle, id, key, out long bytes);
            if (tile == null) { source = "local"; tile = ReadRoadTile(cache, id, key, out bytes); }
            if (tile == null) { source = "local-repair"; tile = ReadRoadTile(cache, id, key, out bytes, true); }
            if (tile == null)
            {
                source = "generation";
                tile = BuildDetailTile(id, area, anchors, parent, cancel);
                cancel.ThrowIfCancellationRequested();
                bytes = WriteRoadTile(cache, key, tile);
            }
            tile.BuildMs = watch.Elapsed.TotalMilliseconds;
            UnityEngine.Debug.Log(FormattableString.Invariant($"[NightRacer] Road tile {key} source={source} ms={tile.BuildMs:F1} bytes={bytes}"));
            return tile;
        }

        public System.Collections.IEnumerator BakeRoadBundle(string directory)
        {
            roadBakeActive = true;
            var ids = new HashSet<DetailTileId>();
            var centers = new List<PVec3>();
            foreach (string name in new[] { "p1", "p2road" })
            {
                if (!PlanetSpawn.Find(name, out PlanetSpawn spawn)) throw new InvalidOperationException("Missing bake spawn " + name);
                centers.Add(spawn.Dir.Normalized());
            }
            // Launch the bake at p2road to include the adjusted manual corridor spawn as well.
            centers.Add(VehicleDir);
            foreach (PVec3 dir in centers)
            {
                var area = new DetailArea(CubeSphere.RegionOf(dir, 9));
                var view = new LocalMap { Area = area, Position = area.Project(dir), SpanM = DetailMaxSpanM };
                foreach (var id in Cover(view, 0, view.Bounds(DetailTileSpanM * 0.3f))) ids.Add(id);
                view.SpanM = DetailMaxSpanM / 2f;
                foreach (var id in Cover(view, 1, view.Bounds(view.SpanM * 0.3f))) { ids.Add(id.Parent); ids.Add(id); }
                view.SpanM = StreetSpanM;
                foreach (var id in Cover(view, StreetLevel, view.Bounds(StreetMarginM))) { ids.Add(id.Parent); ids.Add(id); }
                var overview = NewOverview(view);
                foreach (var id in Cover(overview, 0, overview.Bounds())) ids.Add(id);
            }
            var ordered = new List<DetailTileId>(ids);
            ordered.Sort((a, b) => a.Level.CompareTo(b.Level));
            string target = Path.GetFullPath(directory);
            ulong seed = Seed; var profile = Profile; var anchors = PView.Anchors; var cancel = detailCancel.Token;
            var task = Task.Run(() =>
            {
                var watch = Stopwatch.StartNew(); long bytes = 0; int files = 0;
                foreach (var id in ordered)
                {
                    cancel.ThrowIfCancellationRequested();
                    string key = TileKey(id, seed, profile);
                    var existing = ReadRoadTile(target, id, key, out long existingBytes);
                    if (existing != null) { files++; bytes += existingBytes; continue; }
                    List<RoadTriangle> roads = null;
                    if (id.Level != 0)
                    {
                        var parent = ReadRoadTile(target, id.Parent, TileKey(id.Parent, seed, profile), out _);
                        if (parent == null) throw new IOException("Bake parent missing: " + id.Parent.Area);
                        roads = parent.Roads;
                    }
                    var tile = BuildDetailTile(id, new DetailArea(id.Area), anchors, roads, cancel);
                    long written = WriteRoadTile(target, key, tile);
                    if (written == 0) throw new IOException("Could not publish bake tile " + key);
                    files++; bytes += written;
                }
                return FormattableString.Invariant($"[NightRacer] Road map bake complete files={files} bytes={bytes} ms={watch.Elapsed.TotalMilliseconds:F1} path={target}");
            }, cancel);
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted || task.IsCanceled)
            {
                UnityEngine.Debug.LogError("[NightRacer] Road map bake failed: " + task.Exception);
                Application.Quit(1);
            }
            else { UnityEngine.Debug.Log(task.Result); Application.Quit(0); }
        }

        public struct ApproachJumpRequest
        {
            public PVec3 JumpDir;
            public PVec3 ForwardDir;
            public double AltMslM;
            public float SpeedMs;
            public bool IsFinal8Km;
        }

        public const int CubeSize = 512;
        public const int RadarTexSize = 256;
        public const int GlobeLayer = 30;
        static readonly Color RouteCol = new Color32(40, 225, 255, 255);

        public PlaneController Plane;
        public PlanetView PView;
        public ulong Seed = 1;
        public PlanetTerrainProfile Profile = PlanetTerrainProfile.V1;
        public bool ManualInputEnabled = true;

        public bool IsCarMode;
        public Func<PVec3> ExternalDir;
        public Func<PVec3> ExternalFwd;
        public Func<float> ExternalHeadingDeg;

        public PVec3 VehicleDir => Plane != null ? Plane.PlanetDir : (ExternalDir != null ? ExternalDir() : new PVec3(0, 1, 0));
        public PVec3 VehicleFwd => Plane != null ? (PView != null ? PView.Frame.DirFromUnity(Plane.transform.forward) : new PVec3(0, 0, 1)) : (ExternalFwd != null ? ExternalFwd() : new PVec3(0, 0, 1));
        public float VehicleHeadingDeg => Plane != null ? Plane.HeadingDeg : (ExternalHeadingDeg != null ? ExternalHeadingDeg() : 0f);
        bool HasVehicle => Plane != null || (IsCarMode && ExternalDir != null);

        public MapMode Mode { get; private set; } = MapMode.Radar;
        public bool IsGlobeOpen => Mode == MapMode.Globe;
        public int WarpFactor { get; private set; } = 1;

        public bool BakeDone { get; private set; }
        public double BakeTimeS { get; private set; }
        public int PeaksCount => peaks.Count;
        public int CitiesCount => cities.Count;

        public bool HasWaypoint { get; private set; }
        public PVec3 WaypointDir { get; private set; }
        public double WaypointElevM { get; private set; }
        public string WaypointName { get; private set; } = "";
        public PVec3 RouteStartDir { get; private set; }
        public StripInfo ActiveStrip { get; private set; }
        public bool HasActiveStrip => HasWaypoint && ActiveStrip.Found;

        public float RadarViewM = 40000f;
        public bool ShowPeakPins = true;
        public bool ShowCityPins = true;
        public bool ShowRoads = true;
        public bool CursorUnlocked { get; private set; }
        public bool IsCursorUnlocked => Mode == MapMode.Globe || CursorUnlocked;

        public double DistanceToWaypointM => (HasWaypoint && HasVehicle)
            ? PlanetNavigation.GreatCircleDistanceM(VehicleDir, WaypointDir)
            : 0.0;

        bool hasPendingJump;
        ApproachJumpRequest pendingJump;
        bool hasPendingCarJump;
        PVec3 pendingCarJumpDir;
        public bool CarJumpBusy { get; private set; }
        public string CarJumpStatus { get; private set; }
        float carJumpStatusUntil;
        CursorLockMode carPrevLock = CursorLockMode.None;
        bool carPrevVisible = true;
        bool savedCarCursor;

        MapMode preGlobeMode = MapMode.Radar;
        GameObject globeRoot;
        Camera globeCam;
        RenderTexture globeRt;
        readonly Texture2D[] cubeTex = new Texture2D[6];
        readonly Color32[][] pendingFacePixels = new Color32[6][];
        readonly Material[] faceMats = new Material[6];
        readonly List<Mesh> ownedMeshes = new List<Mesh>();
        Stopwatch bakeSw;
        int uploadedFaces;

        readonly List<PeakInfo> peaks = new List<PeakInfo>();
        readonly List<CityPin> cities = new List<CityPin>();
        readonly List<RoadSeg> globeRoads = new List<RoadSeg>();
        Task bakeCoordinatorTask;
        volatile bool workerDataReady;
        List<PeakInfo> workerPeaks;
        List<CityPin> workerCities;
        List<RoadSeg> workerGlobeRoads;

        // Corner radar state
        Texture2D radarTex;
        Task radarTask;
        volatile bool radarReady;
        Color32[] radarBuf;
        PVec3 radarCenterDir;
        PVec3 radarPendingDir;
        float radarBakedRangeM;
        float radarPendingRangeM;
        bool hasRadarCenter;

        // UI & Globe camera orbit
        float globeYawDeg;
        float globePitchDeg = 20f;
        float globeDist = 2.65f;
        bool draggingGlobe;
        Vector2 lastMouse;
        Vector2 downMouse;

        const float GlobeMinDist = 1.55f;
        const float DetailMaxSpanM = 12000f;
        const float DetailMinSpanM = 450f;
        const float StreetSpanM = 1000f, StreetMarginM = 250f;
        const int StreetLevel = 3;
        const float OverviewSpanM = 22000f;
        const float CarRoadSnapM = 40f;
        const float DetailTileSpanM = 6000f;
        const int DetailTextureSize = 256;
        const int DetailCacheLimit = 48;
        const float DetailHaloM = 120f;
        // The cache belongs to this car map and its fixed AnchorWorld (seed and terrain profile).
        readonly Dictionary<DetailTileId, DetailTile> detailTiles = new Dictionary<DetailTileId, DetailTile>();
        readonly CancellationTokenSource detailCancel = new CancellationTokenSource();
        readonly List<DetailTileId> detailWanted = new List<DetailTileId>();
        readonly HashSet<DetailTileId> detailProtected = new HashSet<DetailTileId>();
        LocalMap detailView, detailPending, detailFocus, detailWarm, streetView, sectorOverview;
        PVec3? centeredCarGlobe;
        Vector2? globeAimStart;
        bool globeAimMoved;
        Task<DetailTile> detailTask;
        long tileDispatchedAt;
        float detailRetryAfter, detailRequestedAt, transitionUntil, transitionMaxFrame;
        float detailMissUntil;
        double detailMaxBuild, detailMaxUpload;
        int detailPeakTiles;
        bool detailPanStarted;
        bool hasRoadProbe;
        LocalMap roadProbe;
        public bool PrepareCarMap = true;

        Texture2D arrowTex;
        Texture2D whiteTex;
        Texture2D panelBgTex;
        Texture2D pinTex;
        GUIStyle labelStyle;
        GUIStyle smallStyle;
        GUIStyle btnStyle;
        GUIStyle titleStyle;

        public void Init(PlaneController plane, PlanetView pv, ulong seed, Camera mainCam, bool manualInput)
        {
            Plane = plane;
            IsCarMode = false;
            PView = pv;
            Seed = seed;
            Profile = pv != null ? pv.Profile : PlanetColors.ActiveProfile;
            ManualInputEnabled = manualInput;
            if (mainCam != null) mainCam.cullingMask &= ~(1 << GlobeLayer);

            BuildGlobeRig();
            if (HasVehicle) CenterGlobeOn(VehicleDir);
            ApplyCursorState();
            BeginBake();
        }

        public void InitCar(PlanetView pv, ulong seed, Camera mainCam, bool manualInput, Func<PVec3> getDir, Func<PVec3> getFwd, Func<float> getHdg)
        {
            Plane = null;
            IsCarMode = true;
            ExternalDir = getDir;
            ExternalFwd = getFwd;
            ExternalHeadingDeg = getHdg;
            PView = pv;
            Seed = seed;
            Profile = pv != null ? pv.Profile : PlanetColors.ActiveProfile;
            ManualInputEnabled = manualInput;
            if (mainCam != null) mainCam.cullingMask &= ~(1 << GlobeLayer);

            BuildGlobeRig();
            if (HasVehicle) CenterGlobeOn(VehicleDir);
            BeginBake();
        }

        void ApplyCursorState()
        {
            if (!ManualInputEnabled) return;
            try
            {
                if (!IsCarMode)
                {
                    bool unlock = Mode == MapMode.Globe || CursorUnlocked;
                    Cursor.lockState = unlock ? CursorLockMode.None : CursorLockMode.Locked;
                    Cursor.visible = unlock;
                }
                else
                {
                    if (Mode == MapMode.Globe)
                    {
                        if (!savedCarCursor)
                        {
                            carPrevLock = Cursor.lockState;
                            carPrevVisible = Cursor.visible;
                            savedCarCursor = true;
                        }
                        Cursor.lockState = CursorLockMode.None;
                        Cursor.visible = true;
                    }
                    else if (savedCarCursor)
                    {
                        Cursor.lockState = carPrevLock;
                        Cursor.visible = carPrevVisible;
                        savedCarCursor = false;
                    }
                }
            }
            catch { }
        }

        public void SetMode(MapMode mode)
        {
            if (mode == Mode) return;
            if (mode == MapMode.Globe)
            {
                preGlobeMode = Mode == MapMode.Globe ? MapMode.Radar : Mode;
                if (HasVehicle)
                {
                    PVec3 vd = VehicleDir;
                    PVec3 focus = HasWaypoint && !IsCarMode
                        ? PlanetNavigation.GreatCirclePoint(vd, WaypointDir, 0.5)
                        : vd;
                    CenterGlobeOn(focus);
                }
            }
            Mode = mode;
            detailView = detailPending = detailFocus = sectorOverview = null;
            draggingGlobe = false;
            UpdateGlobeActive();
            ApplyCursorState();
        }

        public void CycleMode()
        {
            if (Mode == MapMode.Radar) SetMode(MapMode.Globe);
            else if (Mode == MapMode.Globe) SetMode(MapMode.Off);
            else SetMode(MapMode.Radar);
        }

        public void ToggleGlobe()
        {
            if (Mode == MapMode.Globe) SetMode(preGlobeMode);
            else SetMode(MapMode.Globe);
        }

        public void SetWaypoint(PVec3 dir, string name, bool resolveStrip = true)
        {
            PVec3 d = dir.Normalized();
            var surf = PlanetColors.Surface(Seed, Profile);
            WaypointDir = d;
            WaypointElevM = Math.Max(0.0, surf.Height(d));
            WaypointName = string.IsNullOrEmpty(name) ? "Waypoint" : name;
            HasWaypoint = true;
            RouteStartDir = HasVehicle ? VehicleDir : d;
            if (resolveStrip && !IsCarMode)
            {
                ActiveStrip = PlanetNavigation.FindMountainStrip(surf, d, 15000.0);
                if (ActiveStrip.Found)
                {
                    WaypointDir = ActiveStrip.CenterDir;
                    WaypointElevM = ActiveStrip.ElevationM;
                }
            }
            else
            {
                ActiveStrip = default;
            }
        }

        public void ClearWaypoint()
        {
            HasWaypoint = false;
            ActiveStrip = default;
            WaypointName = "";
        }

        public void SetPeakWaypoint(int rankIndex)
        {
            if (peaks.Count == 0) return;
            int idx = Mathf.Clamp(rankIndex, 0, peaks.Count - 1);
            SetWaypoint(peaks[idx].Dir, peaks[idx].Name, true);
        }

        public bool TryGetPeak(int index, out PeakInfo peak)
        {
            if (index >= 0 && index < peaks.Count) { peak = peaks[index]; return true; }
            peak = default;
            return false;
        }

        public void RequestApproachJump()
        {
            if (!HasWaypoint || !HasVehicle) return;
            if (IsCarMode)
            {
                if (CarJumpBusy || hasPendingCarJump) return;
                pendingCarJumpDir = WaypointDir;
                hasPendingCarJump = true;
                CarJumpBusy = true;
                CarJumpStatus = "Drive Jump · loading ground";
                if (Mode == MapMode.Globe) SetMode(preGlobeMode);
                return;
            }
            if (Plane == null) return;
            PVec3 target = ActiveStrip.Found ? ActiveStrip.CenterDir : WaypointDir;
            double targetElev = ActiveStrip.Found ? ActiveStrip.ElevationM : WaypointElevM;
            double curDist = PlanetNavigation.GreatCircleDistanceM(Plane.PlanetDir, target);
            bool isFinal8Km = curDist > 4000.0 && curDist < 30000.0;
            double jumpDistM = isFinal8Km ? 8000.0 : 25000.0;

            PVec3 fwd;
            if (ActiveStrip.Found)
            {
                // Pick the lower-terrain approach side of the valley strip (fallback to nearest side if terrain is equal)
                var sf = PlanetColors.Surface(Seed);
                double sumPos = 0.0, sumNeg = 0.0;
                for (double s = 1000.0; s <= 5000.0; s += 1000.0)
                {
                    double a = s / CubeSphere.Radius;
                    PVec3 pPos = (target * Math.Cos(a) - ActiveStrip.ForwardDir * Math.Sin(a)).Normalized();
                    PVec3 pNeg = (target * Math.Cos(a) + ActiveStrip.ForwardDir * Math.Sin(a)).Normalized();
                    sumPos += sf.Height0(pPos);
                    sumNeg += sf.Height0(pNeg);
                }
                if (Math.Abs(sumPos - sumNeg) > 40.0)
                {
                    fwd = sumPos <= sumNeg ? ActiveStrip.ForwardDir : -ActiveStrip.ForwardDir;
                }
                else
                {
                    double dStart = PlanetNavigation.GreatCircleDistanceM(Plane.PlanetDir, ActiveStrip.StartDir);
                    double dEnd = PlanetNavigation.GreatCircleDistanceM(Plane.PlanetDir, ActiveStrip.EndDir);
                    fwd = dStart <= dEnd ? ActiveStrip.ForwardDir : -ActiveStrip.ForwardDir;
                }
            }
            else
            {
                PVec3 toTgt = target - Plane.PlanetDir * PVec3.Dot(target, Plane.PlanetDir);
                if (toTgt.Length < 1e-6) PlanetNavigation.TangentNorthEast(target, out _, out toTgt);
                fwd = toTgt.Normalized();
            }

            // Place jumpDistM upstream along -fwd from target
            double ang = jumpDistM / CubeSphere.Radius;
            PVec3 jumpDir = (target * Math.Cos(ang) - fwd * Math.Sin(ang)).Normalized();
            PVec3 jumpFwd = (fwd * Math.Cos(ang) + target * Math.Sin(ang)).Normalized();

            var surf = PlanetColors.Surface(Seed);
            double maxAheadGround = Math.Max(0.0, surf.Height(jumpDir));
            for (double s = 1000.0; s <= jumpDistM; s += 1000.0)
            {
                double a = s / CubeSphere.Radius;
                PVec3 p = (jumpDir * Math.Cos(a) + jumpFwd * Math.Sin(a)).Normalized();
                double h = Math.Max(0.0, surf.Height(p));
                if (h > maxAheadGround) maxAheadGround = h;
            }

            double altMsl = Math.Max(targetElev + (isFinal8Km ? 450.0 : 900.0), maxAheadGround + (isFinal8Km ? 250.0 : 400.0));
            pendingJump = new ApproachJumpRequest
            {
                JumpDir = jumpDir,
                ForwardDir = jumpFwd,
                AltMslM = altMsl,
                SpeedMs = isFinal8Km ? 78f : 95f,
                IsFinal8Km = isFinal8Km
            };
            hasPendingJump = true;
            WarpFactor = 1;
            if (PView != null) PView.Streamer.P.MaxClearanceM = 2200.0;
            if (Mode == MapMode.Globe) SetMode(preGlobeMode);
        }

        public bool TryConsumeApproachJump(out ApproachJumpRequest req)
        {
            if (!hasPendingJump) { req = default; return false; }
            hasPendingJump = false;
            req = pendingJump;
            return true;
        }

        public bool TryConsumeCarJump(out PVec3 targetDir)
        {
            if (!hasPendingCarJump) { targetDir = default; return false; }
            hasPendingCarJump = false;
            targetDir = pendingCarJumpDir;
            return true;
        }

        public void FinishCarJump(string status)
        {
            CarJumpBusy = false;
            CarJumpStatus = status;
            carJumpStatusUntil = Time.unscaledTime + 5f;
        }

        public bool CarRoadReady(PVec3 target)
        {
            if (roadProbe == null || (roadProbe.Center - target).Length > 1e-8)
                roadProbe = NewDetailView(target, CarRoadSnapM * 2f);
            hasRoadProbe = !detailTiles.ContainsKey(TileAt(roadProbe.Area.Id, 0, roadProbe.Position));
            return !hasRoadProbe;
        }

        public bool TryFindCarRoad(PVec3 target, out PVec3 point, out PVec3 heading, out float height)
        {
            LocalMap view = roadProbe != null && (roadProbe.Center - target).Length < 1e-8
                ? roadProbe : NewDetailView(target, CarRoadSnapM * 2f);
            return PickRoad(view.Area, view.Position, CarRoadSnapM, out point, out heading, out height);
        }

        public Vector3 WaypointWorldPos(PlanetFrame frame)
        {
            PVec3 d = ActiveStrip.Found ? ActiveStrip.CenterDir : WaypointDir;
            double elev = ActiveStrip.Found ? ActiveStrip.ElevationM : WaypointElevM;
            return frame.ToUnity(d * (CubeSphere.Radius + elev));
        }

        void BeginBake()
        {
            bakeSw = Stopwatch.StartNew();
            ulong s = Seed;
            PlanetTerrainProfile prof = Profile;
            bakeCoordinatorTask = Task.Run(() =>
            {
                var faceTasks = new Task[4];
                int[] faceOrder = { 0, 1, 2, 3, 4, 5 };
                int nextIdx = 0;
                object lockObj = new object();

                for (int w = 0; w < 4; w++)
                {
                    faceTasks[w] = Task.Run(() =>
                    {
                        var surf = new PlanetSurface(s, prof);
                        while (true)
                        {
                            int fi;
                            lock (lockObj)
                            {
                                if (nextIdx >= faceOrder.Length) break;
                                fi = faceOrder[nextIdx++];
                            }
                            var buf = new Color32[CubeSize * CubeSize];
                            double step = 2.0 / CubeSize;
                            for (int y = 0; y < CubeSize; y++)
                            {
                                double b = -1.0 + (y + 0.5) * step;
                                int rowOff = y * CubeSize;
                                for (int x = 0; x < CubeSize; x++)
                                {
                                    double a = -1.0 + (x + 0.5) * step;
                                    PVec3 dir = CubeSphere.FromFaceAB(fi, a, b);
                                    double h = surf.Height0(dir);
                                    Color32 c = PlanetColors.Of(h, h > 40 && h < 1600 ? 0.35f : 0f, (float)Math.Abs(dir.Y));
                                    buf[rowOff + x] = c;
                                }
                            }
                            pendingFacePixels[fi] = buf;
                        }
                    });
                }

                // Scan peaks, major settlements & road network concurrently with face workers
                PVec3 startDir = HasVehicle ? VehicleDir : new PVec3(0, 1, 0);
                var metaTask = Task.Run(() =>
                {
                    var metaSurf = new PlanetSurface(s, prof);
                    workerPeaks = PlanetNavigation.ScanPeaks(metaSurf, 8, 1500.0, 500000.0);
                    workerCities = ScanMajorCities(s, prof, metaSurf);
                    workerGlobeRoads = ScanGlobeRoads(s, prof, metaSurf, workerCities, startDir);
                });

                Task.WaitAll(faceTasks);
                metaTask.Wait();
                workerDataReady = true;
            });
        }

        static List<CityPin> ScanMajorCities(ulong seed, PlanetTerrainProfile prof, PlanetSurface surf)
        {
            var sf = new SettlementField(seed, surf);
            var seen = new HashSet<ulong>();
            var list = new List<CityPin>(48);
            if (prof == PlanetTerrainProfile.V2)
            {
                var v2Spawns = Planet2Spawns.FindSpawns(surf);
                for (int i = 0; i < v2Spawns.Length; i++)
                {
                    if (v2Spawns[i].Id == "p20_orbit") continue;
                    list.Add(new CityPin
                    {
                        Dir = v2Spawns[i].Dir,
                        HeightM = v2Spawns[i].GroundM,
                        Class = SettlementClass.City,
                        Name = v2Spawns[i].Id
                    });
                }
            }
            const int n = 512;
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            for (int i = 0; i < n; i++)
            {
                double y = 1.0 - 2.0 * (i + 0.5) / n;
                double r = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
                double ph = i * golden;
                var d = new PVec3(r * Math.Cos(ph), y, r * Math.Sin(ph));
                RegionId cell = CubeSphere.RegionOf(d, AnchorParams.Level[2]); // City level 9
                Settlement st = sf.Cell(cell);
                if (st != null && seen.Add(st.Id))
                {
                    list.Add(new CityPin
                    {
                        Dir = st.Dir,
                        HeightM = st.HeightM,
                        Class = st.Class,
                        Name = (st.Coast ? "Port " : "City ") + st.Cell
                    });
                }
            }
            // Also include P1 city (block A) if seed == 1 and not already captured
            if (seed == 1UL && PlanetSpawn.Find("p1", out PlanetSpawn p1))
            {
                var near = sf.Within(p1.Dir, 5000.0, 1, 2);
                foreach (var st in near)
                {
                    if (seen.Add(st.Id))
                    {
                        list.Add(new CityPin
                        {
                            Dir = st.Dir,
                            HeightM = st.HeightM,
                            Class = st.Class,
                            Name = "P1 " + st.Class
                        });
                    }
                }
            }
            return list;
        }

        static List<RoadSeg> ScanGlobeRoads(ulong seed, PlanetTerrainProfile prof, PlanetSurface surf, List<CityPin> cities, PVec3 startDir)
        {
            var sf = new SettlementField(seed, surf);
            var seenLinks = new HashSet<ulong>();
            var roads = new List<RoadSeg>(256);

            void CollectFrom(Settlement st)
            {
                if (st == null) return;
                foreach (var l in sf.LinksOf(st))
                {
                    if (seenLinks.Add(l.Key))
                    {
                        roads.Add(new RoadSeg { A = l.A.Dir, B = l.B.Dir, Layer = (byte)l.Layer });
                    }
                }
            }

            if (cities != null)
            {
                for (int i = 0; i < cities.Count; i++)
                {
                    foreach (var st in sf.Within(cities[i].Dir, 1500.0, 1, 2))
                        CollectFrom(st);
                }
            }
            foreach (var st in sf.Within(startDir, 70000.0, 1, 2))
                CollectFrom(st);

            return roads;
        }

        void BuildGlobeRig()
        {
            globeRoot = new GameObject("PlanetGlobeRig");
            globeRoot.transform.position = new Vector3(0f, -25000f, 0f);
            globeRoot.layer = GlobeLayer;

            Material baseMat = Resources.Load<Material>("Kn5/Kn5_Opaque");
            Shader fallbackSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");

            for (int f = 0; f < 6; f++)
            {
                cubeTex[f] = new Texture2D(CubeSize, CubeSize, TextureFormat.RGBA32, false)
                {
                    name = "GlobeFace_" + f,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                var mat = baseMat != null ? new Material(baseMat) : new Material(fallbackSh);
                mat.name = "GlobeFaceMat_" + f;
                mat.color = Color.white;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.08f);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
                mat.mainTexture = cubeTex[f];
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", cubeTex[f]);
                faceMats[f] = mat;

                var faceGo = new GameObject("GlobeFace_" + f);
                faceGo.layer = GlobeLayer;
                faceGo.transform.SetParent(globeRoot.transform, false);
                Mesh m = BuildCubeFaceMesh(f, 16);
                ownedMeshes.Add(m);
                faceGo.AddComponent<MeshFilter>().sharedMesh = m;
                var mr = faceGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            globeRt = new RenderTexture(512, 512, 16, RenderTextureFormat.ARGB32)
            {
                name = "PlanetGlobeRT"
            };
            globeRt.Create();

            var camGo = new GameObject("GlobeCamera");
            camGo.layer = GlobeLayer;
            camGo.transform.SetParent(globeRoot.transform, false);
            globeCam = camGo.AddComponent<Camera>();
            globeCam.cullingMask = 1 << GlobeLayer;
            globeCam.clearFlags = CameraClearFlags.SolidColor;
            globeCam.backgroundColor = new Color(0.02f, 0.04f, 0.08f, 1f);
            globeCam.nearClipPlane = 0.2f;
            globeCam.farClipPlane = 20f;
            globeCam.fieldOfView = 42f;
            globeCam.targetTexture = globeRt;

            UpdateGlobeCameraPose();
            UpdateGlobeActive();
        }

        static Mesh BuildCubeFaceMesh(int face, int segs)
        {
            int vPerSide = segs + 1;
            var verts = new Vector3[vPerSide * vPerSide];
            var norms = new Vector3[vPerSide * vPerSide];
            var uvs = new Vector2[vPerSide * vPerSide];
            var tris = new int[segs * segs * 6];

            for (int j = 0; j < vPerSide; j++)
            {
                double v = (double)j / segs;
                double b = -1.0 + 2.0 * v;
                for (int i = 0; i < vPerSide; i++)
                {
                    double u = (double)i / segs;
                    double a = -1.0 + 2.0 * u;
                    PVec3 d = CubeSphere.FromFaceAB(face, a, b);
                    int idx = j * vPerSide + i;
                    var p = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
                    verts[idx] = p;
                    norms[idx] = p;
                    uvs[idx] = new Vector2((float)u, (float)v);
                }
            }

            int t = 0;
            for (int j = 0; j < segs; j++)
            {
                for (int i = 0; i < segs; i++)
                {
                    int a = j * vPerSide + i;
                    int b = a + 1;
                    int c = a + vPerSide;
                    int d = c + 1;
                    tris[t++] = a; tris[t++] = b; tris[t++] = c;
                    tris[t++] = b; tris[t++] = d; tris[t++] = c;
                }
            }

            var mesh = new Mesh { name = "GlobeFaceMesh_" + face };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        void UpdateGlobeActive()
        {
            bool open = Mode == MapMode.Globe && detailView == null;
            if (globeRoot != null) globeRoot.SetActive(open);
            if (globeCam != null) globeCam.enabled = open;
        }

        void CenterGlobeOn(PVec3 dir)
        {
            PVec3 d = dir.Normalized();
            if (IsCarMode)
            {
                centeredCarGlobe = d;
                globeAimStart = null;
                globeAimMoved = false;
            }
            globeYawDeg = Mathf.Atan2((float)d.X, (float)d.Z) * Mathf.Rad2Deg;
            globePitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp((float)d.Y, -1f, 1f)) * Mathf.Rad2Deg, -82f, 82f);
            UpdateGlobeCameraPose();
        }

        void RecenterOnVehicle()
        {
            PVec3 dir = VehicleDir;
            CenterGlobeOn(dir);
            detailPending = detailFocus = null;
            if (detailView != null)
                detailView = NewDetailView(dir, detailView.SpanM);
            UpdateSectorOverview();
        }

        void UpdateGlobeCameraPose()
        {
            if (globeCam == null || globeRoot == null) return;
            float yr = globeYawDeg * Mathf.Deg2Rad;
            float pr = globePitchDeg * Mathf.Deg2Rad;
            float cp = Mathf.Cos(pr);
            Vector3 dir = new Vector3(cp * Mathf.Sin(yr), Mathf.Sin(pr), cp * Mathf.Cos(yr));
            Vector3 center = globeRoot.transform.position;
            globeCam.transform.position = center + dir * globeDist;
            globeCam.transform.LookAt(center, Vector3.up);
        }

        void Update()
        {
            if (!CarJumpBusy && CarJumpStatus != null && Time.unscaledTime >= carJumpStatusUntil)
                CarJumpStatus = null;
            // Upload finished cubemap faces one per frame without blocking main thread
            if (!BakeDone && uploadedFaces < 6)
            {
                for (int f = 0; f < 6; f++)
                {
                    Color32[] px = pendingFacePixels[f];
                    if (px != null)
                    {
                        pendingFacePixels[f] = null;
                        cubeTex[f].SetPixels32(px);
                        cubeTex[f].Apply(false, true); // upload to GPU & free CPU copy
                        uploadedFaces++;
                        break;
                    }
                }
                if (workerDataReady && peaks.Count == 0 && workerPeaks != null)
                {
                    peaks.AddRange(workerPeaks);
                    if (workerCities != null) cities.AddRange(workerCities);
                    if (workerGlobeRoads != null) globeRoads.AddRange(workerGlobeRoads);
                }
                if (uploadedFaces == 6 && workerDataReady)
                {
                    BakeDone = true;
                    BakeTimeS = bakeSw.Elapsed.TotalSeconds;
                }
            }

            // Upload finished corner radar texture
            if (radarReady && radarBuf != null)
            {
                radarReady = false;
                if (radarTex == null)
                {
                    radarTex = new Texture2D(RadarTexSize, RadarTexSize, TextureFormat.RGBA32, false)
                    {
                        name = "PlanetRadarTex",
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                }
                radarTex.SetPixels32(radarBuf);
                radarTex.Apply(false, false);
                radarCenterDir = radarPendingDir;
                radarBakedRangeM = radarPendingRangeM;
                hasRadarCenter = true;
            }

            // Kick off background radar bake if needed
            if (Mode == MapMode.Radar && HasVehicle && (radarTask == null || radarTask.IsCompleted))
            {
                PVec3 vd = VehicleDir;
                double moveDist = hasRadarCenter ? PlanetNavigation.GreatCircleDistanceM(vd, radarCenterDir) : double.MaxValue;
                if (!hasRadarCenter || moveDist > RadarViewM * 0.12 || Math.Abs(RadarViewM - radarBakedRangeM) > 100f)
                {
                    StartRadarBake(vd, RadarViewM);
                }
            }

            if (ManualInputEnabled && !CarJumpBusy)
            {
                if (!IsCarMode && Mode != MapMode.Globe && Input.GetKeyDown(KeyCode.Tab))
                {
                    CursorUnlocked = !CursorUnlocked;
                    ApplyCursorState();
                }
                if (Input.GetKeyDown(KeyCode.M)) CycleMode();
                if (Input.GetKeyDown(KeyCode.N)) ToggleGlobe();
                if (Input.GetKeyDown(KeyCode.J) && HasWaypoint) RequestApproachJump();

                if (Mode == MapMode.Radar)
                {
                    if (Input.GetKeyDown(KeyCode.LeftBracket) || Input.GetKeyDown(KeyCode.PageUp))
                        RadarViewM = Mathf.Clamp(RadarViewM * 0.75f, 20000f, 80000f);
                    if (Input.GetKeyDown(KeyCode.RightBracket) || Input.GetKeyDown(KeyCode.PageDown))
                        RadarViewM = Mathf.Clamp(RadarViewM * 1.333f, 20000f, 80000f);
                }

                // Cruise Warp: ',' / '.' when AltAglM > 1500 m
                if (Input.GetKeyDown(KeyCode.Period))
                {
                    if (CanCruiseWarp()) WarpFactor = WarpFactor == 1 ? 4 : 16;
                }
                if (Input.GetKeyDown(KeyCode.Comma))
                {
                    WarpFactor = WarpFactor == 16 ? 4 : 1;
                }
            }

            // Auto-drop Cruise Warp below 1500 m AGL or < 25 km from waypoint
            if (WarpFactor > 1 && !CanCruiseWarp())
            {
                WarpFactor = 1;
            }
            if (PView != null)
            {
                PView.Streamer.P.MaxClearanceM = WarpFactor > 1 ? 1200.0 : 2200.0;
            }

            if (Mode == MapMode.Globe && ManualInputEnabled) HandleGlobeInput();
            if (IsCarMode && PView != null && (PrepareCarMap || Mode == MapMode.Globe || hasRoadProbe))
                UpdateDetailTiles();
        }

        public bool CanCruiseWarp()
        {
            if (Plane == null || Mode == MapMode.Globe) return false;
            if (Plane.AltAglM <= 1500.0) return false;
            if (HasWaypoint && DistanceToWaypointM < 25000.0) return false;
            return true;
        }

        public void SetWarpFactorForTest(int factor)
        {
            WarpFactor = factor;
            if (PView != null) PView.Streamer.P.MaxClearanceM = WarpFactor > 1 ? 1200.0 : 2200.0;
        }

        /// <summary>Advances planet position kinematically along great circle when WarpFactor &gt; 1.</summary>
        public void StepCruiseWarp(float dt, Camera cam, double rebaseM)
        {
            if (WarpFactor <= 1 || Plane == null || PView == null) return;
            double speed = Math.Max(Plane.SpeedMs, 60f);
            double extraDist = (WarpFactor - 1) * speed * dt;
            if (HasWaypoint)
            {
                double rem = DistanceToWaypointM - 25500.0;
                if (rem <= 0.0) { WarpFactor = 1; return; }
                if (extraDist > rem) extraDist = rem;
            }

            PVec3 curPos = PView.Frame.FromUnity(Plane.Body.position);
            PVec3 curDir = curPos.Normalized();
            double altMsl = curPos.Length - CubeSphere.Radius;
            PVec3 fwdP = PView.Frame.DirFromUnity(Plane.Body.rotation * Vector3.forward);
            fwdP = (fwdP - curDir * PVec3.Dot(fwdP, curDir));
            if (fwdP.Length < 1e-6) PlanetNavigation.TangentNorthEast(curDir, out _, out fwdP);
            fwdP = fwdP.Normalized();

            double theta = extraDist / CubeSphere.Radius;
            PVec3 nextDir = (curDir * Math.Cos(theta) + fwdP * Math.Sin(theta)).Normalized();
            PVec3 nextFwd = (fwdP * Math.Cos(theta) - curDir * Math.Sin(theta)).Normalized();

            double gh = PlanetColors.Surface(Seed).Height(nextDir);
            altMsl = Math.Max(altMsl, gh + 1550.0);

            PView.Rebase(nextDir);
            Vector3 posU = PView.Frame.ToUnity(nextDir * (CubeSphere.Radius + altMsl));
            Vector3 fwdU = PView.Frame.DirToUnity(nextFwd);
            fwdU.y = 0f;
            if (fwdU.sqrMagnitude < 1e-4f) fwdU = Vector3.forward;
            fwdU.Normalize();
            Plane.Place(posU, Quaternion.LookRotation(fwdU, Vector3.up), fwdU * (float)speed, false, Plane.AppliedInput.Throttle, false);
            if (Plane.PlaneCam != null) Plane.PlaneCam.Snap();
        }

        void StartRadarBake(PVec3 centerDir, float rangeM)
        {
            radarReady = false;
            radarPendingDir = centerDir.Normalized();
            radarPendingRangeM = rangeM;
            ulong s = Seed;
            PlanetTerrainProfile prof = Profile;
            PVec3 d0 = radarPendingDir;
            float rM = rangeM;
            AnchorWorld anchors = PView != null ? PView.Anchors : null;
            radarTask = Task.Run(() =>
            {
                var surf = new PlanetSurface(s, prof);
                PlanetNavigation.TangentNorthEast(d0, out PVec3 east, out PVec3 north);
                var buf = new Color32[RadarTexSize * RadarTexSize];
                double half = rM * 0.5;
                double step = rM / RadarTexSize;
                for (int y = 0; y < RadarTexSize; y++)
                {
                    double nz = -half + (y + 0.5) * step;
                    int row = y * RadarTexSize;
                    for (int x = 0; x < RadarTexSize; x++)
                    {
                        double ex = -half + (x + 0.5) * step;
                        PVec3 p = (d0 * CubeSphere.Radius + east * ex + north * nz).Normalized();
                        double h = surf.Height0(p);
                        buf[row + x] = PlanetColors.Of(h, h > 40 && h < 1600 ? 0.35f : 0f, (float)Math.Abs(p.Y));
                    }
                }
                DrawRoadsOnRadar(buf, surf, s, d0, east, north, rM, anchors);
                radarBuf = buf;
                radarReady = true;
            });
        }

        static void DrawRoadsOnRadar(Color32[] buf, PlanetSurface surf, ulong seed, PVec3 d0, PVec3 east, PVec3 north, float rangeM, AnchorWorld anchors)
        {
            var sf = new SettlementField(seed, surf);
            var localSettlements = sf.Within(d0, rangeM * 0.85, 0);
            var routedKeys = new HashSet<ulong>();
            var roadCol2 = new Color32(242, 200, 95, 255);  // motorway
            var roadCol1 = new Color32(228, 224, 210, 255); // primary
            var roadCol0 = new Color32(195, 195, 188, 255); // secondary
            var streetCol = new Color32(215, 212, 200, 255);

            void ToPx(PVec3 dir, out int px, out int py)
            {
                PVec3 rel = (dir - d0) * CubeSphere.Radius;
                double ex = PVec3.Dot(rel, east);
                double nz = PVec3.Dot(rel, north);
                px = (int)Math.Round((ex / rangeM + 0.5) * RadarTexSize - 0.5);
                py = (int)Math.Round((nz / rangeM + 0.5) * RadarTexSize - 0.5);
            }

            if (anchors != null)
            {
                try
                {
                    foreach (var rl in anchors.RoutedLinks)
                    {
                        if (rl == null || rl.C == null || !rl.C.Routed) continue;
                        var c = rl.C;
                        if (PlanetNavigation.GreatCircleDistanceM(d0, c.Chart.C) > rangeM * 1.1) continue;
                        routedKeys.Add(c.Link.Key);
                        Color32 col = c.Link.Layer == 2 ? roadCol2 : (c.Link.Layer == 1 ? roadCol1 : roadCol0);
                        int i0 = Math.Max(0, c.TrimStart);
                        int i1 = Math.Min(c.X.Length - 1, c.X.Length - 1 - c.TrimEnd);
                        if (i1 <= i0) { i0 = 0; i1 = c.X.Length - 1; }
                        int prevX = 0, prevY = 0;
                        bool hasPrev = false;
                        for (int i = i0; i <= i1; i += 5)
                        {
                            ToPx(c.Chart.ToDir(c.X[i], c.Z[i]), out int px, out int py);
                            if (hasPrev) PlotRadarLine(buf, prevX, prevY, px, py, col, c.Link.Layer == 2);
                            prevX = px; prevY = py; hasPrev = true;
                        }
                        if (hasPrev)
                        {
                            ToPx(c.Chart.ToDir(c.X[i1], c.Z[i1]), out int px, out int py);
                            PlotRadarLine(buf, prevX, prevY, px, py, col, c.Link.Layer == 2);
                        }
                    }

                    foreach (var w in anchors.Worlds)
                    {
                        if (w == null || w.Streets == null) continue;
                        if (PlanetNavigation.GreatCircleDistanceM(d0, w.S.Dir) > rangeM * 0.85) continue;
                        var d = w.Streets.D;
                        for (int o = 0; o + StreetSet.Stride <= d.Length; o += StreetSet.Stride)
                        {
                            ToPx(w.Chart.ToDir(d[o], d[o + 1]), out int ax, out int ay);
                            ToPx(w.Chart.ToDir(d[o + 2], d[o + 3]), out int bx, out int by);
                            PlotRadarLine(buf, ax, ay, bx, by, streetCol, false);
                        }
                    }
                }
                catch { }
            }

            var seenLinks = new HashSet<ulong>();
            for (int i = 0; i < localSettlements.Count; i++)
            {
                var st = localSettlements[i];
                foreach (var l in sf.LinksOf(st))
                {
                    if (!seenLinks.Add(l.Key) || routedKeys.Contains(l.Key)) continue;
                    ToPx(l.A.Dir, out int ax, out int ay);
                    ToPx(l.B.Dir, out int bx, out int by);
                    Color32 col = l.Layer == 2 ? roadCol2 : (l.Layer == 1 ? roadCol1 : roadCol0);
                    PlotRadarLine(buf, ax, ay, bx, by, col, l.Layer == 2);
                }

                // Draw settlement street ring
                ToPx(st.Dir, out int cx, out int cy);
                int rPx = Math.Max(2, (int)Math.Round(st.RadiusM * 0.65 / rangeM * RadarTexSize));
                const int segs = 12;
                int px0 = 0, py0 = 0, pxFirst = 0, pyFirst = 0;
                for (int k = 0; k < segs; k++)
                {
                    double ang = k * (2.0 * Math.PI / segs);
                    int px = cx + (int)Math.Round(Math.Cos(ang) * rPx);
                    int py = cy + (int)Math.Round(Math.Sin(ang) * rPx);
                    if (k == 0) { pxFirst = px; pyFirst = py; }
                    else PlotRadarLine(buf, px0, py0, px, py, streetCol, false);
                    px0 = px; py0 = py;
                }
                PlotRadarLine(buf, px0, py0, pxFirst, pyFirst, streetCol, false);
            }
        }

        static void PlotRadarLine(Color32[] buf, int x0, int y0, int x1, int y1, Color32 col, bool thick)
        {
            if ((x0 < -4 && x1 < -4) || (x0 >= RadarTexSize + 4 && x1 >= RadarTexSize + 4)) return;
            if ((y0 < -4 && y1 < -4) || (y0 >= RadarTexSize + 4 && y1 >= RadarTexSize + 4)) return;
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            int steps = 0;
            while (true)
            {
                if (x0 >= 0 && x0 < RadarTexSize && y0 >= 0 && y0 < RadarTexSize)
                {
                    buf[y0 * RadarTexSize + x0] = col;
                    if (thick)
                    {
                        if (x0 + 1 < RadarTexSize) buf[y0 * RadarTexSize + (x0 + 1)] = col;
                        if (y0 + 1 < RadarTexSize) buf[(y0 + 1) * RadarTexSize + x0] = col;
                    }
                }
                if (x0 == x1 && y0 == y1) break;
                if (++steps > RadarTexSize * 2) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        Rect GetGlobePanelRect()
        {
            float size = Mathf.Min(Screen.width - 320f, Screen.height - 96f);
            size = Mathf.Clamp(size, 360f, 820f);
            return new Rect((Screen.width - size) * 0.5f - 60f, (Screen.height - size) * 0.5f, size, size);
        }

        static bool ClipAxis(float start, float delta, float half, ref float first, ref float last)
        {
            if (Mathf.Abs(delta) < 0.001f) return Mathf.Abs(start) <= half;
            float a = (-half - start) / delta;
            float b = (half - start) / delta;
            first = Mathf.Max(first, Mathf.Min(a, b));
            last = Mathf.Min(last, Mathf.Max(a, b));
            return first <= last;
        }

        LocalMap NewDetailView(PVec3 center, float span)
        {
            DetailArea nearby = detailView?.Area ?? detailWarm?.Area;
            var area = nearby != null && (nearby.Center - center).Length * CubeSphere.Radius < 24000
                ? nearby : new DetailArea(CubeSphere.RegionOf(center, 9));
            return new LocalMap { Area = area, Position = area.Project(center), SpanM = span };
        }

        static LocalMap NewOverview(LocalMap view)
        {
            // Hold the overview still while the visible rectangle moves within it.
            Vector2 cell = view.Position / DetailTileSpanM;
            var center = new Vector2(Mathf.Round(cell.x), Mathf.Round(cell.y)) * DetailTileSpanM;
            return new LocalMap { Area = view.Area, Position = center, SpanM = OverviewSpanM };
        }

        void UpdateSectorOverview()
        {
            if (detailView == null) { sectorOverview = null; return; }
            Rect detail = detailView.Bounds();
            if (sectorOverview == null || sectorOverview.Area != detailView.Area ||
                !sectorOverview.Bounds().Contains(detail.min) || !sectorOverview.Bounds().Contains(detail.max))
                sectorOverview = NewOverview(detailView);
        }

        static DetailTileId TileAt(RegionId area, int level, Vector2 p)
        {
            float size = DetailTileSpanM / (1 << level);
            return new DetailTileId(area, level, Mathf.FloorToInt(p.x / size), Mathf.FloorToInt(p.y / size));
        }

        static IEnumerable<DetailTileId> Cover(LocalMap view, int level, Rect box)
        {
            var start = TileAt(view.Area.Id, level, box.min);
            var end = TileAt(view.Area.Id, level, box.max);
            yield return TileAt(view.Area.Id, level, view.Position);
            for (int y = start.Y; y <= end.Y; y++)
                for (int x = start.X; x <= end.X; x++)
                {
                    var id = new DetailTileId(view.Area.Id, level, x, y);
                    if (!id.Bounds.Contains(view.Position)) yield return id;
                }
        }

        static int DetailLevel(float span) => Mathf.Clamp(Mathf.FloorToInt(Mathf.Log(DetailMaxSpanM / span, 2f)), 0, 4);

        static PVec3[] DetailCorners(DetailArea area, Rect box) => new[]
        {
            area.Direction(box.min), area.Direction(new Vector2(box.xMax, box.yMin)),
            area.Direction(new Vector2(box.xMin, box.yMax)), area.Direction(box.max)
        };

        // Both projections are gnomonic, so on each nearby face the tile has straight edges.
        // Use the face-space bounding box to visit every potentially covered sector, including cube seams.
        static IEnumerable<SectorId> CoveredSectors(PVec3[] corners)
        {
            for (int face = 0; face < 6; face++)
            {
                PVec3 n = CubeSphere.Normal(face), u = CubeSphere.AxisU(face), v = CubeSphere.AxisV(face);
                double x0 = double.PositiveInfinity, y0 = x0, x1 = double.NegativeInfinity, y1 = x1;
                foreach (PVec3 d in corners)
                {
                    double depth = PVec3.Dot(n, d);
                    if (depth < 0.1) { x0 = double.PositiveInfinity; break; }
                    double x = PVec3.Dot(u, d) / depth, y = PVec3.Dot(v, d) / depth;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
                if (x0 > 1 || x1 < -1 || y0 > 1 || y1 < -1) continue;
                int col0 = SectorIndex(x0), col1 = SectorIndex(x1);
                int row0 = SectorIndex(y0), row1 = SectorIndex(y1);
                for (int row = row0; row <= row1; row++)
                    for (int col = col0; col <= col1; col++) yield return new SectorId(face, row, col);
            }
        }

        static int SectorIndex(double uv)
        {
            int side = SectorId.PerFaceSide;
            return Math.Max(0, Math.Min(side - 1, (int)((0.5 + Math.Atan(uv) * 2 / Math.PI) * side)));
        }

        static List<RoadTriangle> BuildDetailRoads(AnchorWorld anchors, DetailArea area, Rect bounds, CancellationToken cancel)
        {
            // Match the runtime's sector source and triangle ownership rules. Each chart cell is read once per map.
            Rect halo = Rect.MinMaxRect(bounds.xMin - DetailHaloM, bounds.yMin - DetailHaloM,
                bounds.xMax + DetailHaloM, bounds.yMax + DetailHaloM);
            PVec3[] corners = DetailCorners(area, halo);
            var owners = new Dictionary<WorldGenMap, (PlanetRoad.Source Source, HashSet<SectorId> Sectors)>();
            var sources = new List<PlanetRoad.Source>();
            const int stride = QuadSector.Verts;
            var dirs = new PVec3[stride * stride];
            foreach (SectorId id in CoveredSectors(corners))
            {
                cancel.ThrowIfCancellationRequested();
                var sector = new QuadSector(id);
                // PlanetRoad.Sources only reads the four corners.
                dirs[0] = sector.Direction(0, 0);
                dirs[stride - 1] = sector.Direction(stride - 1, 0);
                dirs[dirs.Length - stride] = sector.Direction(0, stride - 1);
                dirs[dirs.Length - 1] = sector.Direction(stride - 1, stride - 1);
                PlanetRoad.Sources(anchors, sector, dirs, sources);
                foreach (var entry in sources)
                {
                    if (!owners.TryGetValue(entry.Map, out var owner))
                    {
                        owner = (entry, new HashSet<SectorId>());
                        owners.Add(entry.Map, owner);
                    }
                    owner.Sectors.Add(id);
                }
            }

            var roads = new List<RoadTriangle>();
            foreach (var owner in owners.Values)
            {
                var s = owner.Source;
                double x0 = double.PositiveInfinity, z0 = x0, x1 = double.NegativeInfinity, z1 = x1;
                foreach (PVec3 dir in corners)
                {
                    s.Ch.ToLocal(dir, out double x, out double z);
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    z0 = Math.Min(z0, z); z1 = Math.Max(z1, z);
                }
                const double margin = 64.0; // Same chart-cell halo as PlanetRoad.Collect.
                float cell = WorldGenMap.CellSize;
                int cx0 = (int)Math.Floor((x0 - margin) / cell), cx1 = (int)Math.Floor((x1 + margin) / cell);
                int cz0 = (int)Math.Floor((z0 - margin) / cell), cz1 = (int)Math.Floor((z1 + margin) / cell);
                bool street = s.Name.StartsWith("settlement ", StringComparison.Ordinal);
                for (int cz = cz0; cz <= cz1; cz++)
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        var id = new ChartCell(cx, cz);
                        if (!s.Map.HasContent(id)) continue;
                        var content = s.Map.BuildSector(id);
                        // RoadPos has the asphalt, patches, deck and tunnel road floor. The separate
                        // bridge and tunnel buffers are rails, piers and tunnel enclosure geometry.
                        for (int i = 0; i < content.RoadIdx.Count; i += 3)
                        {
                            int ia = content.RoadIdx[i], ib = content.RoadIdx[i + 1], ic = content.RoadIdx[i + 2];
                            Vector3 a = content.RoadPos[ia], b = content.RoadPos[ib], c = content.RoadPos[ic];
                            if (Vector3.Cross(b - a, c - a).y <= 0.001f) continue;
                            var mid = SectorId.At(s.Ch.ToDir((a.x + b.x + c.x) / 3.0, (a.z + b.z + c.z) / 3.0));
                            if (!owner.Sectors.Contains(mid)) continue;
                            var piece = new RoadTriangle(area.Project(s.Ch.ToDir(a.x, a.z)), area.Project(s.Ch.ToDir(b.x, b.z)),
                                area.Project(s.Ch.ToDir(c.x, c.z)), new Vector3(a.y, b.y, c.y),
                                new Vector3(content.RoadUv[ia].y, content.RoadUv[ib].y, content.RoadUv[ic].y), street);
                            if (halo.Overlaps(piece.Bounds)) roads.Add(piece);
                        }
                    }
            }
            return roads;
        }

        static DetailTile BuildDetailTile(DetailTileId id, DetailArea area, AnchorWorld anchors,
            List<RoadTriangle> parentRoads, CancellationToken cancel)
        {
            var watch = Stopwatch.StartNew();
            Rect bounds = id.Bounds;
            var roads = parentRoads ?? BuildDetailRoads(anchors, area, bounds, cancel);
            const int size = DetailTextureSize;
            float mPerPx = id.Size / size, pixelTolerance = mPerPx * 0.52f;
            var pixels = new Color32[size * size];
            var heights = new float[pixels.Length];
            var ground = new Color32(23, 36, 42, 255);
            var grid = new Color32(35, 51, 57, 255);
            var street = new Color32(145, 166, 174, 255);
            var corridor = new Color32(250, 208, 119, 255);
            float spacing = NiceLength(id.Size / 6f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float east = bounds.xMin + (x + 0.5f) * mPerPx;
                    float north = bounds.yMin + (y + 0.5f) * mPerPx;
                    bool line = Mathf.Abs(east - Mathf.Round(east / spacing) * spacing) < mPerPx * 0.5f ||
                        Mathf.Abs(north - Mathf.Round(north / spacing) * spacing) < mPerPx * 0.5f;
                    int p = y * size + x;
                    pixels[p] = line ? grid : ground;
                    heights[p] = float.NegativeInfinity;
                }

            foreach (var road in roads)
            {
                cancel.ThrowIfCancellationRequested();
                Rect r = road.Bounds;
                int x0 = Mathf.Max(0, Mathf.FloorToInt((r.xMin - bounds.xMin - pixelTolerance) / mPerPx));
                int x1 = Mathf.Min(size - 1, Mathf.FloorToInt((r.xMax - bounds.xMin + pixelTolerance) / mPerPx));
                int y0 = Mathf.Max(0, Mathf.FloorToInt((r.yMin - bounds.yMin - pixelTolerance) / mPerPx));
                int y1 = Mathf.Min(size - 1, Mathf.FloorToInt((r.yMax - bounds.yMin + pixelTolerance) / mPerPx));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        Vector2 sample = bounds.min + new Vector2(x + 0.5f, y + 0.5f) * mPerPx;
                        int p = y * size + x;
                        if (!road.Contains(sample, 0, out float h))
                        {
                            Vector2 edge = road.ClosestEdge(sample);
                            if ((sample - edge).sqrMagnitude > pixelTolerance * pixelTolerance) continue;
                            road.Contains(edge, 0, out h);
                        }
                        if (h < heights[p]) continue;
                        heights[p] = h;
                        pixels[p] = road.Street ? street : corridor;
                    }
            }
            return new DetailTile { Id = id, Roads = parentRoads == null ? roads : null, Pixels = pixels, BuildMs = watch.Elapsed.TotalMilliseconds };
        }

        bool PickRoad(DetailArea area, Vector2 target, float radius, out PVec3 point, out PVec3 heading, out float height)
        {
            point = area.Direction(target);
            heading = default;
            height = float.NegativeInfinity;
            if (!detailTiles.TryGetValue(TileAt(area.Id, 0, target), out var tile)) return false;
            tile.Used = Time.frameCount;
            float best = radius * radius;
            Vector2 picked = target;
            RoadTriangle found = default;
            foreach (var road in tile.Roads)
            {
                Rect r = road.Bounds;
                if (target.x < r.xMin - radius || target.x > r.xMax + radius ||
                    target.y < r.yMin - radius || target.y > r.yMax + radius) continue;
                bool inside = road.Contains(target, 0.002f, out float h);
                Vector2 p = inside ? target : road.ClosestEdge(target);
                float dist = (target - p).sqrMagnitude;
                if (dist > best) continue;
                if (!inside) road.Contains(p, 0, out h);
                if (dist == best && h <= height) continue;
                best = dist;
                height = h;
                picked = p;
                found = road;
            }
            if (float.IsNegativeInfinity(height)) return false;
            if (best > 0.0001f)
            {
                // Move inside the footprint so a ray on a shared edge still reaches the collider.
                Vector2 inside = (found.A + found.B + found.C) / 3f;
                picked = Vector2.MoveTowards(picked, inside, 0.25f);
                found.Contains(picked, 0, out height);
                foreach (var road in tile.Roads)
                    if (road.Bounds.Contains(picked) && road.Contains(picked, 0, out float h) && h > height)
                    {
                        found = road;
                        height = h;
                    }
            }
            point = area.Direction(picked);
            heading = (area.East * found.Forward.x + area.North * found.Forward.y).Normalized();
            return true;
        }

        bool DetailReady(LocalMap view)
        {
            foreach (var id in Cover(view, 0, view.Bounds()))
                if (!detailTiles.ContainsKey(id)) return false;
            return true;
        }

        void WantDetail(LocalMap view, int level, float margin, bool protect = false)
        {
            foreach (var id in Cover(view, level, view.Bounds(margin)))
            {
                if (protect) detailProtected.Add(id);
                if (!detailTiles.TryGetValue(id, out var tile))
                {
                    if (!detailWanted.Contains(id)) detailWanted.Add(id);
                }
                else if (protect) tile.Used = Time.frameCount;
            }
        }

        void UpdateDetailTiles()
        {
            if (roadBakeActive) return;
            if (transitionUntil > 0)
            {
                transitionMaxFrame = Mathf.Max(transitionMaxFrame, Time.unscaledDeltaTime * 1000f);
                if (Time.unscaledTime >= transitionUntil)
                {
                    UnityEngine.Debug.Log(FormattableString.Invariant(
                        $"[NightRacer] Road map: transition max frame {transitionMaxFrame:F2} ms; tile max build {detailMaxBuild:F2} ms, upload {detailMaxUpload:F2} ms, peak {detailPeakTiles}/{DetailCacheLimit} tiles"));
                    transitionUntil = 0;
                }
            }

            if (PrepareCarMap && HasVehicle &&
                (detailWarm == null || (VehicleDir - detailWarm.Center).Length * CubeSphere.Radius > DetailTileSpanM * 0.5f))
                detailWarm = NewDetailView(VehicleDir, DetailMaxSpanM);
            if (Mode == MapMode.Radar && HasVehicle)
            {
                PVec3 vehicle = VehicleDir;
                // Share the spawn chart with the warm detail view, including at chart boundaries.
                var streetArea = detailWarm?.Area ?? streetView?.Area;
                if (streetArea == null || (streetArea.Center - vehicle).Length * CubeSphere.Radius >= 24000f)
                    streetArea = new DetailArea(CubeSphere.RegionOf(vehicle, 9));
                if (streetView == null || streetView.Area != streetArea)
                    streetView = new LocalMap { Area = streetArea, SpanM = StreetSpanM };
                streetView.Position = streetArea.Project(vehicle);
            }
            UpdateSectorOverview();

            LocalMap view = detailView ?? detailPending ?? detailFocus;
            if (view == null && Mode == MapMode.Globe && globeDist <= 1.78f)
            {
                Rect panel = GetGlobePanelRect();
                view = NewDetailView(DetailFocus(panel.center, panel), DetailMaxSpanM);
            }

            detailWanted.Clear();
            detailProtected.Clear();
            if (hasRoadProbe) WantDetail(roadProbe, 0, 0, true);
                if (view != null)
            {
                WantDetail(view, 0, 0, true);
                int level = DetailLevel(view.SpanM);
                if (level > 0) WantDetail(view, level, 0, true);
                if (sectorOverview != null) WantDetail(sectorOverview, 0, 0, true);
                // Prefetch beyond the viewport after its picking and overview tiles.
                WantDetail(view, 0, DetailTileSpanM * 0.3f);
            }
            else if (Mode != MapMode.Off)
            {
                if (Mode == MapMode.Radar && streetView != null)
                {
                    WantDetail(streetView, 0, StreetMarginM, true);
                    WantDetail(streetView, StreetLevel, StreetMarginM, true);
                }
                if (detailWarm != null) WantDetail(detailWarm, 0, DetailTileSpanM * 0.25f, true);
            }

            if (detailTask != null && detailTask.IsCompleted)
            {
                if (detailTask.Status == TaskStatus.RanToCompletion)
                {
                    var watch = Stopwatch.StartNew();
                    DetailTile tile = detailTask.Result;
                    if (detailTiles.Count >= DetailCacheLimit)
                    {
                        DetailTile oldest = null;
                        foreach (var cached in detailTiles.Values)
                            if ((oldest == null || cached.Used < oldest.Used) && !detailProtected.Contains(cached.Id))
                                oldest = cached;
                        detailTiles.Remove(oldest.Id);
                        Destroy(oldest.Texture);
                    }
                    tile.Texture = new Texture2D(DetailTextureSize, DetailTextureSize, TextureFormat.RGBA32, false)
                    {
                        name = "PlanetRoadTile",
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                    tile.Texture.SetPixels32(tile.Pixels);
                    tile.Texture.Apply(false, true);
                    tile.Pixels = null;
                    tile.Used = Time.frameCount;
                    detailTiles.Add(tile.Id, tile);
                    detailPeakTiles = Math.Max(detailPeakTiles, detailTiles.Count);
                    detailMaxBuild = Math.Max(detailMaxBuild, tile.BuildMs);
                    double uploadMs = watch.Elapsed.TotalMilliseconds;
                    detailMaxUpload = Math.Max(detailMaxUpload, uploadMs);
                    double elapsedMs = (Stopwatch.GetTimestamp() - tileDispatchedAt) * 1000.0 / Stopwatch.Frequency;
                    UnityEngine.Debug.Log(FormattableString.Invariant(
                        $"[NightRacer] Road tile upload L{tile.Id.Level} ({tile.Id.X},{tile.Id.Y}) wait={Math.Max(0, elapsedMs - tile.BuildMs - uploadMs):F2} ms upload={uploadMs:F2} ms resident={detailTiles.Count}/{DetailCacheLimit}"));
                }
                else if (detailTask.IsFaulted)
                {
                    UnityEngine.Debug.LogWarning("[NightRacer] Road tile preparation failed: " + detailTask.Exception.GetBaseException().Message);
                    detailRetryAfter = Time.unscaledTime + 1f;
                }
                detailTask = null;
            }

            if (detailPending != null && !draggingGlobe && DetailReady(detailPending))
            {
                detailView = detailPending;
                detailPending = null;
                UpdateSectorOverview();
                UpdateGlobeActive();
                transitionUntil = Time.unscaledTime + 0.5f;
                transitionMaxFrame = 0;
                UnityEngine.Debug.Log(FormattableString.Invariant(
                    $"[NightRacer] Road map: first detail coverage ready in {(Time.unscaledTime - detailRequestedAt) * 1000f:F1} ms at {detailView.Area.Id} ({detailView.Position.x:F1}, {detailView.Position.y:F1})"));
            }

            if (detailTask != null || detailWanted.Count == 0 || Time.unscaledTime < detailRetryAfter) return;

            int next = detailWanted.FindIndex(id => !detailTiles.ContainsKey(id));
            if (next < 0) return;
            DetailTileId id = detailWanted[next];
            if (!id.Equals(id.Parent) && !detailTiles.ContainsKey(id.Parent)) id = id.Parent;
            List<RoadTriangle> parentRoads = id.Level == 0 ? null : detailTiles[id.Parent].Roads;
            var area = new DetailArea(id.Area);
            var anchors = PView.Anchors;
            var cancel = detailCancel.Token;
            var seed = Seed; var profile = Profile; var bundle = roadBundlePath; var cache = roadCachePath;
            tileDispatchedAt = Stopwatch.GetTimestamp();
            detailTask = Task.Run(() => LoadOrBuildTile(id, area, anchors, parentRoads, cancel, seed, profile, bundle, cache), cancel);
        }

        void HandleGlobeInput()
        {
            if (IsCarMode && (Cursor.lockState != CursorLockMode.None || !Cursor.visible))
                ApplyCursorState();
            Rect panel = GetGlobePanelRect();
            Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (detailView == null && centeredCarGlobe.HasValue)
            {
                // Unlocking the driving cursor can leave it at screen centre, offset from the globe panel.
                if (!globeAimStart.HasValue) globeAimStart = mouse;
                if ((mouse - globeAimStart.Value).sqrMagnitude > 16f * 16f) globeAimMoved = true;
            }

            float scroll = !IsCarMode || panel.Contains(mouse) ? Input.mouseScrollDelta.y : 0f;
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.Plus)) scroll += 1f;
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) scroll -= 1f;
            if (Mathf.Abs(scroll) > 1e-4f && !draggingGlobe) ZoomGlobe(scroll, mouse, panel);

            if (Input.GetKeyDown(KeyCode.Home) && HasVehicle) RecenterOnVehicle();

            if (Input.GetMouseButtonDown(0) && panel.Contains(mouse))
            {
                draggingGlobe = true;
                downMouse = lastMouse = mouse;
                detailPanStarted = false;
            }
            if (draggingGlobe && (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0)))
            {
                bool firstMove = !detailPanStarted && (mouse - downMouse).sqrMagnitude >= 36f;
                if (firstMove) detailPanStarted = true;
                if (detailPanStarted)
                {
                    Vector2 delta = mouse - (firstMove ? downMouse : lastMouse);
                    if (detailView != null)
                    {
                        PanDetail(delta, panel);
                        // Keep a single chart through a drag (including tile boundaries).
                        if (!Input.GetMouseButton(0) && detailView.Position.sqrMagnitude > 48000f * 48000f)
                            detailView = NewDetailView(detailView.Center, detailView.SpanM);
                    }
                    else
                    {
                        detailPending = detailFocus = null;
                        centeredCarGlobe = null;
                        globeYawDeg -= delta.x * 0.35f;
                        globePitchDeg = Mathf.Clamp(globePitchDeg + delta.y * 0.35f, -84f, 84f);
                        UpdateGlobeCameraPose();
                    }
                }
                lastMouse = mouse;
                if (Input.GetMouseButtonUp(0) && !detailPanStarted && panel.Contains(mouse))
                {
                    if (detailView != null) TrySetDetailWaypoint(mouse, panel);
                    else
                    {
                        detailPending = null;
                        TryClickGlobe(mouse, panel);
                    }
                }
            }
            if (!Input.GetMouseButton(0)) draggingGlobe = false;
            if (Input.GetMouseButtonDown(1) && panel.Contains(mouse)) ClearWaypoint();
        }

        bool TrySetDetailWaypoint(Vector2 mouse, Rect rect)
        {
            if (detailView == null) return false;
            Vector2 p = DetailPositionAt(mouse, rect);
            if (!detailTiles.ContainsKey(TileAt(detailView.Area.Id, 0, p)))
            {
                detailMissUntil = Time.unscaledTime + 2f;
                return false;
            }
            bool nearRoad = PickRoad(detailView.Area, p, Mathf.Min(100f, 14f * detailView.SpanM / rect.width),
                out PVec3 dir, out _, out float height);
            SetWaypoint(dir, nearRoad ? "Road waypoint" : "Surface waypoint", false);
            if (nearRoad) WaypointElevM = height;
            // Keep the tile projection used by the click across closing the map for a jump.
            roadProbe = new LocalMap { Area = detailView.Area, Position = detailView.Area.Project(dir), SpanM = CarRoadSnapM * 2f };
            return true;
        }

        void PanDetail(Vector2 delta, Rect panel)
        {
            detailView.Position -= new Vector2(delta.x, -delta.y) * (detailView.SpanM / panel.width);
        }

        public bool StreetCoverageReady
        {
            get
            {
                if (streetView == null) return false;
                foreach (var id in Cover(streetView, StreetLevel, streetView.Bounds()))
                    if (!detailTiles.ContainsKey(id)) return false;
                return true;
            }
        }

        public bool CheckStreetBoundary(out Vector2 crossing, out string area)
        {
            crossing = default;
            area = streetView?.Area.Id.ToString() ?? "";
            if (!StreetCoverageReady) return false;
            Rect window = streetView.Bounds();
            foreach (var id in Cover(streetView, 0, window))
            {
                if (!detailTiles.TryGetValue(id, out var tile)) continue;
                foreach (var road in tile.Roads)
                {
                    if (!window.Overlaps(road.Bounds)) continue;
                    // Cross a fine tile edge inside one road footprint, in the visible window.
                    for (int edge = 0; edge < 3; edge++)
                    {
                        Vector2 a = edge == 0 ? road.A : edge == 1 ? road.B : road.C;
                        Vector2 b = edge == 0 ? road.B : edge == 1 ? road.C : road.A;
                        Vector2 mid = (a + b + (road.A + road.B + road.C) / 3f) / 3f;
                        if (!window.Contains(mid) || !window.Contains(a)) continue;
                        var first = TileAt(streetView.Area.Id, StreetLevel, a);
                        var second = TileAt(streetView.Area.Id, StreetLevel, mid);
                        if (first.Equals(second) || !detailTiles.ContainsKey(first) || !detailTiles.ContainsKey(second)) continue;
                        Vector2 inside = Vector2.Lerp(a, mid, 0.001f);
                        if (!TileAt(streetView.Area.Id, StreetLevel, inside).Equals(first) ||
                            !PickRoad(streetView.Area, inside, 0f, out _, out _, out _) ||
                            !PickRoad(streetView.Area, mid, 0f, out _, out _, out _)) continue;
                        crossing = MapPixel(streetView, mid, StreetSpanM);
                        return (streetView.Area.Direction(streetView.Position) - VehicleDir).Length * CubeSphere.Radius < 0.1;
                    }
                }
            }
            return false;
        }

        public bool TryFindOverpassForCheck(PVec3 near, out PVec3 crossing)
        {
            crossing = default;
            if (roadProbe == null || !detailTiles.TryGetValue(TileAt(roadProbe.Area.Id, 0, roadProbe.Position), out var tile))
                return false;
            Vector2 center = roadProbe.Area.Project(near);
            var window = new Rect(center - Vector2.one * 32f, Vector2.one * 64f);
            var nearby = tile.Roads.FindAll(road => window.Overlaps(road.Bounds));
            float best = float.PositiveInfinity;
            for (int y = -32; y <= 32; y += 2)
                for (int x = -32; x <= 32; x += 2)
                {
                    float distance = x * x + y * y;
                    if (distance >= best) continue;
                    var p = center + new Vector2(x, y);
                    float low = float.PositiveInfinity, high = float.NegativeInfinity;
                    foreach (var road in nearby)
                        if (road.Bounds.Contains(p) && road.Contains(p, 0f, out float height))
                        {
                            low = Mathf.Min(low, height);
                            high = Mathf.Max(high, height);
                        }
                    if (high - low <= 1f) continue;
                    best = distance;
                    crossing = roadProbe.Area.Direction(p);
                }
            return !float.IsPositiveInfinity(best);
        }

        public void OpenCenteredMapForCheck()
        {
            SetMode(MapMode.Globe);
            Rect panel = GetGlobePanelRect();
            Vector2 lockedCursor = new Vector2(Screen.width, Screen.height) * 0.5f;
            ZoomGlobe(10f, lockedCursor, panel);
            ZoomGlobe(1f, lockedCursor, panel);
        }

        public bool PanOverviewForCheck()
        {
            if (detailView == null || sectorOverview == null) return false;
            Rect panel = GetGlobePanelRect();
            ZoomGlobe(2f, panel.center, panel);
            const float size = 200f;
            Vector2 before = MapPixel(sectorOverview, detailView.Position, size);
            var drag = new Vector2(126f, -85f) * (panel.width / 624f);
            PanDetail(drag, panel);
            UpdateSectorOverview();
            Vector2 expected = -drag * (detailView.SpanM / panel.width) * (size / sectorOverview.SpanM);
            return (MapPixel(sectorOverview, detailView.Position, size) - before - expected).sqrMagnitude < 0.01f;
        }

        public bool RecenterMapForCheck()
        {
            if (detailView == null) return false;
            float span = detailView.SpanM;
            PVec3 waypoint = WaypointDir;
            bool hadWaypoint = HasWaypoint;
            RecenterOnVehicle();
            return detailView.SpanM == span && HasWaypoint == hadWaypoint && WaypointDir.Equals(waypoint) &&
                DetailCenteredOnVehicle;
        }

        public bool DetailCenteredOnVehicle => detailView != null &&
            (detailView.Center - VehicleDir).Length * CubeSphere.Radius < 0.1;

        public bool SectorCoverageReady => sectorOverview != null && DetailReady(sectorOverview);

        // Packaged smoke uses the same transition, pick and jump paths as the controls.
        public void OpenRoadMapForCheck(PVec3 target)
        {
            SetMode(MapMode.Globe);
            CenterGlobeOn(target);
            globeDist = GlobeMinDist;
            UpdateGlobeCameraPose();
            RequestDetail(target);
        }

        public bool TryPickDetailRoadForCheck(out int roadTriangles, out int streetTriangles)
        {
            roadTriangles = streetTriangles = 0;
            if (detailView == null) return false;
            Vector2 near = default;
            float best = float.PositiveInfinity;
            Rect bounds = detailView.Bounds();
            foreach (var id in Cover(detailView, 0, bounds))
            {
                if (!detailTiles.TryGetValue(id, out var tile)) continue;
                foreach (var road in tile.Roads)
                {
                    Vector2 mid = (road.A + road.B + road.C) / 3f;
                    if (!id.Bounds.Contains(mid) || !bounds.Contains(mid)) continue;
                    if (road.Street) streetTriangles++;
                    else roadTriangles++;
                    float distance = (mid - detailView.Position).sqrMagnitude;
                    if (!road.Street || distance >= best) continue;
                    best = distance;
                    near = mid;
                }
            }
            if (streetTriangles == 0 || roadTriangles == 0) return false;
            return TryPickDetailOffsetForCheck(near - detailView.Position);
        }

        public bool TryPickDetailOffsetForCheck(Vector2 offset)
        {
            if (detailView == null) return false;
            Rect rect = GetGlobePanelRect();
            return TrySetDetailWaypoint(rect.center + new Vector2(offset.x, -offset.y) * (rect.width / detailView.SpanM), rect)
                && WaypointName == "Road waypoint";
        }

        Vector2 DetailPositionAt(Vector2 mouse, Rect rect)
        {
            Vector2 delta = mouse - rect.center;
            return detailView.Position + new Vector2(delta.x, -delta.y) * (detailView.SpanM / rect.width);
        }

        void RequestDetail(PVec3 center)
        {
            detailPending = NewDetailView(center, DetailMaxSpanM);
            detailRequestedAt = Time.unscaledTime;
        }

        void ZoomGlobe(float steps, Vector2 mouse, Rect rect)
        {
            if (detailView != null)
            {
                if (steps < 0f && detailView.SpanM >= DetailMaxSpanM)
                {
                    CenterGlobeOn(detailView.Center);
                    detailView = null;
                    UpdateGlobeActive();
                    return;
                }
                float span = Mathf.Clamp(detailView.SpanM * Mathf.Pow(0.67f, steps), DetailMinSpanM, DetailMaxSpanM);
                Vector2 delta = rect.Contains(mouse) ? mouse - rect.center : Vector2.zero;
                detailView.Position += new Vector2(delta.x, -delta.y) * ((detailView.SpanM - span) / rect.width);
                detailView.SpanM = span;
                return;
            }

            float distance = globeDist * Mathf.Pow(0.88f, steps);
            if (IsCarMode && distance < GlobeMinDist && globeDist <= GlobeMinDist)
            {
                if (detailPending != null) return;
                RequestDetail(DetailFocus(mouse, rect));
                return;
            }
            if (steps < 0f) detailPending = detailFocus = null;
            globeDist = Mathf.Clamp(distance, GlobeMinDist, 4.4f);
            UpdateGlobeCameraPose();
            if (IsCarMode && steps > 0f && globeDist <= 1.78f)
                detailFocus = NewDetailView(DetailFocus(mouse, rect), DetailMaxSpanM);
        }

        PVec3 DetailFocus(Vector2 mouse, Rect panel)
        {
            if (centeredCarGlobe.HasValue && (!globeAimMoved || !panel.Contains(mouse) ||
                (mouse - panel.center).sqrMagnitude <= 24f * 24f))
                return centeredCarGlobe.Value;
            // Intersect the unit globe in its local frame. A world-space ray at the separate render rig's
            // 25 km offset loses precision large enough to select a neighbouring tile.
            double yaw = globeYawDeg * Math.PI / 180.0, pitch = globePitchDeg * Math.PI / 180.0;
            var up = new PVec3(0, 1, 0);
            var outward = new PVec3(Math.Cos(pitch) * Math.Sin(yaw), Math.Sin(pitch), Math.Cos(pitch) * Math.Cos(yaw));
            PVec3 right = PVec3.Cross(up, -outward).Normalized();
            PVec3 north = PVec3.Cross(-outward, right);
            Vector2 uv = panel.Contains(mouse) ? (mouse - panel.center) * (2f / panel.width) : Vector2.zero;
            double scale = Math.Tan(globeCam.fieldOfView * Math.PI / 360.0);
            PVec3 ray = (-outward + right * (uv.x * scale) - north * (uv.y * scale)).Normalized();
            PVec3 origin = outward * globeDist;
            double b = PVec3.Dot(ray, origin);
            double disc = b * b + 1 - globeDist * globeDist;
            return disc >= 0 ? (origin + ray * (-b - Math.Sqrt(disc))).Normalized() : outward;
        }

        public bool RoadViewReady => detailView != null;

        public bool IsWarmRoadViewReady() => detailWarm != null && DetailReady(detailWarm);

        void TryClickGlobe(Vector2 mpGui, Rect globeRect)
        {
            // 1. Pin hit-test first
            if (ShowPeakPins)
            {
                for (int i = 0; i < peaks.Count; i++)
                {
                    if (TryProjectGlobePoint(peaks[i].Dir, globeRect, out Vector2 sp) && (sp - mpGui).magnitude < 18f)
                    {
                        SetWaypoint(peaks[i].Dir, peaks[i].Name, true);
                        return;
                    }
                }
            }
            if (ShowCityPins)
            {
                for (int i = 0; i < cities.Count; i++)
                {
                    if (TryProjectGlobePoint(cities[i].Dir, globeRect, out Vector2 sp) && (sp - mpGui).magnitude < 14f)
                    {
                        SetWaypoint(cities[i].Dir, cities[i].Name, true);
                        return;
                    }
                }
            }

            if (TryGlobeSurface(mpGui, globeRect, out PVec3 hitDir))
                SetWaypoint(hitDir, "Surface WP", true);
        }

        bool TryGlobeSurface(Vector2 mpGui, Rect globeRect, out PVec3 hitDir)
        {
            hitDir = default;
            if (globeCam == null || globeRoot == null) return false;
            float u = (mpGui.x - globeRect.x) / globeRect.width;
            float v = 1f - (mpGui.y - globeRect.y) / globeRect.height;
            Ray ray = globeCam.ViewportPointToRay(new Vector3(u, v, 0f));
            Vector3 oc = ray.origin - globeRoot.transform.position;
            float b = Vector3.Dot(oc, ray.direction);
            float c = Vector3.Dot(oc, oc) - 1f;
            float disc = b * b - c;
            if (disc >= 0f)
            {
                float t = -b - Mathf.Sqrt(disc);
                if (t > 0f)
                {
                    Vector3 hitLocal = (ray.origin + ray.direction * t) - globeRoot.transform.position;
                    hitDir = new PVec3(hitLocal.x, hitLocal.y, hitLocal.z).Normalized();
                    return true;
                }
            }
            return false;
        }

        bool TryProjectGlobePoint(PVec3 dir, Rect globeRect, out Vector2 guiPos)
        {
            guiPos = default;
            if (globeCam == null || globeRoot == null) return false;
            Vector3 camDir = (globeCam.transform.position - globeRoot.transform.position).normalized;
            var dU = new Vector3((float)dir.X, (float)dir.Y, (float)dir.Z);
            if (Vector3.Dot(dU, camDir) <= 0.05f) return false;
            Vector3 vp = globeCam.WorldToViewportPoint(globeRoot.transform.position + dU * 1.003f);
            if (vp.z <= 0f) return false;
            guiPos = new Vector2(globeRect.x + vp.x * globeRect.width, globeRect.y + (1f - vp.y) * globeRect.height);
            return globeRect.Contains(guiPos);
        }

        void EnsureGuiAssets()
        {
            if (whiteTex != null) return;
            whiteTex = Texture2D.whiteTexture;
            panelBgTex = MakeSolidTex(new Color(0.03f, 0.05f, 0.09f, 0.84f));
            arrowTex = MakeArrowTex();
            pinTex = MakePinTex();
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold };
            labelStyle.normal.textColor = Color.white;
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 11 };
            smallStyle.normal.textColor = new Color(0.88f, 0.93f, 1f, 0.95f);
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            titleStyle.normal.textColor = RouteCol;
            btnStyle = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold };
        }

        static Texture2D MakeSolidTex(Color col)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, col);
            t.Apply(false, true);
            return t;
        }

        static Texture2D MakePinTex()
        {
            const int n = 16;
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c, dy = y - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    px[y * n + x] = d <= 5.5f ? new Color32(255, 255, 255, 255) : (d <= 7.2f ? new Color32(0, 0, 0, 220) : new Color32(0, 0, 0, 0));
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static Texture2D MakeArrowTex()
        {
            const int n = 32;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x - n * 0.5f + 0.5f, v = y - n * 0.5f + 0.5f;
                    bool body = Tri(u, v, 0f, 14f, -9f, -11f, 9f, -11f, 0f, -4f, 0f);
                    bool outline = !body && Tri(u, v, 0f, 14f, -9f, -11f, 9f, -11f, 0f, -4f, 2f);
                    px[y * n + x] = body ? new Color32(255, 255, 255, 255) : (outline ? new Color32(0, 0, 0, 220) : new Color32(0, 0, 0, 0));
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static bool Tri(float u, float v, float tx, float ty, float lx, float ly, float rx, float ry, float nx, float ny, float grow)
        {
            return InT(u, v, tx, ty, lx, ly, nx, ny, grow) || InT(u, v, tx, ty, nx, ny, rx, ry, grow);
        }

        static bool InT(float px, float py, float ax, float ay, float bx, float by, float cx, float cy, float grow)
        {
            float d1 = (px - ax) * (by - ay) - (py - ay) * (bx - ax);
            float d2 = (px - bx) * (cy - by) - (py - by) * (cx - bx);
            float d3 = (px - cx) * (ay - cy) - (py - cy) * (ax - cx);
            float la = Mathf.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            float lb = Mathf.Sqrt((cx - bx) * (cx - bx) + (cy - by) * (cy - by));
            float lc = Mathf.Sqrt((ax - cx) * (ax - cx) + (ay - cy) * (ay - cy));
            return (d1 <= grow * la && d2 <= grow * lb && d3 <= grow * lc) || (d1 >= -grow * la && d2 >= -grow * lb && d3 >= -grow * lc);
        }

        void OnGUI()
        {
            if (Mode == MapMode.Off || !HasVehicle) return;
            EnsureGuiAssets();

            if (Mode == MapMode.Radar)
            {
                if (Event.current.type == EventType.Repaint)
                {
                    DrawRadar();
                    if (IsCarMode && streetView != null)
                    {
                        float size = Mathf.Clamp(Screen.height * 0.22f, 135f, 224f);
                        DrawProjectedMap(new Rect(14f, Screen.height - size - 40f, size, size),
                            streetView, StreetLevel, "Local streets", 15f, false);
                    }
                }
            }
            else if (Mode == MapMode.Globe)
            {
                DrawGlobeOverlay();
            }
            GUI.color = Color.white;
        }

        void DrawRadar()
        {
            if (!HasVehicle) return;
            PVec3 vd = VehicleDir;
            const float size = 260f;
            var panel = new Rect(Screen.width - size - 14f, 14f, size, size);
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(new Rect(panel.x - 2f, panel.y - 2f, size + 4f, size + 4f), whiteTex);

            GUI.BeginGroup(panel);
            if (radarTex != null && hasRadarCenter)
            {
                PlanetNavigation.TangentNorthEast(radarCenterDir, out PVec3 cEast, out PVec3 cNorth);
                PVec3 delta = vd * CubeSphere.Radius - radarCenterDir * CubeSphere.Radius;
                float offX = (float)PVec3.Dot(delta, cEast);
                float offZ = (float)PVec3.Dot(delta, cNorth);
                float halfSpan = radarBakedRangeM * 0.5f;
                float u0 = 0.5f + (offX - RadarViewM * 0.5f) / radarBakedRangeM;
                float v0 = 0.5f + (offZ - RadarViewM * 0.5f) / radarBakedRangeM;
                float spanUv = RadarViewM / radarBakedRangeM;
                GUI.color = Color.white;
                GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, size, size), radarTex, new Rect(u0, v0, spanUv, spanUv));
            }
            else
            {
                GUI.color = new Color(0.06f, 0.12f, 0.22f, 0.9f);
                GUI.DrawTexture(new Rect(0f, 0f, size, size), whiteTex);
            }

            float k = size / RadarViewM;
            PlanetNavigation.TangentNorthEast(vd, out PVec3 pEast, out PVec3 pNorth);

            Vector2 DirToRadar(PVec3 d)
            {
                PVec3 rel = (d.Normalized() - vd) * CubeSphere.Radius;
                float ex = (float)PVec3.Dot(rel, pEast);
                float nz = (float)PVec3.Dot(rel, pNorth);
                return new Vector2(size * 0.5f + ex * k, size * 0.5f - nz * k);
            }

            // Great-circle track
            if (HasWaypoint)
            {
                PVec3 wp = ActiveStrip.Found ? ActiveStrip.CenterDir : WaypointDir;
                Vector2 a = DirToRadar(vd);
                Vector2 b = DirToRadar(wp);
                DrawLine2D(a, b, 2.5f, RouteCol);
                Vector2 cl = new Vector2(Mathf.Clamp(b.x, 8f, size - 8f), Mathf.Clamp(b.y, 8f, size - 8f));
                GUI.color = RouteCol;
                GUI.DrawTexture(new Rect(cl.x - 4f, cl.y - 4f, 8f, 8f), pinTex);
            }

            // Nearby peaks & cities
            if (ShowPeakPins)
            {
                for (int i = 0; i < peaks.Count; i++)
                {
                    if (PlanetNavigation.GreatCircleDistanceM(vd, peaks[i].Dir) > RadarViewM * 0.72) continue;
                    Vector2 p = DirToRadar(peaks[i].Dir);
                    GUI.color = new Color(1f, 0.72f, 0.2f, 1f);
                    GUI.DrawTexture(new Rect(p.x - 5f, p.y - 5f, 10f, 10f), pinTex);
                }
            }
            if (ShowCityPins)
            {
                for (int i = 0; i < cities.Count; i++)
                {
                    if (PlanetNavigation.GreatCircleDistanceM(vd, cities[i].Dir) > RadarViewM * 0.72) continue;
                    Vector2 p = DirToRadar(cities[i].Dir);
                    GUI.color = new Color(0.85f, 0.95f, 1f, 0.95f);
                    GUI.DrawTexture(new Rect(p.x - 3.5f, p.y - 3.5f, 7f, 7f), whiteTex);
                }
            }

            // Vehicle arrow (rotated by True North HeadingDeg)
            var ctr = new Vector2(size * 0.5f, size * 0.5f);
            Matrix4x4 keepM = GUI.matrix;
            GUIUtility.RotateAroundPivot(VehicleHeadingDeg, ctr);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(ctr.x - 12f, ctr.y - 12f, 24f, 24f), arrowTex);
            GUI.matrix = keepM;

            GUI.color = Color.white;
            GUI.Label(new Rect(6f, 4f, 80f, 18f), "N  RADAR", labelStyle);

            float nice = NiceLength(RadarViewM * 0.25f);
            float bar = nice * k;
            GUI.DrawTexture(new Rect(8f, size - 16f, bar, 3f), whiteTex);
            string scaleStr = nice >= 1000f
                ? (nice / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + " km"
                : nice.ToString("F0", CultureInfo.InvariantCulture) + " m";
            GUI.Label(new Rect(8f, size - 34f, 120f, 18f), scaleStr, smallStyle);
            GUI.Label(new Rect(size - 98f, size - 20f, 94f, 18f), "[ / ] zoom  M map", smallStyle);
            GUI.EndGroup();
        }

        void DrawGlobeOverlay()
        {
            var ic = CultureInfo.InvariantCulture;
            GUI.color = new Color(0f, 0f, 0f, 0.65f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), whiteTex);

            Rect gr = GetGlobePanelRect();
            GUI.color = new Color(0.18f, 0.45f, 0.65f, 0.9f);
            GUI.DrawTexture(new Rect(gr.x - 2f, gr.y - 2f, gr.width + 4f, gr.height + 4f), whiteTex);
            if (detailView != null)
            {
                DrawDetailMap(gr);
                return;
            }
            GUI.color = Color.white;
            if (globeRt != null) GUI.DrawTexture(gr, globeRt, ScaleMode.StretchToFill, false);
            if (detailPending != null)
                GUI.Label(new Rect(gr.x + 16f, gr.yMax - 36f, 230f, 24f), "Preparing road map…", labelStyle);

            if (Event.current.type == EventType.Repaint)
            {
                // Draw great-circle route segments over globe
                if (HasWaypoint)
                {
                    PVec3 target = ActiveStrip.Found ? ActiveStrip.CenterDir : WaypointDir;
                    PVec3 start = HasVehicle ? VehicleDir : RouteStartDir;
                    const int segs = 28;
                    bool hasPrev = false;
                    Vector2 prev = default;
                    for (int i = 0; i <= segs; i++)
                    {
                        PVec3 p = PlanetNavigation.GreatCirclePoint(start, target, (double)i / segs);
                        if (TryProjectGlobePoint(p, gr, out Vector2 cur))
                        {
                            if (hasPrev) DrawLine2D(prev, cur, 2.5f, RouteCol);
                            prev = cur;
                            hasPrev = true;
                        }
                        else
                        {
                            hasPrev = false;
                        }
                    }
                    if (TryProjectGlobePoint(target, gr, out Vector2 wpPt))
                    {
                        GUI.color = RouteCol;
                        GUI.DrawTexture(new Rect(wpPt.x - 7f, wpPt.y - 7f, 14f, 14f), pinTex);
                        GUI.Label(new Rect(wpPt.x + 10f, wpPt.y - 10f, 200f, 20f), WaypointName, labelStyle);
                    }
                }

                // Draw planet road network
                if (ShowRoads)
                {
                    Color col2 = new Color(0.95f, 0.78f, 0.35f, 0.85f);
                    Color col1 = new Color(0.88f, 0.88f, 0.82f, 0.75f);
                    Color col0 = new Color(0.76f, 0.78f, 0.80f, 0.60f);
                    for (int i = 0; i < globeRoads.Count; i++)
                    {
                        var rs = globeRoads[i];
                        if (TryProjectGlobePoint(rs.A, gr, out Vector2 pa) && TryProjectGlobePoint(rs.B, gr, out Vector2 pb))
                        {
                            Color rc = rs.Layer == 2 ? col2 : (rs.Layer == 1 ? col1 : col0);
                            float rw = rs.Layer == 2 ? 2.0f : (rs.Layer == 1 ? 1.5f : 1.1f);
                            DrawLine2D(pa, pb, rw, rc);
                        }
                    }
                    if (PView != null && PView.Anchors != null)
                    {
                        foreach (var rl in PView.Anchors.RoutedLinks)
                        {
                            if (rl == null || rl.C == null || !rl.C.Routed) continue;
                            var c = rl.C;
                            Color rc = c.Link.Layer == 2 ? col2 : (c.Link.Layer == 1 ? col1 : col0);
                            int i0 = Math.Max(0, c.TrimStart);
                            int i1 = Math.Min(c.X.Length - 1, c.X.Length - 1 - c.TrimEnd);
                            if (i1 <= i0) { i0 = 0; i1 = c.X.Length - 1; }
                            bool hasPrev = false;
                            Vector2 prev = default;
                            for (int i = i0; i <= i1; i += 10)
                            {
                                if (TryProjectGlobePoint(c.Chart.ToDir(c.X[i], c.Z[i]), gr, out Vector2 cur))
                                {
                                    if (hasPrev) DrawLine2D(prev, cur, 1.8f, rc);
                                    prev = cur; hasPrev = true;
                                }
                                else hasPrev = false;
                            }
                        }
                    }
                }

                // Draw city pins
                if (ShowCityPins)
                {
                    for (int i = 0; i < cities.Count; i++)
                    {
                        if (TryProjectGlobePoint(cities[i].Dir, gr, out Vector2 sp))
                        {
                            GUI.color = new Color(0.8f, 0.95f, 1f, 0.9f);
                            GUI.DrawTexture(new Rect(sp.x - 3f, sp.y - 3f, 6f, 6f), whiteTex);
                        }
                    }
                }

                // Draw top 8 mountain peak pins
                if (ShowPeakPins)
                {
                    for (int i = 0; i < peaks.Count; i++)
                    {
                        if (TryProjectGlobePoint(peaks[i].Dir, gr, out Vector2 sp))
                        {
                            GUI.color = new Color(1f, 0.72f, 0.18f, 1f);
                            GUI.DrawTexture(new Rect(sp.x - 6f, sp.y - 6f, 12f, 12f), pinTex);
                            GUI.color = Color.white;
                            GUI.Label(new Rect(sp.x + 8f, sp.y - 9f, 170f, 18f), peaks[i].Name, smallStyle);
                        }
                    }
                }

                // Draw vehicle marker (RG-208: project forward tangent onto globe screen space instead of raw HeadingDeg)
                if (HasVehicle && TryProjectGlobePoint(VehicleDir, gr, out Vector2 plPt))
                {
                    float angDeg = VehicleHeadingDeg;
                    PVec3 vd = VehicleDir;
                    PVec3 vf = VehicleFwd;
                    PVec3 tangFwd = (vf - vd * PVec3.Dot(vf, vd));
                    if (tangFwd.Length > 1e-6)
                    {
                        PVec3 pAhead = (vd + tangFwd.Normalized() * 0.025).Normalized();
                        if (TryProjectGlobePoint(pAhead, gr, out Vector2 aheadPt))
                        {
                            Vector2 dScr = aheadPt - plPt;
                            if (dScr.sqrMagnitude > 1e-4f)
                                angDeg = Mathf.Atan2(dScr.x, -dScr.y) * Mathf.Rad2Deg;
                        }
                    }
                    Matrix4x4 keep = GUI.matrix;
                    GUIUtility.RotateAroundPivot(angDeg, plPt);
                    GUI.color = Color.green;
                    GUI.DrawTexture(new Rect(plPt.x - 10f, plPt.y - 10f, 20f, 20f), arrowTex);
                    GUI.matrix = keep;
                }
            }

            // Right-hand side control panel
            var side = new Rect(gr.xMax + 14f, gr.y, 240f, gr.height);
            GUI.color = Color.white;
            GUI.Box(side, GUIContent.none);
            GUI.color = new Color(0.05f, 0.08f, 0.14f, 0.95f);
            GUI.DrawTexture(side, whiteTex);
            GUI.color = Color.white;

            float x = side.x + 12f, y = side.y + 12f, w = side.width - 24f;
            GUI.Label(new Rect(x, y, w, 24f), "3D ORBITAL GLOBE", titleStyle); y += 26f;
            GUI.Label(new Rect(x, y, w, 34f), BakeDone ? string.Format(ic, "Baked 6x512 in {0:F2} s", BakeTimeS) : "Baking globe...", smallStyle); y += 34f;

            ShowPeakPins = GUI.Toggle(new Rect(x, y, w, 22f), ShowPeakPins, "Mountain Peaks (" + peaks.Count + ")"); y += 22f;
            ShowCityPins = GUI.Toggle(new Rect(x, y, w, 22f), ShowCityPins, "Major Cities (" + cities.Count + ")"); y += 22f;
            ShowRoads = GUI.Toggle(new Rect(x, y, w, 22f), ShowRoads, "Road Network"); y += 26f;

            if (HasWaypoint)
            {
                double distKm = DistanceToWaypointM * 0.001;
                GUI.Label(new Rect(x, y, w, 20f), "WP: " + WaypointName, labelStyle); y += 20f;
                GUI.Label(new Rect(x, y, w, 20f), string.Format(ic, "Dist: {0:F1} km  Elev: {1:F0} m", distKm, WaypointElevM), smallStyle); y += 20f;
                if (IsCarMode)
                {
                    GUI.Label(new Rect(x, y, w, 20f), "Drive Jump ready (J)", smallStyle);
                }
                else if (ActiveStrip.Found)
                {
                    GUI.Label(new Rect(x, y, w, 20f), string.Format(ic, "Strip: {0:000} deg  slope {1:F1}%", ActiveStrip.HeadingDeg, ActiveStrip.Slope * 100.0), smallStyle);
                }
                else
                {
                    GUI.Label(new Rect(x, y, w, 20f), "No flat strip in 15 km", smallStyle);
                }
                y += 28f;
                if (GUI.Button(new Rect(x, y, w, 32f), IsCarMode ? "Drive Jump Here (J)" : "Fly Approach 25 km (J)", btnStyle)) RequestApproachJump();
                y += 38f;
                if (GUI.Button(new Rect(x, y, w, 26f), "Clear Waypoint (RMB)", btnStyle)) ClearWaypoint();
                y += 34f;
            }
            else
            {
                GUI.Label(new Rect(x, y, w, 40f), "Click peak, city, or surface\nto plot great-circle route.", smallStyle);
                y += 46f;
            }

            if (IsCarMode)
            {
                GUI.Label(new Rect(x, y, w, 36f), "Wheel or + / − zoom\nZoom in for the road map", smallStyle);
                y += 38f;
                if (GUI.Button(new Rect(x, side.yMax - 74f, w, 28f), "Show me", btnStyle))
                    RecenterOnVehicle();
            }
            int maxBtns = Mathf.Min(peaks.Count, 5);
            if (IsCarMode) maxBtns = Mathf.Clamp(Mathf.FloorToInt((side.yMax - 80f - y - 20f) / 27f), 0, maxBtns);
            if (maxBtns > 0)
            {
                GUI.Label(new Rect(x, y, w, 18f), "Quick Peak Select:", labelStyle);
                y += 20f;
            }
            for (int i = 0; i < maxBtns; i++)
            {
                if (GUI.Button(new Rect(x, y, w, 24f), peaks[i].Name, btnStyle))
                {
                    SetWaypoint(peaks[i].Dir, peaks[i].Name, true);
                    CenterGlobeOn(peaks[i].Dir);
                }
                y += 27f;
            }

            if (GUI.Button(new Rect(x, side.yMax - 40f, w, 28f), "Close Globe (M / N)", btnStyle))
            {
                SetMode(preGlobeMode);
            }
        }

        static Vector2 MapPixel(LocalMap view, Vector2 point, float size)
        {
            Vector2 delta = point - view.Position;
            return Vector2.one * (size * 0.5f) + new Vector2(delta.x, -delta.y) * (size / view.SpanM);
        }

        void DrawProjectedMap(Rect panel, LocalMap view, int level, string caption, float arrowSize, bool route, LocalMap extent = null)
        {
            float size = panel.width;
            float pxPerM = size / view.SpanM;
            Vector2 center = Vector2.one * (size * 0.5f);
            Vector2 Position(PVec3 dir) => MapPixel(view, view.Area.Project(dir), size);

            if (Event.current.type == EventType.Repaint)
            {
                var clip = new Rect(0f, 0f, size, size);
                GUI.BeginGroup(panel);
                GUI.color = new Color32(23, 36, 42, 255);
                GUI.DrawTexture(clip, whiteTex);
                GUI.color = Color.white;
                Rect bounds = view.Bounds();
                for (int fine = 0; fine <= level; fine++)
                    foreach (var tile in detailTiles.Values)
                        if (tile.Id.Level == fine && tile.Id.Area.Equals(view.Area.Id) && bounds.Overlaps(tile.Id.Bounds))
                            DrawDetailTile(view, tile, center, pxPerM);

                if (extent != null)
                {
                    Rect visible = extent.Bounds();
                    Vector2 topLeft = MapPixel(view, new Vector2(visible.xMin, visible.yMax), size);
                    Vector2 bottomRight = MapPixel(view, new Vector2(visible.xMax, visible.yMin), size);
                    Vector2 span = bottomRight - topLeft;
                    GUI.color = new Color32(255, 213, 102, 255);
                    GUI.DrawTexture(new Rect(topLeft.x, topLeft.y, span.x, 2f), whiteTex);
                    GUI.DrawTexture(new Rect(topLeft.x, bottomRight.y - 2f, span.x, 2f), whiteTex);
                    GUI.DrawTexture(new Rect(topLeft.x, topLeft.y, 2f, span.y), whiteTex);
                    GUI.DrawTexture(new Rect(bottomRight.x - 2f, topLeft.y, 2f, span.y), whiteTex);
                }

                PVec3 vehicle = VehicleDir;
                bool vehicleVisible = PVec3.Dot(view.Center, vehicle) > 0.99;
                Vector2 vehiclePos = vehicleVisible ? Position(vehicle) : default;
                if (HasWaypoint && PVec3.Dot(view.Center, WaypointDir) > 0.99)
                {
                    Vector2 waypoint = Position(WaypointDir);
                    if (route && vehicleVisible)
                    {
                        Vector2 a = vehiclePos - clip.center, d = waypoint - vehiclePos;
                        float first = 0f, last = 1f;
                        if (ClipAxis(a.x, d.x, size / 2f, ref first, ref last) &&
                            ClipAxis(a.y, d.y, size / 2f, ref first, ref last))
                            DrawLine2D(vehiclePos + d * first, vehiclePos + d * last, 2f, RouteCol);
                    }
                    if (clip.Contains(waypoint))
                    {
                        GUI.color = RouteCol;
                        GUI.DrawTexture(new Rect(waypoint.x - 7f, waypoint.y - 7f, 14f, 14f), pinTex);
                    }
                }
                if (vehicleVisible && clip.Contains(vehiclePos))
                {
                    Matrix4x4 matrix = GUI.matrix;
                    Vector2 front = Position((vehicle + VehicleFwd * 0.00001).Normalized());
                    Vector2 heading = front - vehiclePos;
                    GUIUtility.RotateAroundPivot(Mathf.Atan2(heading.x, -heading.y) * Mathf.Rad2Deg, vehiclePos);
                    GUI.color = new Color32(116, 255, 173, 255);
                    GUI.DrawTexture(new Rect(vehiclePos.x - arrowSize / 2f, vehiclePos.y - arrowSize / 2f,
                        arrowSize, arrowSize), arrowTex);
                    GUI.matrix = matrix;
                }

                GUI.color = Color.white;
                GUI.Label(new Rect(8f, 4f, size - 8f, 24f), caption, smallStyle);
                float scale = NiceLength(view.SpanM * 0.2f);
                GUI.DrawTexture(new Rect(12f, size - 17f, scale * pxPerM, 3f), whiteTex);
                string scaleLabel = scale >= 1000f ? (scale / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + " km" :
                    scale.ToString("0", CultureInfo.InvariantCulture) + " m";
                GUI.Label(new Rect(12f, size - 37f, 110f, 20f), scaleLabel, smallStyle);
                GUI.EndGroup();
            }
        }

        void DrawDetailMap(Rect panel)
        {
            var view = detailView;
            DrawProjectedMap(panel, view, DetailLevel(view.SpanM), "↑ N", 22f, true);
            var side = new Rect(panel.xMax + 14f, panel.y, 240f, panel.height);
            GUI.color = new Color(0.05f, 0.08f, 0.14f, 0.97f);
            GUI.DrawTexture(side, whiteTex);
            GUI.color = Color.white;
            float x = side.x + 12f, y = side.y + 12f, w = side.width - 24f;
            GUI.Label(new Rect(x, y, w, 24f), "ROAD MAP", titleStyle);
            GUI.Label(new Rect(x, y + 26f, w, 34f),
                "Wheel to zoom · Drag to pan\nClick to set a waypoint", smallStyle);
            if (GUI.Button(new Rect(x, y + 62f, w, 28f), "Show me", btnStyle))
                RecenterOnVehicle();
            if (Time.unscaledTime < detailMissUntil || !DetailReady(view))
                GUI.Label(new Rect(x, y + 92f, w, 22f), "Preparing roads…", labelStyle);
            if (HasWaypoint)
            {
                string nav = string.Format(CultureInfo.InvariantCulture, "{0:F2} km direct · {1:000}°",
                    DistanceToWaypointM * 0.001, PlanetNavigation.GreatCircleBearingDeg(VehicleDir, WaypointDir));
                GUI.Label(new Rect(x, y + 111f, w, 22f), WaypointName, labelStyle);
                GUI.Label(new Rect(x, y + 133f, w, 18f), nav, smallStyle);
                if (GUI.Button(new Rect(x, y + 154f, 120f, 27f), "Drive Jump (J)", btnStyle)) RequestApproachJump();
                if (GUI.Button(new Rect(x + 126f, y + 154f, w - 126f, 27f), "Clear", btnStyle)) ClearWaypoint();
            }
            if (sectorOverview != null)
            {
                float size = Mathf.Min(w, side.height - 280f);
                DrawProjectedMap(new Rect(side.center.x - size / 2f, side.yMax - 84f - size, size, size),
                    sectorOverview, 0, "Sector overview", 13f, false, detailView);
            }
            if (GUI.Button(new Rect(x, side.yMax - 76f, w, 28f), "Back to Globe", btnStyle))
            {
                CenterGlobeOn(view.Center);
                detailView = null;
                UpdateGlobeActive();
            }
            if (GUI.Button(new Rect(x, side.yMax - 40f, w, 28f), "Close Map (M / N)", btnStyle))
                SetMode(preGlobeMode);
        }

        static void DrawDetailTile(LocalMap view, DetailTile tile, Vector2 center, float pxPerM)
        {
            Rect b = tile.Id.Bounds;
            float size = b.width * pxPerM;
            GUI.DrawTexture(new Rect(center.x + (b.xMin - view.Position.x) * pxPerM,
                center.y - (b.yMax - view.Position.y) * pxPerM, size, size), tile.Texture);
        }

        static void DrawLine2D(Vector2 a, Vector2 b, float width, Color col)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            Matrix4x4 keepM = GUI.matrix;
            Color keepC = GUI.color;
            GUI.color = col;
            float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            GUIUtility.RotateAroundPivot(ang, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), Texture2D.whiteTexture);
            GUI.matrix = keepM;
            GUI.color = keepC;
        }

        static float NiceLength(float m)
        {
            float p = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(Mathf.Max(m, 1f))));
            float n = m / p;
            return p * (n < 1.5f ? 1f : n < 3.5f ? 2f : n < 7.5f ? 5f : 10f);
        }

        void OnDestroy()
        {
            if (ManualInputEnabled && (!IsCarMode || savedCarCursor))
            {
                try { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; } catch { }
            }
            for (int i = 0; i < 6; i++)
            {
                if (cubeTex[i] != null) Destroy(cubeTex[i]);
                if (faceMats[i] != null) Destroy(faceMats[i]);
            }
            for (int i = 0; i < ownedMeshes.Count; i++)
            {
                if (ownedMeshes[i] != null) Destroy(ownedMeshes[i]);
            }
            if (radarTex != null) Destroy(radarTex);
            detailCancel.Cancel();
            detailCancel.Dispose();
            foreach (var tile in detailTiles.Values) Destroy(tile.Texture);
            if (globeRt != null) { globeRt.Release(); Destroy(globeRt); }
            if (globeRoot != null) Destroy(globeRoot);
            if (arrowTex != null) Destroy(arrowTex);
            if (panelBgTex != null) Destroy(panelBgTex);
            if (pinTex != null) Destroy(pinTex);
        }
    }
}
