using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using WhatIf.Workshop;

// Dependency-free console test runner for WhatIf.Workshop (WI-013): exit 0 = ALL PASSED, 1 = a check failed.
internal static class Program
{
    private const double Eps = 1e-9;
    private static int _failures;

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? " :: " + detail : "")}");
        if (!ok)
        {
            _failures++;
        }
    }

    private sealed class FakeElevator : IElevator
    {
        public ElevatorResult Request(ElevatorRequest r)
        {
            return new ElevatorResult
            {
                ok = true,
                reason = "fake-ride",
                floorIndex = r.toFloor,
                x = 99.0,
                y = 123.0,
                z = 77.0,
                durationSeconds = 42.5
            };
        }
    }

    private static ElevatorResult InvokeCallerElevator(ModuleRegistry registry, ModuleSelection selection, ElevatorRequest request)
    {
        IElevator elevator = registry.Resolve<IElevator>(WorkshopRoles.Elevator, selection);
        return elevator.Request(request);
    }

    private static int Main()
    {
        TestProjectConstraintsAndJsonDtos();
        TestDefaultSkyscraperAndDeterminism();
        TestOffGridCoreGeometry();
        TestFloorBandsAndHall();
        TestScale300FloorsWithThreeHalls();
        TestModuleRegistrySwappingAndErrors();
        TestTeleportElevator();
        TestSystemClock();

        Console.WriteLine(_failures == 0
            ? "ALL WhatIf.Workshop.Tests PASSED"
            : $"FAILED {_failures} check(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestProjectConstraintsAndJsonDtos()
    {
        string repoRoot = FindRepoRoot();
        string csprojPath = Path.Combine(repoRoot, "src", "WhatIf.Workshop", "WhatIf.Workshop.csproj");
        Check("WhatIf.Workshop.csproj exists", File.Exists(csprojPath), csprojPath);

        XDocument doc = XDocument.Load(csprojPath);
        string tfm = "";
        foreach (XElement el in doc.Descendants("TargetFramework"))
        {
            tfm = el.Value.Trim();
        }
        int pkgCount = 0;
        foreach (XElement _ in doc.Descendants("PackageReference"))
        {
            pkgCount++;
        }
        int projRefCount = 0;
        foreach (XElement _ in doc.Descendants("ProjectReference"))
        {
            projRefCount++;
        }
        Check("csproj targets netstandard2.1 with 0 packages and 0 project refs",
            tfm == "netstandard2.1" && pkgCount == 0 && projRefCount == 0,
            $"tfm={tfm}, packages={pkgCount}, projectRefs={projRefCount}");

        string srcDir = Path.Combine(repoRoot, "src", "WhatIf.Workshop");
        bool hasUnityRef = false;
        foreach (string csFile in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            if (File.ReadAllText(csFile).Contains("UnityEngine", StringComparison.Ordinal))
            {
                hasUnityRef = true;
            }
        }
        Check("no UnityEngine reference in WhatIf.Workshop sources", !hasUnityRef);

        Type[] dtoTypes =
        {
            typeof(SiteDef),
            typeof(PlotDef),
            typeof(BuildingSpec),
            typeof(CoreSpec),
            typeof(ShaftSpec),
            typeof(FloorBandSpec),
            typeof(BuildingDef),
            typeof(CoreDef),
            typeof(ShaftDef),
            typeof(FloorDef),
            typeof(ColumnDef),
            typeof(SlotDef),
            typeof(ModuleManifest),
            typeof(ModuleBinding),
            typeof(ModuleSelection),
            typeof(ElevatorRequest),
            typeof(ElevatorResult)
        };
        bool allSerializablePublicFieldsOnly = true;
        string badDto = "";
        foreach (Type t in dtoTypes)
        {
#pragma warning disable SYSLIB0050 // Unity JsonUtility inspects the IL Serializable flag on netstandard2.1 DTOs
            bool isSer = t.IsSerializable;
#pragma warning restore SYSLIB0050
            PropertyInfo[] props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            FieldInfo[] fields = t.GetFields(BindingFlags.Public | BindingFlags.Instance);
            if (!isSer || props.Length != 0 || fields.Length == 0)
            {
                allSerializablePublicFieldsOnly = false;
                badDto = t.Name;
                break;
            }
        }
        Check("all DTO types are [Serializable] with public fields and 0 public properties", allSerializablePublicFieldsOnly, badDto);

        SiteDef site = WorkshopDefaults.CityBlock();
        Check("CityBlock has skyscraper, substation, generator-yard, street plots",
            site.plots.Length == 4
            && site.plots[0].kind == PlotKinds.Building
            && site.plots[0].buildingId == WorkshopDefaults.SkyscraperId
            && site.plots[1].kind == PlotKinds.Substation
            && site.plots[2].kind == PlotKinds.GeneratorYard
            && site.plots[3].kind == PlotKinds.Street);

        var optsExact = new JsonSerializerOptions { IncludeFields = true };
        var optsCamel = new JsonSerializerOptions { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        string jsonExact = JsonSerializer.Serialize(site, optsExact);
        string jsonCamel = JsonSerializer.Serialize(site, optsCamel);
        SiteDef roundTrip = JsonSerializer.Deserialize<SiteDef>(jsonCamel, optsExact);
        Check("DTO JSON round-trip matches identically under exact and CamelCase policies (JsonUtility + System.Text.Json compatible)",
            jsonExact == jsonCamel && roundTrip != null && roundTrip.plots.Length == 4 && roundTrip.plots[0].buildingId == WorkshopDefaults.SkyscraperId);
    }

    private static void TestDefaultSkyscraperAndDeterminism()
    {
        BuildingSpec specA = WorkshopDefaults.Skyscraper();
        BuildingSpec specB = WorkshopDefaults.Skyscraper();

        BuildingDef b1 = BuildingGenerator.Generate(specA);
        BuildingDef b2 = BuildingGenerator.Generate(specB);

        var jsonOpts = new JsonSerializerOptions { IncludeFields = true };
        string s1 = JsonSerializer.Serialize(b1, jsonOpts);
        string s2 = JsonSerializer.Serialize(b2, jsonOpts);
        Check("BuildingGenerator is deterministic (two runs on Skyscraper() produce identical JSON)", s1 == s2, $"bytes={s1.Length}");

        Check("Skyscraper floorCount = 40, ground = 5.0 m, typical = 3.6 m, totalHeight = 145.4 m",
            b1.floors.Length == 40
            && Near(b1.floors[0].elevation, 0.0)
            && Near(b1.floors[0].height, 5.0)
            && Near(b1.floors[1].elevation, 5.0)
            && Near(b1.floors[1].height, 3.6)
            && Near(b1.floors[39].elevation, 5.0 + 38.0 * 3.6)
            && Near(b1.totalHeight, 5.0 + 39.0 * 3.6),
            string.Format(CultureInfo.InvariantCulture, "f0={0:F2}@{1:F2}, f1={2:F2}@{3:F2}, f39={4:F2}@{5:F2}, total={6:F2}",
                b1.floors[0].height, b1.floors[0].elevation,
                b1.floors[1].height, b1.floors[1].elevation,
                b1.floors[39].height, b1.floors[39].elevation,
                b1.totalHeight));

        Check("Skyscraper core spans all 40 floors with 2 elevators and 1 stair",
            b1.core != null
            && b1.core.fromFloor == 0
            && b1.core.floorCount == 40
            && b1.core.shafts.Length == 3
            && b1.core.shafts[0].kind == ShaftKinds.Elevator
            && b1.core.shafts[1].kind == ShaftKinds.Elevator
            && b1.core.shafts[2].kind == ShaftKinds.Stair);

        VerifyBuildingInvariants("Skyscraper", specA, b1);

        Console.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "SAMPLE Skyscraper: floors={0}, f0=(elev={1:F2},h={2:F2},cols={3},slots={4}), f1=(elev={5:F2},h={6:F2},cols={7},slots={8}), f38=(elev={9:F2},h={10:F2},slots={11}), f39=(elev={12:F2},h={13:F2},slots={14}), totalHeight={15:F2}",
            b1.floors.Length,
            b1.floors[0].elevation, b1.floors[0].height, b1.floors[0].columns.Length, b1.floors[0].slots.Length,
            b1.floors[1].elevation, b1.floors[1].height, b1.floors[1].columns.Length, b1.floors[1].slots.Length,
            b1.floors[38].elevation, b1.floors[38].height, b1.floors[38].slots.Length,
            b1.floors[39].elevation, b1.floors[39].height, b1.floors[39].slots.Length,
            b1.totalHeight));
    }

    private static void TestOffGridCoreGeometry()
    {
        BuildingSpec spec = WorkshopDefaults.Skyscraper();
        spec.id = "off-grid-core";
        spec.floorCount = 3;
        spec.core.x = 13.3;
        spec.core.z = 9.7;
        spec.core.width = 11.4;
        spec.core.depth = 8.9;
        spec.core.shafts[0].x = 13.3;
        spec.core.shafts[0].z = 9.7;
        spec.core.shafts[1].x = 20.7;
        spec.core.shafts[1].z = 9.7;
        spec.core.shafts[2].x = 13.3;
        spec.core.shafts[2].z = 14.0;
        spec.core.shafts[2].width = 11.4;
        spec.core.shafts[2].depth = 4.6;

        BuildingDef def = BuildingGenerator.Generate(spec);
        VerifyBuildingInvariants("OffGridCore", spec, def);
    }

    private static void TestFloorBandsAndHall()
    {
        BuildingSpec spec = WorkshopDefaults.Skyscraper();
        spec.id = "banded-skyscraper";
        double hallHeight = 3.0 * spec.floorHeight; // 10.8 m
        spec.bands = new[]
        {
            new FloorBandSpec
            {
                id = "kart-hall",
                fromFloor = 5,
                floorCount = 2,
                floorHeight = hallHeight,
                columnSpacing = 0.0,
                slotKinds = new[] { "kart-track", SlotKinds.Power }
            },
            new FloorBandSpec
            {
                id = "datacenter-band",
                fromFloor = 15,
                floorCount = 4,
                floorHeight = 4.5,
                columnSpacing = 6.0,
                slotKinds = new[] { SlotKinds.Rack, SlotKinds.Power, SlotKinds.Data }
            }
        };

        BuildingDef def = BuildingGenerator.Generate(spec);
        VerifyBuildingInvariants("BandedSkyscraper", spec, def);

        Check("hall band floors 5..6 have 3x height (10.8 m) and bandId = kart-hall",
            Near(def.floors[5].height, hallHeight)
            && Near(def.floors[6].height, hallHeight)
            && def.floors[5].bandId == "kart-hall"
            && Near(def.floors[7].elevation, 5.0 + 4.0 * 3.6 + 2.0 * hallHeight));

        int hallInteriorCols = CountInteriorColumns(def.floors[5], def.width, def.depth)
            + CountInteriorColumns(def.floors[6], def.width, def.depth);
        Check("hall band (columnSpacing = 0) has 0 interior columns and perimeter columns > 0",
            hallInteriorCols == 0 && def.floors[5].columns.Length > 0 && def.floors[5].slots.Length == 4,
            $"interiorCols={hallInteriorCols}, perimCols={def.floors[5].columns.Length}, hallSlots={def.floors[5].slots.Length}");

        int dcInteriorCols = CountInteriorColumns(def.floors[15], def.width, def.depth);
        int stdInteriorCols = CountInteriorColumns(def.floors[1], def.width, def.depth);
        Check("datacenter band (6 m grid, 4.5 m height) differs in grid from standard 8 m floor",
            Near(def.floors[15].height, 4.5)
            && dcInteriorCols > stdInteriorCols
            && def.floors[15].slots.Length > def.floors[1].slots.Length
            && def.floors[15].slots[0].allowedKinds[0] == SlotKinds.Rack,
            $"dcInterior={dcInteriorCols} vs stdInterior={stdInteriorCols}, dcSlots={def.floors[15].slots.Length} vs stdSlots={def.floors[1].slots.Length}");

        // Overlap exception must contain the band name
        BuildingSpec overlapSpec = WorkshopDefaults.Skyscraper();
        overlapSpec.bands = new[]
        {
            new FloorBandSpec { id = "alpha-hall", fromFloor = 4, floorCount = 4, floorHeight = 8.0, columnSpacing = 0.0 },
            new FloorBandSpec { id = "beta-range", fromFloor = 7, floorCount = 3, floorHeight = 6.0, columnSpacing = 10.0 }
        };
        bool overlapThrewWithName = false;
        string overlapMsg = "";
        try
        {
            BuildingGenerator.Generate(overlapSpec);
        }
        catch (ArgumentException ex)
        {
            overlapMsg = ex.Message;
            overlapThrewWithName = ex.Message.Contains("beta-range", StringComparison.Ordinal)
                && ex.Message.Contains("alpha-hall", StringComparison.Ordinal);
        }
        Check("overlapping bands throw ArgumentException naming both bands", overlapThrewWithName, overlapMsg);

        // Overflow exception must contain the band name
        BuildingSpec overflowSpec = WorkshopDefaults.Skyscraper();
        overflowSpec.bands = new[]
        {
            new FloorBandSpec { id = "penthouse-overflow", fromFloor = 38, floorCount = 5, floorHeight = 5.0, columnSpacing = 8.0 }
        };
        bool overflowThrewWithName = false;
        string overflowMsg = "";
        try
        {
            BuildingGenerator.Generate(overflowSpec);
        }
        catch (ArgumentException ex)
        {
            overflowMsg = ex.Message;
            overflowThrewWithName = ex.Message.Contains("penthouse-overflow", StringComparison.Ordinal);
        }
        Check("band exceeding floorCount throws ArgumentException naming the band", overflowThrewWithName, overflowMsg);
    }

    private static void TestScale300FloorsWithThreeHalls()
    {
        var spec = new BuildingSpec
        {
            id = "mega-skyscraper-scale-test",
            width = 150.0,
            depth = 150.0,
            floorCount = 300,
            groundFloorHeight = 6.0,
            floorHeight = 4.0,
            slabThickness = 0.35,
            columnSpacing = 8.0,
            slotKinds = new[] { SlotKinds.Power, SlotKinds.Data, SlotKinds.Rack },
            core = new CoreSpec
            {
                x = 63.0,
                z = 63.0,
                width = 24.0,
                depth = 24.0,
                shafts = new[]
                {
                    new ShaftSpec { id = "elev-1", kind = ShaftKinds.Elevator, x = 63.0, z = 63.0, width = 6.0, depth = 6.0, doorSide = DoorSides.South, landingOffset = 0.6 },
                    new ShaftSpec { id = "elev-2", kind = ShaftKinds.Elevator, x = 81.0, z = 63.0, width = 6.0, depth = 6.0, doorSide = DoorSides.South, landingOffset = 0.6 },
                    new ShaftSpec { id = "stair-1", kind = ShaftKinds.Stair, x = 63.0, z = 81.0, width = 24.0, depth = 6.0, doorSide = DoorSides.North, landingOffset = 0.6 }
                }
            },
            bands = new[]
            {
                new FloorBandSpec { id = "hall-karting", fromFloor = 20, floorCount = 1, floorHeight = 12.0, columnSpacing = 0.0, slotKinds = new[] { "karting", SlotKinds.Power } },
                new FloorBandSpec { id = "hall-shooting-range", fromFloor = 120, floorCount = 1, floorHeight = 12.0, columnSpacing = 0.0, slotKinds = new[] { "shooting-range", SlotKinds.Power } },
                new FloorBandSpec { id = "hall-sky-arena", fromFloor = 240, floorCount = 1, floorHeight = 12.0, columnSpacing = 0.0, slotKinds = new[] { "arena", SlotKinds.Power } }
            }
        };

        var sw1 = Stopwatch.StartNew();
        BuildingDef run1 = BuildingGenerator.Generate(spec);
        sw1.Stop();

        var sw2 = Stopwatch.StartNew();
        BuildingDef run2 = BuildingGenerator.Generate(spec);
        sw2.Stop();

        bool same = run1.floors.Length == 300
            && run2.floors.Length == 300
            && Near(run1.totalHeight, run2.totalHeight);
        long totalSlots = 0;
        long totalColumns = 0;
        for (int f = 0; f < run1.floors.Length && same; f++)
        {
            FloorDef a = run1.floors[f];
            FloorDef b = run2.floors[f];
            totalSlots += a.slots.Length;
            totalColumns += a.columns.Length;
            if (!Near(a.elevation, b.elevation) || !Near(a.height, b.height)
                || a.columns.Length != b.columns.Length || a.slots.Length != b.slots.Length)
            {
                same = false;
                break;
            }
            for (int s = 0; s < a.slots.Length; s++)
            {
                if (a.slots[s].id != b.slots[s].id
                    || !Near(a.slots[s].x, b.slots[s].x)
                    || !Near(a.slots[s].z, b.slots[s].z)
                    || !Near(a.slots[s].width, b.slots[s].width)
                    || !Near(a.slots[s].depth, b.slots[s].depth))
                {
                    same = false;
                    break;
                }
            }
        }

        int hallInterior = CountInteriorColumns(run1.floors[20], 150.0, 150.0)
            + CountInteriorColumns(run1.floors[120], 150.0, 150.0)
            + CountInteriorColumns(run1.floors[240], 150.0, 150.0);

        // Spot-check geometry invariants on ground, regular, hall, and top floors (plus elevation sum across all 300)
        VerifyFloorGeometry("Scale300-f0", spec, run1.floors[0]);
        VerifyFloorGeometry("Scale300-f20-hall", spec, run1.floors[20]);
        VerifyFloorGeometry("Scale300-f120-hall", spec, run1.floors[120]);
        VerifyFloorGeometry("Scale300-f240-hall", spec, run1.floors[240]);
        VerifyFloorGeometry("Scale300-f299", spec, run1.floors[299]);

        double expectedElevation = 0.0;
        bool elevationsExact = true;
        for (int f = 0; f < run1.floors.Length; f++)
        {
            if (!Near(run1.floors[f].elevation, expectedElevation))
            {
                elevationsExact = false;
                break;
            }
            expectedElevation += run1.floors[f].height;
        }

        string summary = string.Format(
            CultureInfo.InvariantCulture,
            "run1={0:F2} ms, run2={1:F2} ms, floors={2}, totalHeight={3:F2} m, totalSlots={4}, totalCols={5}, stdFloor=(slots={6},cols={7}), hallFloor=(slots={8},cols={9},interiorCols={10})",
            sw1.Elapsed.TotalMilliseconds,
            sw2.Elapsed.TotalMilliseconds,
            run1.floors.Length,
            run1.totalHeight,
            totalSlots,
            totalColumns,
            run1.floors[1].slots.Length,
            run1.floors[1].columns.Length,
            run1.floors[20].slots.Length,
            run1.floors[20].columns.Length,
            hallInterior);

        Check("scale test 150x150 m / 300 floors / 3 halls deterministic + 0 hall interior columns + exact elevations",
            same && hallInterior == 0 && elevationsExact,
            summary);
    }

    private static void TestModuleRegistrySwappingAndErrors()
    {
        BuildingDef sky = BuildingGenerator.Generate(WorkshopDefaults.Skyscraper());
        var ctx = new ModuleContext(new[] { sky });
        ModuleRegistry registry = WorkshopDefaults.CreateRegistry(ctx);
        registry.Register<IElevator>(WorkshopRoles.Elevator, "fake", _ => new FakeElevator());

        ShaftDef elevShaft = sky.core.shafts[0];
        var req = new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elevShaft.id,
            fromFloor = 0,
            toFloor = 10,
            occupantId = "player-1",
            x = elevShaft.landingX,
            y = 0.0,
            z = elevShaft.landingZ
        };

        ModuleSelection selTeleport = WorkshopDefaults.DefaultModuleSelection();
        ElevatorResult r1 = InvokeCallerElevator(registry, selTeleport, req);

        ModuleSelection selFake = WorkshopDefaults.DefaultModuleSelection()
            .Set(WorkshopRoles.Elevator, "fake");
        ElevatorResult r2 = InvokeCallerElevator(registry, selFake, req);

        Check("ModuleRegistry switches elevator implementation purely via ModuleSelection without changing caller code",
            r1.ok && Near(r1.durationSeconds, 0.0) && Near(r1.y, sky.floors[10].elevation)
            && r2.ok && Near(r2.durationSeconds, 42.5) && r2.reason == "fake-ride");

        IBuildingGenerator gen = registry.Resolve<IBuildingGenerator>(WorkshopRoles.BuildingGenerator, selTeleport);
        IClock clock = registry.Resolve<IClock>(WorkshopRoles.Clock, selTeleport);
        Check("ModuleRegistry resolves default clock and building-generator roles",
            gen != null && clock != null && clock.Source == SystemClock.PcSource);

        bool unknownRoleHasName = false;
        try
        {
            var selBadRole = new ModuleSelection().Set("quantum-teleporter-role", "v1");
            registry.Resolve<IElevator>("quantum-teleporter-role", selBadRole);
        }
        catch (InvalidOperationException ex)
        {
            unknownRoleHasName = ex.Message.Contains("quantum-teleporter-role", StringComparison.Ordinal);
        }
        Check("ModuleRegistry throws exception containing role name for unknown role", unknownRoleHasName);

        bool unknownImplHasRoleName = false;
        try
        {
            ModuleSelection selBadImpl = WorkshopDefaults.DefaultModuleSelection()
                .Set(WorkshopRoles.Elevator, "nonexistent-cable-car");
            registry.Resolve<IElevator>(WorkshopRoles.Elevator, selBadImpl);
        }
        catch (InvalidOperationException ex)
        {
            unknownImplHasRoleName = ex.Message.Contains(WorkshopRoles.Elevator, StringComparison.Ordinal)
                && ex.Message.Contains("nonexistent-cable-car", StringComparison.Ordinal);
        }
        Check("ModuleRegistry throws exception containing role and impl names for unknown implementation", unknownImplHasRoleName);

        bool unselectedRoleThrows = false;
        try
        {
            var emptySelection = new ModuleSelection();
            registry.Resolve<IElevator>(WorkshopRoles.Elevator, emptySelection);
        }
        catch (InvalidOperationException ex)
        {
            unselectedRoleThrows = ex.Message.Contains(WorkshopRoles.Elevator, StringComparison.Ordinal);
        }
        Check("ModuleRegistry refuses silent default when role is missing from ModuleSelection", unselectedRoleThrows);
    }

    private static void TestTeleportElevator()
    {
        BuildingDef sky = BuildingGenerator.Generate(WorkshopDefaults.Skyscraper());
        var elevator = new TeleportElevator(sky, 2.0);
        ShaftDef elev1 = sky.core.shafts[0]; // elevator
        ShaftDef stair1 = sky.core.shafts[2]; // stair

        // 1. Valid teleport from floor 0 landing to floor 25
        ElevatorResult okRes = elevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elev1.id,
            fromFloor = 0,
            toFloor = 25,
            occupantId = "u1",
            x = elev1.landingX,
            y = sky.floors[0].elevation,
            z = elev1.landingZ
        });
        Check("TeleportElevator teleports to target floor door landing with durationSeconds = 0",
            okRes.ok
            && okRes.floorIndex == 25
            && Near(okRes.x, elev1.landingX)
            && Near(okRes.y, sky.floors[25].elevation)
            && Near(okRes.z, elev1.landingZ)
            && Near(okRes.durationSeconds, 0.0));

        // 2. Chained teleport from arrival coordinates to floor 39
        ElevatorResult chainRes = elevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elev1.id,
            fromFloor = 25,
            toFloor = 39,
            occupantId = "u1",
            x = okRes.x,
            y = okRes.y,
            z = okRes.z
        });
        Check("TeleportElevator landing point is within doorReachMeters for immediate return/next ride",
            chainRes.ok && chainRes.floorIndex == 39 && Near(chainRes.y, sky.floors[39].elevation));

        // 3. Reject unknown building
        ElevatorResult badBldg = elevator.Request(new ElevatorRequest
        {
            buildingId = "missing-tower",
            shaftId = elev1.id,
            fromFloor = 0,
            toFloor = 1,
            x = elev1.landingX,
            y = 0.0,
            z = elev1.landingZ
        });
        Check("TeleportElevator rejects non-existent building", !badBldg.ok && badBldg.reason.Length > 0, badBldg.reason);

        // 4. Reject non-existent floors (negative and >= floorCount)
        ElevatorResult badToFloor = elevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elev1.id,
            fromFloor = 0,
            toFloor = 40,
            x = elev1.landingX,
            y = 0.0,
            z = elev1.landingZ
        });
        ElevatorResult badFromFloor = elevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elev1.id,
            fromFloor = -1,
            toFloor = 1,
            x = elev1.landingX,
            y = 0.0,
            z = elev1.landingZ
        });
        Check("TeleportElevator rejects out-of-range floors",
            !badToFloor.ok && !badFromFloor.ok,
            $"{badToFloor.reason} / {badFromFloor.reason}");

        // 5. Reject stair shaft
        ElevatorResult stairRes = elevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = stair1.id,
            fromFloor = 0,
            toFloor = 1,
            x = stair1.landingX,
            y = 0.0,
            z = stair1.landingZ
        });
        Check("TeleportElevator rejects stair shaft", !stairRes.ok && stairRes.reason.Contains("stair", StringComparison.Ordinal), stairRes.reason);

        // 6. Reject out-of-reach horizontal & vertical requests
        ElevatorResult farHoriz = elevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elev1.id,
            fromFloor = 0,
            toFloor = 5,
            x = elev1.doorX + 2.5,
            y = 0.0,
            z = elev1.doorZ
        });
        ElevatorResult farVert = elevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elev1.id,
            fromFloor = 0,
            toFloor = 5,
            x = elev1.doorX,
            y = 10.0,
            z = elev1.doorZ
        });
        Check("TeleportElevator rejects requests farther than doorReachMeters",
            !farHoriz.ok && !farVert.ok,
            $"{farHoriz.reason} / {farVert.reason}");

        // 7. Custom doorReachMeters = 3.0 accepts 2.5 m distance
        var wideElevator = new TeleportElevator(sky, 3.0);
        ElevatorResult wideRes = wideElevator.Request(new ElevatorRequest
        {
            buildingId = sky.id,
            shaftId = elev1.id,
            fromFloor = 0,
            toFloor = 5,
            x = elev1.doorX + 2.5,
            y = 0.0,
            z = elev1.doorZ
        });
        Check("TeleportElevator honours configurable doorReachMeters", wideRes.ok && wideRes.floorIndex == 5);
    }

    private static void TestSystemClock()
    {
        var clock = new SystemClock();
        DateTime before = DateTime.UtcNow;
        DateTime sample = clock.UtcNow;
        DateTime after = DateTime.UtcNow;

        Check("SystemClock.UtcNow has DateTimeKind.Utc and Source == 'pc'",
            sample.Kind == DateTimeKind.Utc
            && clock.Source == "pc"
            && sample >= before.AddSeconds(-1)
            && sample <= after.AddSeconds(1),
            $"kind={sample.Kind}, source={clock.Source}");
    }

    private static void VerifyBuildingInvariants(string label, BuildingSpec spec, BuildingDef def)
    {
        bool elevationsOk = def.floors.Length == spec.floorCount;
        double sumH = 0.0;
        for (int f = 0; f < def.floors.Length; f++)
        {
            FloorDef floor = def.floors[f];
            if (floor.index != f || !Near(floor.elevation, sumH))
            {
                elevationsOk = false;
                break;
            }
            sumH += floor.height;
        }
        Check($"{label}: floor count and cumulative elevations match spec", elevationsOk && Near(def.totalHeight, sumH));

        bool allFloorsValid = true;
        string badDetail = "";
        for (int f = 0; f < def.floors.Length; f++)
        {
            if (!CheckSingleFloorGeometry(spec, def.core, def.floors[f], out string err))
            {
                allFloorsValid = false;
                badDetail = $"floor {f}: {err}";
                break;
            }
        }
        Check($"{label}: all {def.floors.Length} floors have non-overlapping in-bounds slots disjoint from core and conserving area",
            allFloorsValid, badDetail);
    }

    private static void VerifyFloorGeometry(string label, BuildingSpec spec, FloorDef floor)
    {
        CoreDef core = BuildingGenerator.Generate(new BuildingSpec
        {
            id = spec.id,
            width = spec.width,
            depth = spec.depth,
            floorCount = 1,
            groundFloorHeight = spec.groundFloorHeight,
            floorHeight = spec.floorHeight,
            slabThickness = spec.slabThickness,
            columnSpacing = spec.columnSpacing,
            core = spec.core
        }).core;
        bool ok = CheckSingleFloorGeometry(spec, core, floor, out string err);
        Check($"{label}: slot non-overlap, core disjointness, footprint bounds, area conservation", ok, err);
    }

    private static bool CheckSingleFloorGeometry(BuildingSpec spec, CoreDef core, FloorDef floor, out string error)
    {
        double slotArea = 0.0;
        SlotDef[] slots = floor.slots;
        for (int i = 0; i < slots.Length; i++)
        {
            SlotDef s = slots[i];
            if (s.width <= 0.0 || s.depth <= 0.0)
            {
                error = $"non-positive slot {s.id}";
                return false;
            }
            if (s.x < -Eps || s.z < -Eps || s.x + s.width > spec.width + Eps || s.z + s.depth > spec.depth + Eps)
            {
                error = $"slot {s.id} outside footprint";
                return false;
            }
            if (Overlap(s.x, s.z, s.width, s.depth, core.x, core.z, core.width, core.depth))
            {
                error = $"slot {s.id} overlaps core";
                return false;
            }
            for (int j = i + 1; j < slots.Length; j++)
            {
                SlotDef other = slots[j];
                if (Overlap(s.x, s.z, s.width, s.depth, other.x, other.z, other.width, other.depth))
                {
                    error = $"slot {s.id} overlaps {other.id}";
                    return false;
                }
            }
            slotArea += s.width * s.depth;
        }

        double expectedFreeArea = spec.width * spec.depth - core.width * core.depth;
        if (Math.Abs(slotArea - expectedFreeArea) > 1e-5)
        {
            error = $"slotArea={slotArea:F6} != expectedFreeArea={expectedFreeArea:F6}";
            return false;
        }

        for (int i = 0; i < floor.columns.Length; i++)
        {
            ColumnDef col = floor.columns[i];
            if (col.x > core.x + Eps && col.x < core.x + core.width - Eps
                && col.z > core.z + Eps && col.z < core.z + core.depth - Eps)
            {
                error = $"column {col.id} strictly inside core";
                return false;
            }
        }

        error = "";
        return true;
    }

    private static int CountInteriorColumns(FloorDef floor, double width, double depth)
    {
        int count = 0;
        for (int i = 0; i < floor.columns.Length; i++)
        {
            ColumnDef c = floor.columns[i];
            bool onBoundary = c.x <= Eps || c.x >= width - Eps || c.z <= Eps || c.z >= depth - Eps;
            if (!onBoundary)
            {
                count++;
            }
        }
        return count;
    }

    private static bool Overlap(double ax, double az, double aw, double ad, double bx, double bz, double bw, double bd)
    {
        return ax < bx + bw - 1e-7
            && bx < ax + aw - 1e-7
            && az < bz + bd - 1e-7
            && bz < az + ad - 1e-7;
    }

    private static bool Near(double a, double b)
    {
        return Math.Abs(a - b) < 1e-7;
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "WhatIf.sln")))
            {
                return dir;
            }
            DirectoryInfo parent = Directory.GetParent(dir);
            dir = parent != null ? parent.FullName : null;
        }
        throw new InvalidOperationException("Could not locate WhatIf.sln above " + AppContext.BaseDirectory);
    }
}
