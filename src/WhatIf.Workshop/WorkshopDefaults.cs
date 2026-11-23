using System;

namespace WhatIf.Workshop
{
    /// <summary>
    /// Default v0 Workshop sample specifications and module wiring.
    /// All dimensional values in Skyscraper() and CityBlock() are proposals (unmeasured) from WI-013.
    /// </summary>
    public static class WorkshopDefaults
    {
        public const string SkyscraperId = "skyscraper-v0";
        public const string CityBlockId = "workshop-city-block-v0";

        public const string PcClockImpl = "pc";
        public const string TeleportElevatorImpl = "teleport";
        public const string GridBuildingGeneratorImpl = "grid-v0";

        /// <summary>
        /// Sample skyscraper spec (proposal, unmeasured): 40 x 30 m, 40 floors, ground floor 5.0 m, typical floor 3.6 m,
        /// slab 0.3 m, column spacing 8.0 m, central core (12 x 8 m) with 2 elevators and 1 stair.
        /// </summary>
        public static BuildingSpec Skyscraper()
        {
            return new BuildingSpec
            {
                id = SkyscraperId,
                width = 40.0,
                depth = 30.0,
                floorCount = 40,
                groundFloorHeight = 5.0,
                floorHeight = 3.6,
                slabThickness = 0.3,
                columnSpacing = 8.0,
                slotKinds = new[] { SlotKinds.Power, SlotKinds.Data, SlotKinds.Rack },
                core = new CoreSpec
                {
                    x = 14.0,
                    z = 11.0,
                    width = 12.0,
                    depth = 8.0,
                    shafts = new[]
                    {
                        new ShaftSpec
                        {
                            id = "elev-1",
                            kind = ShaftKinds.Elevator,
                            x = 14.0,
                            z = 11.0,
                            width = 4.0,
                            depth = 4.0,
                            doorSide = DoorSides.South,
                            landingOffset = 0.5
                        },
                        new ShaftSpec
                        {
                            id = "elev-2",
                            kind = ShaftKinds.Elevator,
                            x = 22.0,
                            z = 11.0,
                            width = 4.0,
                            depth = 4.0,
                            doorSide = DoorSides.South,
                            landingOffset = 0.5
                        },
                        new ShaftSpec
                        {
                            id = "stair-1",
                            kind = ShaftKinds.Stair,
                            x = 14.0,
                            z = 15.0,
                            width = 12.0,
                            depth = 4.0,
                            doorSide = DoorSides.North,
                            landingOffset = 0.5
                        }
                    }
                },
                bands = Array.Empty<FloorBandSpec>()
            };
        }

        /// <summary>
        /// Sample urban block (proposal, unmeasured): skyscraper plot, substation, generator yard, and south street.
        /// </summary>
        public static SiteDef CityBlock()
        {
            return new SiteDef
            {
                id = CityBlockId,
                name = "Workshop City Block (v0)",
                plots = new[]
                {
                    new PlotDef
                    {
                        id = "plot-skyscraper",
                        kind = PlotKinds.Building,
                        x = 0.0,
                        z = 20.0,
                        width = 60.0,
                        depth = 50.0,
                        rotationDeg = 0.0,
                        buildingId = SkyscraperId
                    },
                    new PlotDef
                    {
                        id = "plot-substation",
                        kind = PlotKinds.Substation,
                        x = 60.0,
                        z = 20.0,
                        width = 30.0,
                        depth = 25.0,
                        rotationDeg = 0.0,
                        buildingId = ""
                    },
                    new PlotDef
                    {
                        id = "plot-generator-yard",
                        kind = PlotKinds.GeneratorYard,
                        x = 60.0,
                        z = 45.0,
                        width = 30.0,
                        depth = 25.0,
                        rotationDeg = 0.0,
                        buildingId = ""
                    },
                    new PlotDef
                    {
                        id = "plot-street-south",
                        kind = PlotKinds.Street,
                        x = 0.0,
                        z = 0.0,
                        width = 90.0,
                        depth = 20.0,
                        rotationDeg = 0.0,
                        buildingId = ""
                    }
                }
            };
        }

        public static ModuleSelection DefaultModuleSelection()
        {
            return new ModuleSelection()
                .Set(WorkshopRoles.Clock, PcClockImpl)
                .Set(WorkshopRoles.Elevator, TeleportElevatorImpl)
                .Set(WorkshopRoles.BuildingGenerator, GridBuildingGeneratorImpl);
        }

        public static ModuleRegistry CreateRegistry(ModuleContext defaultContext = null)
        {
            var registry = new ModuleRegistry(defaultContext);
            registry.Register<IClock>(
                new ModuleManifest
                {
                    id = "workshop.clock.pc",
                    role = WorkshopRoles.Clock,
                    implementation = PcClockImpl,
                    version = "0.1.0",
                    provides = new[] { WorkshopRoles.Clock },
                    requires = Array.Empty<string>()
                },
                _ => new SystemClock());

            registry.Register<IElevator>(
                new ModuleManifest
                {
                    id = "workshop.elevator.teleport",
                    role = WorkshopRoles.Elevator,
                    implementation = TeleportElevatorImpl,
                    version = "0.1.0",
                    provides = new[] { WorkshopRoles.Elevator },
                    requires = Array.Empty<string>()
                },
                ctx => new TeleportElevator(ctx.Buildings, ctx.DoorReachMeters));

            registry.Register<IBuildingGenerator>(
                new ModuleManifest
                {
                    id = "workshop.building-generator.grid-v0",
                    role = WorkshopRoles.BuildingGenerator,
                    implementation = GridBuildingGeneratorImpl,
                    version = "0.1.0",
                    provides = new[] { WorkshopRoles.BuildingGenerator },
                    requires = Array.Empty<string>()
                },
                _ => new BuildingGenerator());

            return registry;
        }
    }
}
