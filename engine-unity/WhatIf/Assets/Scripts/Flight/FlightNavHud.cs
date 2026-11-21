using System;
using System.Globalization;
using NightRacer.PlanetViewer;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.Flight
{
    /// <summary>
    /// RG-197 allocation-free OnGUI cockpit avionics HUD:
    /// - Graphical circular Speedometer (0..600 km/h, 240 deg sweep, colored arcs, THR/AIRBRAKE bars)
    /// - Graphical circular Altimeter (0..1000 m fine needle + km counter, AGL bar, VS tape)
    /// - True-north compass heading tape + waypoint bearing bug + XTK
    /// - Artificial horizon (pitch ladder + bank scale) + 3D Flight Path Vector (FPV)
    /// - 3D Waypoint diamond + edge chevron, 3D runway strip box + 3 deg glideslope cue
    /// - Zero-alloc CFIT terrain look-ahead profile + PULL UP alert
    /// </summary>
    public sealed class FlightNavHud : MonoBehaviour
    {
        public PlaneController Plane;
        public PlanetView PView;
        public PlanetGlobeMap GlobeMap;
        public Camera Cam;
        public ulong Seed = 1;
        public string StreamInfo = "";
        public bool ShowControlsHint = true;
        public bool CarNavMode;
        public Func<string> CarHint;
        public Func<PVec3> ExternalDir;
        public Func<float> ExternalHeadingDeg;
        public Func<float> ExternalSpeedMs;
        public bool ReentryHudActive;
        public string ReentryLine1 = "";
        public string ReentryLine2 = "";
        public bool CommsBlackout;
        public string FootHint = "";
        public StripInfo OverrideStrip;

        public bool CfitWarning { get; private set; }
        public double CfitClearanceM { get; private set; } = double.MaxValue;
        public double CfitTimeToImpactS { get; private set; } = double.MaxValue;

        readonly TerrainAheadSample[] aheadBuf = new TerrainAheadSample[4];

        Texture2D whiteTex;
        Texture2D speedDialTex;
        Texture2D altDialTex;
        Texture2D needleTex;
        Texture2D fpvTex;
        Texture2D diamondTex;
        Texture2D chevronTex;
        Texture2D darkBgTex;
        Texture2D warnTex;
        Texture2D amberTex;

        GUIStyle bigValStyle;
        GUIStyle medStyle;
        GUIStyle smallStyle;
        GUIStyle centerSmallStyle;
        GUIStyle warnStyle;
        GUIStyle hintStyle;

        // Pre-cached compass labels (every 5 deg -> 72 entries, 0 GC alloc per frame)
        string[] compassLabels;

        // Dirty-keyed cached strings for 0 GC alloc in steady frames
        int kSpd = -1, kMs = -1, kMach = -1;
        string sSpd = "0", sMs = "0 m/s", sMach = "M 0.00";
        int kAltKm = -1, kAltMsl = -1, kAltAgl = -1, kVs = int.MinValue;
        string sAltKm = "0", sAltMsl = "MSL 0 m", sAltAgl = "AGL 0 m", sVs = "VS 0.0";
        int kHdg = -1, kThr = -1, kG = -1;
        string sHdg = "HDG 000", sThr = "THR 0%", sG = "G 1.00";
        int kWpDist = -1, kWpEta = -1, kWpXtk = int.MinValue;
        string sWpInfo = "";

        void Awake()
        {
            compassLabels = new string[72];
            for (int i = 0; i < 72; i++)
            {
                int deg = i * 5;
                if (deg == 0) compassLabels[i] = "N";
                else if (deg == 45) compassLabels[i] = "NE";
                else if (deg == 90) compassLabels[i] = "E";
                else if (deg == 135) compassLabels[i] = "SE";
                else if (deg == 180) compassLabels[i] = "S";
                else if (deg == 225) compassLabels[i] = "SW";
                else if (deg == 270) compassLabels[i] = "W";
                else if (deg == 315) compassLabels[i] = "NW";
                else if (deg % 15 == 0) compassLabels[i] = deg.ToString("000", CultureInfo.InvariantCulture);
                else compassLabels[i] = "";
            }
        }

        void EnsureAssets()
        {
            if (whiteTex != null) return;
            whiteTex = Texture2D.whiteTexture;
            darkBgTex = MakeSolid(new Color(0.04f, 0.06f, 0.10f, 0.78f));
            warnTex = MakeSolid(new Color(0.80f, 0.10f, 0.10f, 0.90f));
            amberTex = MakeSolid(new Color(0.85f, 0.52f, 0.06f, 0.88f));

            speedDialTex = BuildSpeedDial(256);
            altDialTex = BuildAltDial(256);
            needleTex = BuildNeedle(256);
            fpvTex = BuildFpvRing(48);
            diamondTex = BuildDiamond(32);
            chevronTex = BuildChevron(32);

            bigValStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            bigValStyle.normal.textColor = Color.white;

            medStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            medStyle.normal.textColor = new Color(0.92f, 0.96f, 1f, 1f);

            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            smallStyle.normal.textColor = new Color(0.86f, 0.92f, 1f, 0.95f);

            centerSmallStyle = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter };

            warnStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            warnStyle.normal.textColor = Color.white;
            warnStyle.normal.background = warnTex;

            hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
            hintStyle.normal.textColor = new Color(0.92f, 0.95f, 1f, 0.92f);
            hintStyle.normal.background = darkBgTex;
        }

        static Texture2D MakeSolid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply(false, true);
            return t;
        }

        // 0..600 km/h across 240 deg sweep (-120 deg = 8 o'clock to +120 deg = 4 o'clock via 12 o'clock)
        static Texture2D BuildSpeedDial(int n)
        {
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            float rOuter = n * 0.48f;
            float rInner = n * 0.44f;
            float rArcOut = n * 0.43f;
            float rArcIn = n * 0.37f;

            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c, dy = y - c; // +y is UP in SetPixels32
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color32 col = new Color32(0, 0, 0, 0);
                    if (r <= rOuter)
                    {
                        col = r >= rInner ? new Color32(170, 185, 205, 235) : new Color32(12, 17, 26, 215);
                        // Angle clockwise from 12 o'clock (+Y): atan2(dx, dy) in [-180, 180]
                        float angDeg = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                        if (angDeg >= -122f && angDeg <= 122f)
                        {
                            float spd = ((angDeg + 120f) / 240f) * 600f;
                            if (r >= rArcIn && r <= rArcOut && spd >= 0f && spd <= 600f)
                            {
                                if (spd < 125f) col = new Color32(220, 52, 52, 235);
                                else if (spd <= 450f) col = new Color32(50, 205, 95, 225);
                                else col = new Color32(235, 190, 40, 235);
                            }
                            // Ticks every 25 km/h
                            float mod25 = Mathf.Abs(((spd + 12.5f) % 25f) - 12.5f);
                            float mod50 = Mathf.Abs(((spd + 25f) % 50f) - 25f);
                            bool major = mod50 < 2.2f && r >= n * 0.29f && r <= rArcIn;
                            bool minor = mod25 < 1.5f && r >= n * 0.32f && r <= rArcIn;
                            if (major || minor) col = new Color32(240, 245, 255, 255);
                        }
                    }
                    px[y * n + x] = col;
                }
            }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        // 0..1000 m across 360 deg (12 o'clock = 0, clockwise)
        static Texture2D BuildAltDial(int n)
        {
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            float rOuter = n * 0.48f;
            float rInner = n * 0.44f;

            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c, dy = y - c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color32 col = new Color32(0, 0, 0, 0);
                    if (r <= rOuter)
                    {
                        col = r >= rInner ? new Color32(170, 185, 205, 235) : new Color32(12, 17, 26, 215);
                        float angDeg = (Mathf.Atan2(dx, dy) * Mathf.Rad2Deg + 360f) % 360f;
                        float alt = (angDeg / 360f) * 1000f;
                        float mod20 = Mathf.Abs(((alt + 10f) % 20f) - 10f);
                        float mod100 = Mathf.Abs(((alt + 50f) % 100f) - 50f);
                        bool major = mod100 < 3.5f && r >= n * 0.30f && r <= n * 0.43f;
                        bool minor = mod20 < 2.0f && r >= n * 0.36f && r <= n * 0.43f;
                        if (major) col = new Color32(80, 225, 255, 255);
                        else if (minor) col = new Color32(215, 225, 240, 235);
                    }
                    px[y * n + x] = col;
                }
            }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        // Centered needle pointing UP (+Y) for 0 deg rotation
        static Texture2D BuildNeedle(int n)
        {
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            float tip = n * 0.42f;
            float tail = -n * 0.12f;
            for (int y = 0; y < n; y++)
            {
                float dy = y - c;
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r <= n * 0.045f)
                    {
                        px[y * n + x] = new Color32(230, 235, 245, 255);
                    }
                    else if (dy >= tail && dy <= tip)
                    {
                        float halfW = Mathf.Lerp(4.2f, 1.0f, Mathf.Clamp01((dy - tail) / (tip - tail)));
                        if (Mathf.Abs(dx) <= halfW)
                        {
                            px[y * n + x] = dy > 0f ? new Color32(255, 95, 45, 255) : new Color32(180, 190, 205, 255);
                        }
                    }
                }
            }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static Texture2D BuildFpvRing(int n)
        {
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            float r0 = n * 0.24f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c, dy = y - c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    bool ring = Mathf.Abs(r - r0) <= 1.8f;
                    bool wing = Mathf.Abs(dy) <= 1.4f && Mathf.Abs(dx) >= r0 && Mathf.Abs(dx) <= n * 0.46f;
                    bool fin = Mathf.Abs(dx) <= 1.4f && dy >= r0 && dy <= n * 0.44f;
                    if (ring || wing || fin) px[y * n + x] = new Color32(70, 255, 130, 240);
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static Texture2D BuildDiamond(int n)
        {
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            float r = n * 0.40f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Abs(x - c) + Mathf.Abs(y - c);
                    if (Mathf.Abs(d - r) <= 1.8f) px[y * n + x] = new Color32(40, 225, 255, 255);
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static Texture2D BuildChevron(int n)
        {
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x - c, v = y - c; // +v = UP
                    if (v >= -8f && v <= 10f && Mathf.Abs(Mathf.Abs(u) - (10f - v) * 0.7f) <= 2.2f)
                        px[y * n + x] = new Color32(40, 225, 255, 255);
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        void Update()
        {
            if (Plane == null || CarNavMode) return;
            EvaluateCfit();
        }

        void EvaluateCfit()
        {
            var surf = PlanetColors.Surface(Seed);
            Vector3 velW = Plane.Body != null && Plane.Body.linearVelocity.sqrMagnitude > 4f
                ? Plane.Body.linearVelocity.normalized
                : Plane.transform.forward;
            PVec3 fwdP = PView != null
                ? PView.Frame.DirFromUnity(velW)
                : new PVec3(velW.x, velW.y, velW.z);

            PlanetNavigation.SampleTerrainAhead(
                surf,
                Plane.PlanetDir,
                fwdP,
                Plane.AltMslM,
                Plane.SpeedMs,
                aheadBuf,
                out double minClr,
                out double minTti,
                out bool alert);

            CfitClearanceM = minClr;
            CfitTimeToImpactS = minTti;
            bool hasStrip = OverrideStrip.Found || (GlobeMap != null && GlobeMap.HasActiveStrip);
            bool suppressLanding = Plane.Gear.GroundedCount > 0
                || (Plane.AppliedInput.GearDown && Plane.AltAglM < 120.0 && GlobeMap != null && hasStrip && GlobeMap.DistanceToWaypointM < 3000.0);
            CfitWarning = alert && !suppressLanding && Plane.AltAglM > 8.0;
        }

        void UpdateCachedStrings()
        {
            var ic = CultureInfo.InvariantCulture;
            float spdMs = Plane != null ? Plane.SpeedMs : (ExternalSpeedMs != null ? ExternalSpeedMs() : 0f);
            float hdgDeg = Plane != null ? Plane.HeadingDeg : (ExternalHeadingDeg != null ? ExternalHeadingDeg() : 0f);
            PVec3 curDir = Plane != null ? Plane.PlanetDir : (ExternalDir != null ? ExternalDir() : new PVec3(0, 1, 0));

            int ihdg = Mathf.RoundToInt(hdgDeg) % 360;
            if (ihdg < 0) ihdg += 360;
            if (ihdg != kHdg) { kHdg = ihdg; sHdg = "HDG " + ihdg.ToString("000", ic); }

            if (Plane != null)
            {
                float kmh = spdMs * 3.6f;
                int ikmh = Mathf.RoundToInt(kmh);
                if (ikmh != kSpd) { kSpd = ikmh; sSpd = ikmh.ToString(ic); }

                int ims = Mathf.RoundToInt(spdMs);
                if (ims != kMs) { kMs = ims; sMs = ims.ToString(ic) + " m/s"; }

                int imach = Mathf.RoundToInt(Plane.LastAero.Mach * 100f);
                if (imach != kMach) { kMach = imach; sMach = "M " + (imach * 0.01f).ToString("0.00", ic); }

                int msl = Mathf.RoundToInt((float)Plane.AltMslM);
                int ikm = msl >= 0 ? msl / 1000 : -((-msl) / 1000);
                if (ikm != kAltKm) { kAltKm = ikm; sAltKm = ikm.ToString(ic) + " km"; }
                if (msl != kAltMsl) { kAltMsl = msl; sAltMsl = "MSL " + msl.ToString(ic) + " m"; }

                int agl = Mathf.RoundToInt((float)Plane.AltAglM);
                if (agl != kAltAgl) { kAltAgl = agl; sAltAgl = "AGL " + agl.ToString(ic) + " m"; }

                int ivs = Mathf.RoundToInt(Plane.VerticalSpeedMs * 10f);
                if (ivs != kVs) { kVs = ivs; sVs = "VS " + (ivs * 0.1f).ToString("+0.0;-0.0;0.0", ic); }

                int ithr = Mathf.RoundToInt(Plane.AppliedInput.Throttle * 100f);
                if (ithr != kThr) { kThr = ithr; sThr = "THR " + ithr.ToString(ic) + "%"; }

                int ig = Mathf.RoundToInt(Plane.LoadFactorG * 100f);
                if (ig != kG) { kG = ig; sG = "G " + (ig * 0.01f).ToString("0.00", ic); }
            }

            if (GlobeMap != null && GlobeMap.HasWaypoint && PView != null)
            {
                double distM = GlobeMap.DistanceToWaypointM;
                int idist = (int)Math.Round(distM * 0.01); // 100 m steps
                double etaS = distM / Math.Max(spdMs, 10f);
                int ieta = (int)Math.Round(etaS);
                double xtkM = PlanetNavigation.CrossTrackErrorM(curDir, GlobeMap.RouteStartDir, GlobeMap.WaypointDir);
                int ixtk = (int)Math.Round(xtkM * 0.01);
                if (idist != kWpDist || ieta != kWpEta || ixtk != kWpXtk)
                {
                    kWpDist = idist; kWpEta = ieta; kWpXtk = ixtk;
                    string side = xtkM >= 0 ? "R" : "L";
                    double absXtkKm = Math.Abs(xtkM) * 0.001;
                    int mins = ieta / 60, secs = ieta % 60;
                    sWpInfo = string.Format(ic, "{0}  {1:F1} km  ETA {2}:{3:00}  XTK {4:F1} km {5}",
                        GlobeMap.WaypointName, distM * 0.001, mins, secs, absXtkKm, side);
                }
            }
        }

        void OnGUI()
        {
            if (Plane == null && !CarNavMode) return;
            EnsureAssets();
            if (Event.current.type != EventType.Repaint) return;
            if (GlobeMap != null && GlobeMap.IsGlobeOpen) return; // Globe UI owns screen when open

            UpdateCachedStrings();

            if (CarNavMode)
            {
                DrawCompassTape();
                DrawWaypointAndStrip3D();
                GUI.color = Color.white;
                if (CarHint != null)
                {
                    string hint = CarHint();
                    if (!string.IsNullOrEmpty(hint))
                    {
                        float width = Mathf.Min(Screen.width - 24f, 320f);
                        GUI.Label(new Rect((Screen.width - width) * 0.5f, 104f, width, 22f), hint, hintStyle);
                    }
                }
                return;
            }

            DrawTopStatus();
            DrawCompassTape();
            DrawArtificialHorizonAndFpv();
            DrawWaypointAndStrip3D();
            DrawSpeedometer(new Rect(18f, Screen.height - 238f, 196f, 196f));
            DrawAltimeter(new Rect(Screen.width - 280f, Screen.height - 238f, 196f, 196f));
            DrawCfitProfile();
            DrawWarningsAndHints();
            DrawReentryHud();

            GUI.color = Color.white;
        }

        void DrawReentryHud()
        {
            if (ReentryHudActive)
            {
                GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.80f);
                GUI.DrawTexture(new Rect(14f, 88f, 430f, 48f), whiteTex);
                GUI.color = new Color(0.95f, 0.78f, 0.35f, 1f);
                GUI.Label(new Rect(22f, 92f, 414f, 20f), ReentryLine1, smallStyle);
                GUI.color = Color.white;
                GUI.Label(new Rect(22f, 112f, 414f, 20f), ReentryLine2, smallStyle);
            }

            if (CommsBlackout)
            {
                float bx = (Screen.width - 420f) * 0.5f;
                GUI.color = new Color(0.75f, 0.18f, 0.05f, 0.88f);
                GUI.DrawTexture(new Rect(bx, 114f, 420f, 34f), whiteTex);
                GUI.color = new Color(1f, 0.92f, 0.70f, 1f);
                GUI.Label(new Rect(bx + 42f, 121f, 360f, 22f), "COMMS BLACKOUT — PLASMA IONIZATION", medStyle);
            }

            if (!string.IsNullOrEmpty(FootHint))
            {
                GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.80f);
                GUI.DrawTexture(new Rect(14f, ReentryHudActive ? 142f : 88f, 260f, 24f), whiteTex);
                GUI.color = new Color(0.45f, 1f, 0.65f, 1f);
                GUI.Label(new Rect(22f, ReentryHudActive ? 144f : 90f, 244f, 20f), FootHint, smallStyle);
            }
        }

        void DrawTopStatus()
        {
            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.78f);
            GUI.DrawTexture(new Rect(14f, 12f, 340f, 70f), whiteTex);
            GUI.color = Color.white;

            GUI.Label(new Rect(22f, 16f, 95f, 20f), sThr, smallStyle);
            GUI.Label(new Rect(118f, 16f, 80f, 20f), sG, smallStyle);
            GUI.Label(new Rect(200f, 16f, 145f, 20f),
                Plane.AppliedInput.GearDown ? "GEAR DN" : "GEAR UP", smallStyle);

            GUI.Label(new Rect(22f, 36f, 95f, 20f),
                Plane.AppliedInput.Flaps > 0.5f ? "FLAPS DN" : "FLAPS UP", smallStyle);
            GUI.Label(new Rect(118f, 36f, 100f, 20f),
                Plane.AssistEnabled ? "ASSIST ON" : "ASSIST OFF", smallStyle);

            GUI.color = Plane.GodMode ? new Color(0.35f, 1f, 0.45f, 1f) : new Color(1f, 0.72f, 0.25f, 1f);
            GUI.Label(new Rect(222f, 36f, 120f, 20f), Plane.GodMode ? "GOD ON" : "GOD OFF", smallStyle);

            GUI.color = new Color(0.82f, 0.88f, 0.96f, 0.9f);
            if (GlobeMap != null && GlobeMap.WarpFactor > 1)
            {
                GUI.color = new Color(0.25f, 0.90f, 1f, 1f);
                GUI.Label(new Rect(22f, 56f, 120f, 20f), GlobeMap.WarpFactor == 4 ? "WARP 4x" : "WARP 16x", smallStyle);
                GUI.Label(new Rect(120f, 56f, 225f, 20f), StreamInfo, smallStyle);
            }
            else
            {
                GUI.Label(new Rect(22f, 56f, 325f, 20f), StreamInfo, smallStyle);
            }
            GUI.color = Color.white;
        }

        void DrawCompassTape()
        {
            float w = 380f, h = 44f;
            float x0 = (Screen.width - w) * 0.5f;
            float y0 = 12f;
            var rc = new Rect(x0, y0, w, h);

            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.78f);
            GUI.DrawTexture(rc, whiteTex);

            GUI.BeginGroup(rc);
            float cx = w * 0.5f;
            const float pxPerDeg = 3.6f; // +-52 deg visible
            float hdg = Plane != null ? Plane.HeadingDeg : (ExternalHeadingDeg != null ? ExternalHeadingDeg() : 0f);
            PVec3 curDir = Plane != null ? Plane.PlanetDir : (ExternalDir != null ? ExternalDir() : new PVec3(0, 1, 0));

            for (int i = 0; i < 72; i++)
            {
                float deg = i * 5f;
                float diff = FlightAssist.WrapAngleDeg(deg - hdg);
                if (Mathf.Abs(diff) > 52f) continue;
                float px = cx + diff * pxPerDeg;
                bool major = (i % 3) == 0;
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(px - 1f, major ? 24f : 30f, 2f, major ? 16f : 10f), whiteTex);
                string lbl = compassLabels[i];
                if (lbl.Length > 0)
                {
                    GUI.Label(new Rect(px - 18f, 3f, 36f, 18f), lbl, centerSmallStyle);
                }
            }

            // Waypoint bearing bug
            if (GlobeMap != null && GlobeMap.HasWaypoint)
            {
                float wpBearing = (float)PlanetNavigation.GreatCircleBearingDeg(curDir, GlobeMap.WaypointDir);
                float diff = FlightAssist.WrapAngleDeg(wpBearing - hdg);
                float clamped = Mathf.Clamp(diff, -48f, 48f);
                float bx = cx + clamped * pxPerDeg;
                GUI.color = new Color(0.16f, 0.88f, 1f, 1f);
                GUI.DrawTexture(new Rect(bx - 5f, 24f, 10f, 14f), whiteTex);
            }

            // Center lubber line
            GUI.color = new Color(1f, 0.85f, 0.2f, 1f);
            GUI.DrawTexture(new Rect(cx - 1.5f, 20f, 3f, 22f), whiteTex);
            GUI.EndGroup();

            // Digital heading box + waypoint line below tape
            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.85f);
            GUI.DrawTexture(new Rect(x0 + w * 0.5f - 44f, y0 + h + 2f, 88f, 20f), whiteTex);
            GUI.color = Color.white;
            GUI.Label(new Rect(x0 + w * 0.5f - 44f, y0 + h + 2f, 88f, 20f), sHdg, centerSmallStyle);

            if (GlobeMap != null && GlobeMap.HasWaypoint && sWpInfo.Length > 0)
            {
                GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.78f);
                GUI.DrawTexture(new Rect(x0 - 20f, y0 + h + 24f, w + 40f, 20f), whiteTex);
                GUI.color = new Color(0.25f, 0.90f, 1f, 1f);
                GUI.Label(new Rect(x0 - 20f, y0 + h + 24f, w + 40f, 20f), sWpInfo, centerSmallStyle);
            }
        }

        void DrawArtificialHorizonAndFpv()
        {
            float size = 240f;
            float hx = (Screen.width - size) * 0.5f;
            float hy = (Screen.height - size) * 0.5f;
            var box = new Rect(hx, hy, size, size);
            var ctr = new Vector2(size * 0.5f, size * 0.5f);

            GUI.BeginGroup(box);
            Matrix4x4 keep = GUI.matrix;
            GUIUtility.RotateAroundPivot(-Plane.BankDeg, ctr);

            const float pxPerDeg = 4.5f;
            float pitchOff = Plane.PitchDeg * pxPerDeg;

            // Horizon line (0 deg)
            GUI.color = new Color(0.45f, 0.95f, 0.65f, 0.72f);
            float yZero = ctr.y + pitchOff;
            GUI.DrawTexture(new Rect(ctr.x - 95f, yZero - 1f, 70f, 2f), whiteTex);
            GUI.DrawTexture(new Rect(ctr.x + 25f, yZero - 1f, 70f, 2f), whiteTex);

            // Pitch ladder (+-30 deg every 10 deg)
            for (int p = -30; p <= 30; p += 10)
            {
                if (p == 0) continue;
                float yp = ctr.y + (Plane.PitchDeg - p) * pxPerDeg;
                if (yp < 10f || yp > size - 10f) continue;
                GUI.color = p > 0 ? new Color(0.45f, 0.95f, 0.65f, 0.65f) : new Color(0.95f, 0.78f, 0.35f, 0.65f);
                GUI.DrawTexture(new Rect(ctr.x - 48f, yp - 1f, 28f, 2f), whiteTex);
                GUI.DrawTexture(new Rect(ctr.x + 20f, yp - 1f, 28f, 2f), whiteTex);
                GUI.DrawTexture(new Rect(ctr.x - 48f, p > 0 ? yp : yp - 6f, 2f, 7f), whiteTex);
                GUI.DrawTexture(new Rect(ctr.x + 46f, p > 0 ? yp : yp - 6f, 2f, 7f), whiteTex);
            }

            GUI.matrix = keep;

            // Fixed center aircraft waterline symbol
            GUI.color = new Color(1f, 0.88f, 0.25f, 0.9f);
            GUI.DrawTexture(new Rect(ctr.x - 16f, ctr.y - 1f, 10f, 2f), whiteTex);
            GUI.DrawTexture(new Rect(ctr.x + 6f, ctr.y - 1f, 10f, 2f), whiteTex);
            GUI.DrawTexture(new Rect(ctr.x - 2f, ctr.y - 2f, 4f, 4f), whiteTex);

            // Bank ticks at top of horizon box
            for (int b = -30; b <= 30; b += 15)
            {
                float rad = b * Mathf.Deg2Rad;
                float bx = ctr.x + Mathf.Sin(rad) * 96f;
                float by = ctr.y - Mathf.Cos(rad) * 96f;
                GUI.color = b == 0 ? Color.yellow : new Color(0.9f, 0.95f, 1f, 0.75f);
                GUI.DrawTexture(new Rect(bx - 1f, by - 4f, 2f, b == 0 ? 10f : 6f), whiteTex);
            }
            GUI.EndGroup();

            // 3D Flight Path Vector (FPV) projected from velocity vector
            if (Cam != null && Plane.Body != null && Plane.Body.linearVelocity.sqrMagnitude > 25f)
            {
                Vector3 farVel = Plane.transform.position + Plane.Body.linearVelocity.normalized * 1000f;
                Vector3 sp = Cam.WorldToScreenPoint(farVel);
                if (sp.z > 0f)
                {
                    float gx = sp.x;
                    float gy = Screen.height - sp.y;
                    if (gx > 30f && gx < Screen.width - 30f && gy > 30f && gy < Screen.height - 30f)
                    {
                        GUI.color = Color.white;
                        GUI.DrawTexture(new Rect(gx - 18f, gy - 18f, 36f, 36f), fpvTex);
                    }
                }
            }
        }

        void DrawWaypointAndStrip3D()
        {
            if (Cam == null || PView == null || GlobeMap == null || !GlobeMap.HasWaypoint) return;

            Vector3 wpWorld = GlobeMap.WaypointWorldPos(PView.Frame);
            Vector3 sp = Cam.WorldToScreenPoint(wpWorld);
            float margin = 46f;
            float gx = sp.x;
            float gy = Screen.height - sp.y;
            bool inFront = sp.z > 0f;
            bool onScreen = inFront && gx >= margin && gx <= Screen.width - margin && gy >= margin && gy <= Screen.height - margin;

            if (onScreen)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(gx - 14f, gy - 14f, 28f, 28f), diamondTex);
                GUI.color = new Color(0.25f, 0.92f, 1f, 1f);
                GUI.Label(new Rect(gx - 90f, gy + 16f, 180f, 18f), GlobeMap.WaypointName, centerSmallStyle);
            }
            else
            {
                if (!inFront)
                {
                    gx = Screen.width - gx;
                    gy = Screen.height - gy;
                }
                Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                Vector2 dir = new Vector2(gx - center.x, gy - center.y);
                if (dir.sqrMagnitude < 1f) dir = Vector2.up;
                dir.Normalize();

                float maxX = Screen.width * 0.5f - margin;
                float maxY = Screen.height * 0.5f - margin;
                float scale = Mathf.Min(
                    Mathf.Abs(dir.x) > 1e-4f ? maxX / Mathf.Abs(dir.x) : 1e9f,
                    Mathf.Abs(dir.y) > 1e-4f ? maxY / Mathf.Abs(dir.y) : 1e9f);
                Vector2 edge = center + dir * scale;

                Matrix4x4 keep = GUI.matrix;
                float ang = Mathf.Atan2(dir.x, -dir.y) * Mathf.Rad2Deg;
                GUIUtility.RotateAroundPivot(ang, edge);
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(edge.x - 14f, edge.y - 14f, 28f, 28f), chevronTex);
                GUI.matrix = keep;
            }

            // 3D Runway Strip box + 3 deg glideslope cue when within 25 km
            StripInfo activeStrip = OverrideStrip.Found ? OverrideStrip : GlobeMap.ActiveStrip;
            if (activeStrip.Found && GlobeMap.DistanceToWaypointM < 25000.0)
            {
                StripInfo st = activeStrip;
                PlanetNavigation.TangentNorthEast(st.CenterDir, out PVec3 east, out PVec3 north);
                PVec3 side = PVec3.Cross(st.CenterDir, st.ForwardDir).Normalized();
                double rElev = CubeSphere.Radius + st.ElevationM + 2.0;

                PVec3 c0 = (st.StartDir * rElev - side * 20.0);
                PVec3 c1 = (st.StartDir * rElev + side * 20.0);
                PVec3 c2 = (st.EndDir * rElev + side * 20.0);
                PVec3 c3 = (st.EndDir * rElev - side * 20.0);

                DrawWorldSegment(PView.Frame.ToUnity(c0), PView.Frame.ToUnity(c1), new Color(0.25f, 1f, 0.55f, 0.9f), 2.5f);
                DrawWorldSegment(PView.Frame.ToUnity(c1), PView.Frame.ToUnity(c2), new Color(0.25f, 1f, 0.55f, 0.9f), 2.5f);
                DrawWorldSegment(PView.Frame.ToUnity(c2), PView.Frame.ToUnity(c3), new Color(0.25f, 1f, 0.55f, 0.9f), 2.5f);
                DrawWorldSegment(PView.Frame.ToUnity(c3), PView.Frame.ToUnity(c0), new Color(0.25f, 1f, 0.55f, 0.9f), 2.5f);

                // 3-degree glideslope VNAV cue on right side of artificial horizon
                double dHoriz = Math.Max(100.0, PlanetNavigation.GreatCircleDistanceM(Plane.PlanetDir, st.CenterDir));
                double idealAltMsl = st.ElevationM + dHoriz * Math.Tan(3.0 * Math.PI / 180.0);
                float vnavErr = Mathf.Clamp((float)(idealAltMsl - Plane.AltMslM), -300f, 300f) / 300f;
                float vx = Screen.width * 0.5f + 162f;
                float vy = Screen.height * 0.5f - vnavErr * 64f;
                GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.52f);
                GUI.DrawTexture(new Rect(vx - 5f, Screen.height * 0.5f - 68f, 10f, 136f), whiteTex);
                GUI.color = new Color(1f, 1f, 1f, 0.45f);
                GUI.DrawTexture(new Rect(vx - 6f, Screen.height * 0.5f - 1f, 12f, 2f), whiteTex);
                GUI.color = new Color(0.25f, 0.95f, 1f, 0.95f);
                GUI.DrawTexture(new Rect(vx - 6f, vy - 3f, 12f, 6f), whiteTex);
                GUI.Label(new Rect(vx - 14f, Screen.height * 0.5f - 86f, 28f, 16f), "GS", centerSmallStyle);
            }
        }

        void DrawWorldSegment(Vector3 wa, Vector3 wb, Color col, float width)
        {
            Vector3 sa = Cam.WorldToScreenPoint(wa);
            Vector3 sb = Cam.WorldToScreenPoint(wb);
            if (sa.z <= 0.5f || sb.z <= 0.5f) return;
            var pa = new Vector2(sa.x, Screen.height - sa.y);
            var pb = new Vector2(sb.x, Screen.height - sb.y);
            Vector2 d = pb - pa;
            float len = d.magnitude;
            if (len < 1f) return;
            Matrix4x4 keep = GUI.matrix;
            GUI.color = col;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, pa);
            GUI.DrawTexture(new Rect(pa.x, pa.y - width * 0.5f, len, width), whiteTex);
            GUI.matrix = keep;
        }

        void DrawSpeedometer(Rect rc)
        {
            GUI.color = Color.white;
            GUI.DrawTexture(rc, speedDialTex);

            float kmh = Mathf.Clamp(Plane.SpeedMs * 3.6f, 0f, 600f);
            float needleDeg = -120f + (kmh / 600f) * 240f;
            Vector2 pivot = new Vector2(rc.x + rc.width * 0.5f, rc.y + rc.height * 0.5f);
            Matrix4x4 keep = GUI.matrix;
            GUIUtility.RotateAroundPivot(needleDeg, pivot);
            GUI.DrawTexture(rc, needleTex);
            GUI.matrix = keep;

            GUI.Label(new Rect(rc.x + 28f, rc.y + rc.height * 0.56f, rc.width - 56f, 26f), sSpd, bigValStyle);
            GUI.Label(new Rect(rc.x + 28f, rc.y + rc.height * 0.72f, rc.width - 56f, 18f), sMs, centerSmallStyle);
            GUI.Label(new Rect(rc.x + 28f, rc.y + rc.height * 0.83f, rc.width - 56f, 18f), sMach, centerSmallStyle);

            // Integrated THR + AIRBRAKE bars to the right of the speedometer
            float bx = rc.xMax + 10f;
            float bh = rc.height - 28f;
            float by = rc.y + 14f;

            // THR bar (cmd vs spool EnginePower)
            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.82f);
            GUI.DrawTexture(new Rect(bx, by, 18f, bh), whiteTex);
            float thrH = bh * Mathf.Clamp01(Plane.EnginePower);
            GUI.color = new Color(0.25f, 0.88f, 0.45f, 0.95f);
            GUI.DrawTexture(new Rect(bx + 2f, by + bh - thrH, 14f, thrH), whiteTex);
            float cmdY = by + bh * (1f - Mathf.Clamp01(Plane.AppliedInput.Throttle));
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(bx - 1f, cmdY - 1f, 20f, 2f), whiteTex);
            GUI.Label(new Rect(bx - 4f, by + bh + 2f, 32f, 16f), "THR", smallStyle);

            // AIRBRAKE bar
            float abx = bx + 28f;
            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.82f);
            GUI.DrawTexture(new Rect(abx, by, 16f, bh), whiteTex);
            float abH = bh * Mathf.Clamp01(Plane.Airbrake);
            if (abH > 0.5f)
            {
                GUI.color = new Color(1f, 0.55f, 0.12f, 0.95f);
                GUI.DrawTexture(new Rect(abx + 2f, by + bh - abH, 12f, abH), whiteTex);
            }
            GUI.color = Color.white;
            GUI.Label(new Rect(abx - 4f, by + bh + 2f, 36f, 16f), "BRK", smallStyle);
        }

        void DrawAltimeter(Rect rc)
        {
            GUI.color = Color.white;
            GUI.DrawTexture(rc, altDialTex);

            float modM = ((float)Plane.AltMslM % 1000f + 1000f) % 1000f;
            float needleDeg = (modM / 1000f) * 360f;
            Vector2 pivot = new Vector2(rc.x + rc.width * 0.5f, rc.y + rc.height * 0.5f);
            Matrix4x4 keep = GUI.matrix;
            GUIUtility.RotateAroundPivot(needleDeg, pivot);
            GUI.DrawTexture(rc, needleTex);
            GUI.matrix = keep;

            GUI.Label(new Rect(rc.x + 28f, rc.y + rc.height * 0.58f, rc.width - 56f, 24f), sAltKm, bigValStyle);
            GUI.Label(new Rect(rc.x + 18f, rc.y + rc.height * 0.76f, rc.width - 36f, 18f), sAltMsl, centerSmallStyle);

            // Vertical AGL radar altimeter bar + VS tape to the right of altimeter dial
            float bx = rc.xMax + 10f;
            float bh = rc.height - 28f;
            float by = rc.y + 14f;

            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.82f);
            GUI.DrawTexture(new Rect(bx, by, 20f, bh), whiteTex);
            float aglNorm = Mathf.Clamp01((float)Plane.AltAglM / 1000f);
            float aglH = bh * aglNorm;
            Color aglCol = Plane.AltAglM < 60.0
                ? new Color(0.95f, 0.18f, 0.18f, 0.95f)
                : (Plane.AltAglM < 300.0 ? new Color(1f, 0.68f, 0.12f, 0.95f) : new Color(0.22f, 0.86f, 1f, 0.92f));
            GUI.color = aglCol;
            GUI.DrawTexture(new Rect(bx + 2f, by + bh - aglH, 16f, aglH), whiteTex);
            GUI.color = Color.white;
            GUI.Label(new Rect(bx - 12f, by - 18f, 84f, 18f), sAltAgl, smallStyle);

            // VS tape (+-20 m/s)
            float vx = bx + 30f;
            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.82f);
            GUI.DrawTexture(new Rect(vx, by, 18f, bh), whiteTex);
            float midY = by + bh * 0.5f;
            GUI.color = new Color(0.75f, 0.8f, 0.88f, 0.6f);
            GUI.DrawTexture(new Rect(vx, midY - 1f, 18f, 2f), whiteTex);
            float vsNorm = Mathf.Clamp(Plane.VerticalSpeedMs / 20f, -1f, 1f);
            float vsPx = vsNorm * (bh * 0.48f);
            GUI.color = vsNorm >= 0f ? new Color(0.28f, 0.95f, 0.55f, 0.95f) : new Color(1f, 0.62f, 0.18f, 0.95f);
            if (vsPx >= 0f) GUI.DrawTexture(new Rect(vx + 2f, midY - vsPx, 14f, vsPx), whiteTex);
            else GUI.DrawTexture(new Rect(vx + 2f, midY, 14f, -vsPx), whiteTex);
            GUI.color = Color.white;
            GUI.Label(new Rect(vx - 12f, by + bh + 2f, 68f, 18f), sVs, smallStyle);
        }

        void DrawCfitProfile()
        {
            if (CfitClearanceM > 600.0 && !CfitWarning) return;
            float x = Screen.width - 280f;
            float y = Screen.height - 286f;
            GUI.color = new Color(0.04f, 0.06f, 0.10f, 0.82f);
            GUI.DrawTexture(new Rect(x, y, 196f, 40f), whiteTex);

            for (int i = 0; i < aheadBuf.Length; i++)
            {
                double clr = aheadBuf[i].ClearanceM;
                float norm = Mathf.Clamp01(1f - (float)(clr / 600.0));
                float barH = 4f + norm * 24f;
                GUI.color = clr < 100.0 ? new Color(0.95f, 0.18f, 0.18f, 0.95f) : new Color(1f, 0.68f, 0.16f, 0.9f);
                GUI.DrawTexture(new Rect(x + 12f + i * 44f, y + 36f - barH, 32f, barH), whiteTex);
            }
            GUI.color = Color.white;
            GUI.Label(new Rect(x + 6f, y + 2f, 60f, 16f), "TERR", smallStyle);
        }

        void DrawWarningsAndHints()
        {
            if (Plane.InCrashFreeze)
            {
                GUI.Label(new Rect(Screen.width * 0.5f - 210f, Screen.height * 0.30f, 420f, 46f), "CRASH / WATER — RESETTING", warnStyle);
            }
            else if (CfitWarning)
            {
                GUI.Label(new Rect(Screen.width * 0.5f - 170f, Screen.height * 0.24f, 340f, 44f), "TERRAIN — PULL UP", warnStyle);
            }
            else if (Plane.StallWarning)
            {
                GUI.Label(new Rect(Screen.width * 0.5f - 130f, 108f, 260f, 36f), "STALL WARNING", warnStyle);
            }

            if (ShowControlsHint)
            {
                string hint = "W/S pitch  A/D roll  Q/E yaw  Shift/Ctrl thr  B airbrake/brk  G gear  V flaps  T assist  I god  M/N map/globe  J jump  ,/. warp  R reset  Esc exit";
                float w = Mathf.Min(Screen.width - 24f, 1080f);
                GUI.Label(new Rect((Screen.width - w) * 0.5f, Screen.height - 32f, w, 22f), hint, hintStyle);
            }
        }

        void OnDestroy()
        {
            if (speedDialTex != null) Destroy(speedDialTex);
            if (altDialTex != null) Destroy(altDialTex);
            if (needleTex != null) Destroy(needleTex);
            if (fpvTex != null) Destroy(fpvTex);
            if (diamondTex != null) Destroy(diamondTex);
            if (chevronTex != null) Destroy(chevronTex);
            if (darkBgTex != null) Destroy(darkBgTex);
            if (warnTex != null) Destroy(warnTex);
            if (amberTex != null) Destroy(amberTex);
        }
    }
}
