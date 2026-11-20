using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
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
                    PVec3 focus = HasWaypoint
                        ? PlanetNavigation.GreatCirclePoint(vd, WaypointDir, 0.5)
                        : vd;
                    CenterGlobeOn(focus);
                }
            }
            Mode = mode;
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
                pendingCarJumpDir = WaypointDir;
                hasPendingCarJump = true;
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
            bool open = Mode == MapMode.Globe;
            if (globeRoot != null) globeRoot.SetActive(open);
            if (globeCam != null) globeCam.enabled = open;
        }

        void CenterGlobeOn(PVec3 dir)
        {
            PVec3 d = dir.Normalized();
            globeYawDeg = Mathf.Atan2((float)d.X, (float)d.Z) * Mathf.Rad2Deg;
            globePitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp((float)d.Y, -1f, 1f)) * Mathf.Rad2Deg, -82f, 82f);
            UpdateGlobeCameraPose();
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

            if (ManualInputEnabled)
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

            if (Mode == MapMode.Globe)
            {
                HandleGlobeInput();
            }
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

        void HandleGlobeInput()
        {
            Rect globeRect = GetGlobePanelRect();
            Vector2 mpGui = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);

            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 1e-4f)
            {
                globeDist = Mathf.Clamp(globeDist * Mathf.Pow(0.88f, scroll), 1.55f, 4.4f);
                UpdateGlobeCameraPose();
            }

            if (Input.GetKeyDown(KeyCode.Home) && HasVehicle)
            {
                CenterGlobeOn(VehicleDir);
            }

            if (Input.GetMouseButtonDown(0))
            {
                if (globeRect.Contains(mpGui))
                {
                    draggingGlobe = true;
                    lastMouse = mpGui;
                    downMouse = mpGui;
                }
            }
            if (draggingGlobe && Input.GetMouseButton(0))
            {
                Vector2 delta = mpGui - lastMouse;
                lastMouse = mpGui;
                if (delta.sqrMagnitude > 0f)
                {
                    globeYawDeg -= delta.x * 0.35f;
                    globePitchDeg = Mathf.Clamp(globePitchDeg + delta.y * 0.35f, -84f, 84f);
                    UpdateGlobeCameraPose();
                }
            }
            if (Input.GetMouseButtonUp(0) && draggingGlobe)
            {
                draggingGlobe = false;
                if ((mpGui - downMouse).magnitude < 6f)
                {
                    TryClickGlobe(mpGui, globeRect);
                }
            }
            if (!Input.GetMouseButton(0)) draggingGlobe = false;

            if (Input.GetMouseButtonDown(1) && globeRect.Contains(mpGui))
            {
                ClearWaypoint();
            }
        }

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

            // 2. Ray-sphere intersection on unit globe
            if (globeCam == null || globeRoot == null) return;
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
                    PVec3 hitDir = new PVec3(hitLocal.x, hitLocal.y, hitLocal.z).Normalized();
                    SetWaypoint(hitDir, "Surface WP", true);
                }
            }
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
                if (Event.current.type == EventType.Repaint) DrawRadar();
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
            GUI.color = Color.white;
            if (globeRt != null) GUI.DrawTexture(gr, globeRt, ScaleMode.StretchToFill, false);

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

            GUI.Label(new Rect(x, y, w, 18f), "Quick Peak Select:", labelStyle); y += 20f;
            int maxBtns = Mathf.Min(peaks.Count, 5);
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
            if (globeRt != null) { globeRt.Release(); Destroy(globeRt); }
            if (globeRoot != null) Destroy(globeRoot);
            if (arrowTex != null) Destroy(arrowTex);
            if (panelBgTex != null) Destroy(panelBgTex);
            if (pinTex != null) Destroy(pinTex);
        }
    }
}
