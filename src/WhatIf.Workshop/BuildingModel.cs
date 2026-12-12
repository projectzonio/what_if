using System;

namespace WhatIf.Workshop
{
    public static class ShaftKinds
    {
        public const string Elevator = "elevator";
        public const string Stair = "stair";
    }

    public static class DoorSides
    {
        public const string South = "south";
        public const string North = "north";
        public const string West = "west";
        public const string East = "east";
    }

    public static class SlotKinds
    {
        public const string Power = "power";
        public const string Data = "data";
        public const string Rack = "rack";
    }

    /// <summary>
    /// Input specification for BuildingGenerator.
    /// Building-local coordinates in metres: footprint [0, width] (east) x [0, depth] (north), y = up from base 0.
    /// </summary>
    [Serializable]
    public sealed class BuildingSpec
    {
        public string id = "";
        public double width;
        public double depth;
        public int floorCount;
        public double groundFloorHeight;
        public double floorHeight;
        public double slabThickness;
        public double columnSpacing;
        public string[] slotKinds = Array.Empty<string>();
        public CoreSpec core;
        public FloorBandSpec[] bands = Array.Empty<FloorBandSpec>();
        public HomeFloorplan homeFloorplan;
    }

    /// <summary>
    /// Structural core rectangle [x, x + width] x [z, z + depth] in building-local metres, spanning all floors.
    /// </summary>
    [Serializable]
    public sealed class CoreSpec
    {
        public double x;
        public double z;
        public double width;
        public double depth;
        public ShaftSpec[] shafts = Array.Empty<ShaftSpec>();
    }

    /// <summary>
    /// Vertical shaft inside CoreSpec ([x, x + width] x [z, z + depth] in building-local metres).
    /// doorSide ("south", "north", "west", "east") defines which side of the shaft/core opens onto each floor;
    /// landingOffset (metres, defaults to 0.5 when &lt;= 0) sets the arrival point in front of the door outside the core.
    /// </summary>
    [Serializable]
    public sealed class ShaftSpec
    {
        public string id = "";
        public string kind = ShaftKinds.Elevator;
        public double x;
        public double z;
        public double width;
        public double depth;
        public string doorSide = DoorSides.South;
        public double landingOffset = 0.5;
    }

    /// <summary>
    /// Contiguous range of floors [fromFloor, fromFloor + floorCount) overriding floorHeight, columnSpacing, and optionally slotKinds.
    /// columnSpacing == 0 produces a column-free interior hall (columns on the building perimeter only; large free-area slots).
    /// </summary>
    [Serializable]
    public sealed class FloorBandSpec
    {
        public string id = "";
        public int fromFloor;
        public int floorCount;
        public double floorHeight;
        public double columnSpacing;
        public string[] slotKinds = Array.Empty<string>();
    }

    /// <summary>
    /// Generated bare-floor building definition ready for server authority and Unity rendering.
    /// </summary>
    [Serializable]
    public sealed class BuildingDef
    {
        public string id = "";
        public double width;
        public double depth;
        public double slabThickness;
        public double totalHeight;
        public FloorDef[] floors = Array.Empty<FloorDef>();
        public CoreDef core;
    }

    /// <summary>
    /// Resolved building core spanning floors [fromFloor, fromFloor + floorCount).
    /// </summary>
    [Serializable]
    public sealed class CoreDef
    {
        public double x;
        public double z;
        public double width;
        public double depth;
        public int fromFloor;
        public int floorCount;
        public ShaftDef[] shafts = Array.Empty<ShaftDef>();
    }

    /// <summary>
    /// Resolved vertical shaft with precomputed door threshold (doorX, doorZ) and floor landing point (landingX, landingZ).
    /// </summary>
    [Serializable]
    public sealed class ShaftDef
    {
        public string id = "";
        public string kind = "";
        public double x;
        public double z;
        public double width;
        public double depth;
        public string doorSide = DoorSides.South;
        public double doorX;
        public double doorZ;
        public double landingX;
        public double landingZ;
        public int fromFloor;
        public int floorCount;
    }

    /// <summary>
    /// Single bare floor: slab + per-floor columns + core opening + non-overlapping rectangular slots.
    /// elevation equals the sum of heights of all floors below this floor (0 on floor 0).
    /// </summary>
    [Serializable]
    public sealed class FloorDef
    {
        public int index;
        public double elevation;
        public double height;
        public double slabThickness;
        public string bandId = "";
        public ColumnDef[] columns = Array.Empty<ColumnDef>();
        public SlotDef[] slots = Array.Empty<SlotDef>();
        public HomeFloorplan homeFloorplan;
    }

    /// <summary>
    /// Structural column on a floor at building-local (x, z).
    /// </summary>
    [Serializable]
    public sealed class ColumnDef
    {
        public string id = "";
        public double x;
        public double z;
        public double size;
        public bool isPerimeter;
    }

    /// <summary>
    /// Rectangular system slot [x, x + width] x [z, z + depth] on a floor outside the core.
    /// </summary>
    [Serializable]
    public sealed class SlotDef
    {
        public string id = "";
        public double x;
        public double z;
        public double width;
        public double depth;
        public string[] allowedKinds = Array.Empty<string>();
    }
}
