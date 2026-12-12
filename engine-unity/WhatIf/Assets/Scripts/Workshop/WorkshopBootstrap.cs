using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Entry point of the Workshop scene (WI-015). The scene only holds a camera, a light and this component; everything else is created here. The server is the
    /// authority: the building header, every floor and every elevator ride come over HTTP (protocol v0). Without a server there is NO offline fallback, only the
    /// error screen with the command to start it.
    /// </summary>
    public sealed class WorkshopBootstrap : MonoBehaviour
    {
        public enum PhaseKind { Connecting, Loading, Ready }

        [Tooltip("Shader of the one-material-per-type floor materials; serialized so the player build keeps it.")]
        public Shader LitShader;
        [Tooltip("Read-only car tire material (Assets/Materials/Car/tire.mat) for track tyre barriers.")]
        public Material TireMaterial;
        public Material GuardrailMaterial;
        public Material TyreStripeRedMaterial;
        public Material TyreStripeWhiteMaterial;
        public Material BridgeDeckMaterial;

        public WorkshopOptions Options;
        public WorkshopClient Client;
        public ZonioWorkshopClient Zonio;
        public ZonioUnitAssembler UnitAssembler;
        public ConsoleView Console;     // WI-056: chat/command console, replaces the right-hand Zonio panels
        public WorkshopCatalogModal CatalogModal;
        public WorkshopPlacementController Placement;
        public WorkshopWalker Walker;
        public ElevatorPanel Panel;
        public BuildingDef Header;      // header only: floors[] without columns / slots
        public FloorDef Floor;          // the one floor that exists
        public KartTrackDef CurrentTrack { get; private set; }
        public IKartHost KartHost;
        public event Action<FloorDef, KartTrackDef> FloorShown;
        public bool SuppressKartTrack;
        public bool FlattenKartTrack;
        public PhaseKind Phase = PhaseKind.Connecting;
        public string ErrorText = "";
        public string Status = "";
        public int FloorCount { get { return Header != null ? Header.floors.Length : 0; } }
        public int CurrentIndex { get { return Floor != null ? Floor.index : -1; } }

        const string OccupantId = "player-1";
        public const float SpawnBackMeters = 4f;   // spawn distance in front of the e1 landing, outside the 2 m door reach (návrh)
        WorkshopMaterials _mats;
        GameObject _floorGo;
        float _statusUntil;
        bool _riding;

        void Start()
        {
            Options = WorkshopOptions.Parse(Environment.GetCommandLineArgs());
            Application.runInBackground = true;
            Client = gameObject.AddComponent<WorkshopClient>();
            Client.Configure(Options);
            ErrorText = "Připojuji se k " + Options.Server + " ...";
            if (LitShader == null) LitShader = Shader.Find("Universal Render Pipeline/Lit");
            _mats = new WorkshopMaterials(LitShader, TireMaterial, GuardrailMaterial, TyreStripeRedMaterial, TyreStripeWhiteMaterial, BridgeDeckMaterial);

            var cam = Camera.main;
            var walkerGo = new GameObject("Walker");
            Walker = walkerGo.AddComponent<WorkshopWalker>();
            Walker.Attach(cam);
            Panel = gameObject.AddComponent<ElevatorPanel>(); Panel.Boot = this;
            gameObject.AddComponent<WorkshopHud>().Boot = this;

            bool isAuto = Options.DemoDir != null || Options.MeasureDir != null || Options.ShotDir != null || Options.Reality1TestDir != null || Options.Reality1AssemblyDir != null;
            Zonio = gameObject.AddComponent<ZonioWorkshopClient>();
            var zDesk = gameObject.AddComponent<ZonioDesk3D>(); zDesk.Boot = this; zDesk.Zonio = Zonio; zDesk.LitShader = LitShader;
            var zBeacon = gameObject.AddComponent<ZonioLabBeacon>(); zBeacon.Boot = this; zBeacon.Zonio = Zonio; zBeacon.LitShader = LitShader;
            UnitAssembler = gameObject.AddComponent<ZonioUnitAssembler>(); UnitAssembler.Boot = this; UnitAssembler.Zonio = Zonio; UnitAssembler.LitShader = LitShader;
            Console = gameObject.AddComponent<ConsoleView>(); Console.Boot = this;
            CatalogModal = gameObject.AddComponent<WorkshopCatalogModal>(); CatalogModal.Boot = this;
            Placement = gameObject.AddComponent<WorkshopPlacementController>(); Placement.Boot = this; Placement.LitShader = LitShader;

            BuildGround();
            Client.StartEvents();
            Debug.Log("WORKSHOP start server=" + Options.Server + " building=" + Options.BuildingId + " spawnFloor=" + Options.SpawnFloor);
            StartCoroutine(Connect());
            if (isAuto)
            {
                Walker.InputEnabled = false;
                gameObject.AddComponent<WorkshopAutomation>().Boot = this;
            }
            else Cursor.lockState = CursorLockMode.Locked;
        }

        void Update()
        {
            if (Status.Length > 0 && Time.unscaledTime > _statusUntil) Status = "";
        }

        public void Say(string text, float seconds = 5f) { Status = text; _statusUntil = Time.unscaledTime + seconds; Debug.Log("WORKSHOP " + text); }

        void BuildGround()
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Plane);
            g.name = "Ground";
            UnityEngine.Object.Destroy(g.GetComponent<Collider>());
            g.transform.position = new Vector3(80f, -0.35f, 60f);
            g.transform.localScale = new Vector3(600f, 1f, 600f);   // 6 km x 6 km
            g.GetComponent<MeshRenderer>().sharedMaterial = _mats.Ground;
            g.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        IEnumerator Connect()
        {
            while (true)
            {
                Phase = PhaseKind.Connecting;
                string err = null; BuildingDef header = null;
                yield return Client.Get<BuildingDef>("/v0/buildings/" + Options.BuildingId, r => { header = r.Body; err = r.Error; });
                if (err == null && header != null && header.floors != null && header.floors.Length > 0)
                {
                    Header = header;
                    int spawn = Mathf.Clamp(Options.SpawnFloor, 0, header.floors.Length - 1);
                    Phase = PhaseKind.Loading;
                    FloorDef floor = null; string ferr = null;
                    yield return Client.Get<FloorDef>("/v0/buildings/" + Options.BuildingId + "/floors/" + spawn, r => { floor = r.Body; ferr = r.Error; });
                    if (ferr == null && floor != null)
                    {
                        ShowFloor(floor);
                        var s = FirstElevator();
                        if (s != null) TeleportToLanding(s, floor, SpawnBackMeters);
                        else if (floor.homeFloorplan != null)
                            Walker.Teleport(new Vector3((float)Header.width * 0.5f, (float)floor.elevation, 1f), 0);
                        Panel.Target = spawn;
                        Phase = PhaseKind.Ready;
                        if (Zonio != null) Zonio.Begin(Client);
                        yield break;
                    }
                    err = "patro " + spawn + ": " + ferr;
                }
                ErrorText = "Server Dílny není dostupný.\n\n" +
                    "Adresa: " + Options.Server + "\nChyba: " + (err ?? "neznámá") + "\n\n" +
                    "Spusť server v jiném okně (PowerShell):\n  powershell -NoProfile -ExecutionPolicy Bypass -File D:\\workspace\\what_if\\tools\\whatif-workshop\\run-server.ps1 -Port " + PortOf(Options.Server) + "\n\n" +
                    "Klient to zkouší znovu každé 2 s a po startu serveru sám postaví patro.\nBez serveru Dílna nemá žádný offline režim.";
                Debug.Log("WORKSHOP no server: " + err);
                yield return new WaitForSecondsRealtime(2f);
            }
        }

        static string PortOf(string url)
        {
            try { return new Uri(url).Port.ToString(); } catch (Exception) { return "5280"; }
        }

        ShaftDef FirstElevator()
        {
            ShaftDef first = null;
            foreach (var s in Header.core.shafts)
            {
                if (s.kind != ShaftKinds.Elevator) continue;
                if (s.id == "e1") return s;
                if (first == null) first = s;
            }
            return first;
        }

        void ShowFloor(FloorDef floor)
        {
            if (_floorGo != null) UnityEngine.Object.Destroy(_floorGo);
            Floor = floor;
            CurrentTrack = !SuppressKartTrack && IsKartTrackFloor(floor) ? LoadAndGenerateTrackV2(floor) : null;
            _floorGo = FloorBuilder.Build(Header, floor, _mats, CurrentTrack);
            if (FlattenKartTrack && _floorGo != null)
            {
                Transform trackRoot = _floorGo.transform.Find("KartTrack");
                if (trackRoot != null)
                {
                    foreach (string name in new[] { "TrackTyreStacks", "TrackBarrierColliders", "TrackGuardrails" })
                    {
                        Transform child = trackRoot.Find(name);
                        if (child != null) UnityEngine.Object.DestroyImmediate(child.gameObject);
                    }
                }
            }
            if (FloorShown != null) FloorShown(floor, CurrentTrack);
        }

        KartTrackDef LoadAndGenerateTrackV2(FloorDef floor)
        {
            string path = Path.Combine(Application.streamingAssetsPath, "Track", "kart-track.v2.json");
            if (!File.Exists(path))
            {
                Debug.LogError("WORKSHOP KART v2 layout file missing (no fallback to v1): " + path);
                return null;
            }
            string json = File.ReadAllText(path);
            var layout = JsonUtility.FromJson<KartTrackLayoutDef>(json);
            if (layout == null || layout.points == null || layout.points.Length < 4)
            {
                Debug.LogError("WORKSHOP KART v2 layout invalid or empty (no fallback to v1): " + path);
                return null;
            }
            var track = KartTrackGenerator.GenerateV2(Header, floor, layout);
            if (track != null && FlattenKartTrack)
            {
                if (track.centerlineY != null)
                    for (int i = 0; i < track.centerlineY.Length; i++) track.centerlineY[i] = 0f;
                track.bridges = Array.Empty<KartBridgeDef>();
            }
            return track;
        }

        static bool IsKartTrackFloor(FloorDef floor)
        {
            if (floor == null || floor.slots == null) return false;
            for (int i = 0; i < floor.slots.Length; i++)
            {
                var kinds = floor.slots[i] != null ? floor.slots[i].allowedKinds : null;
                if (kinds == null) continue;
                for (int j = 0; j < kinds.Length; j++)
                    if (kinds[j] == "kart_track") return true;
            }
            return false;
        }

        /// <summary>Feet at the landing of <paramref name="s"/> on <paramref name="floor"/>, facing the door.</summary>
        void TeleportToLanding(ShaftDef s, FloorDef floor, float backMeters = 0f)
        {
            float dx = (float)(s.doorX - s.landingX), dz = (float)(s.doorZ - s.landingZ);
            float yaw = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            var back = new Vector2(-dx, -dz).normalized * backMeters;   // away from the door, so the player first WALKS to the elevator
            Walker.Teleport(new Vector3((float)s.landingX + back.x, (float)floor.elevation, (float)s.landingZ + back.y), yaw);
        }

        public bool Riding { get { return _riding; } }

        /// <summary>Ride request through the server. ok => the target floor is built and the player stands at the returned point; not ok => <c>reason</c> on the HUD.</summary>
        public void RequestElevator(ShaftDef shaft, int toFloor)
        {
            if (_riding || Phase != PhaseKind.Ready) return;
            StartCoroutine(Ride(shaft, toFloor));
        }

        IEnumerator Ride(ShaftDef shaft, int toFloor)
        {
            return RideCore(shaft, toFloor, null);
        }

        /// <summary>
        /// WI-056 //tp: stand at the landing of the first elevator of the current floor (the server only lets a ride start within door reach, like the floor selector),
        /// then ride through the server like a player. <paramref name="done"/>(ok, text): the server's answer, or its <c>reason</c> when it refuses.
        /// </summary>
        public IEnumerator TeleportToFloor(int floor, Action<bool, string> done)
        {
            if (Phase != PhaseKind.Ready || Header == null || Floor == null) { done(false, "Dílna ještě není připravená"); yield break; }
            if (floor < 0 || floor >= FloorCount) { done(false, "patro " + floor + " neexistuje (0.." + (FloorCount - 1) + ")"); yield break; }
            if (_riding) { done(false, "výtah právě jede"); yield break; }
            var shaft = FirstElevator();
            if (shaft == null) { done(false, "budova nemá výtah"); yield break; }
            if (floor == Floor.index) { TeleportToLanding(shaft, Floor); done(true, "patro " + floor + " (už tu jsi, přesun k výtahu)"); yield break; }
            TeleportToLanding(shaft, Floor);
            yield return null; yield return null;   // the walker and the elevator panel settle after a teleport (same wait as the demo ride)
            yield return RideCore(shaft, floor, done);
        }

        IEnumerator RideCore(ShaftDef shaft, int toFloor, Action<bool, string> done)
        {
            _riding = true;
            var p = Walker.Feet;
            var req = new ElevatorRequest
            {
                buildingId = Header.id, shaftId = shaft.id, fromFloor = Floor.index, toFloor = toFloor,
                occupantId = OccupantId, x = p.x, y = Floor.elevation, z = p.z
            };
            ElevatorResult res = null; string err = null;
            yield return Client.Post<ElevatorResult>("/v0/elevator/request", JsonUtility.ToJson(req), r => { res = r.Body; err = r.Error; });
            if (err != null || res == null) { Say("Výtah: " + (err ?? "bez odpovědi")); if (done != null) done(false, "výtah: " + (err ?? "bez odpovědi")); _riding = false; yield break; }
            if (!res.ok) { Say("Výtah odmítl: " + res.reason); if (done != null) done(false, "výtah odmítl: " + res.reason); _riding = false; yield break; }
            FloorDef floor = null; string ferr = null;
            yield return Client.Get<FloorDef>("/v0/buildings/" + Header.id + "/floors/" + res.floorIndex, r => { floor = r.Body; ferr = r.Error; });
            if (ferr != null || floor == null) { Say("Patro " + res.floorIndex + " se nenačetlo: " + ferr); if (done != null) done(false, "patro " + res.floorIndex + " se nenačetlo: " + ferr); _riding = false; yield break; }
            ShowFloor(floor);
            float yaw = Mathf.Atan2((float)(shaft.doorX - res.x), (float)(shaft.doorZ - res.z)) * Mathf.Rad2Deg;
            Walker.Teleport(new Vector3((float)res.x, (float)res.y, (float)res.z), yaw);
            Panel.Target = res.floorIndex;
            Say("Patro " + res.floorIndex + " (" + floor.bandId + ")", 3f);
            if (done != null) done(true, "patro " + res.floorIndex + " (" + floor.bandId + ")");
            _riding = false;
        }

        /// <summary>For the automatic demo: stand at the landing of the first elevator of the CURRENT floor.</summary>
        public void ReturnToLanding()
        {
            var s = FirstElevator(); if (s != null && Floor != null) TeleportToLanding(s, Floor);
        }
    }
}
