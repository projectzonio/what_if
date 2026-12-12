using System;

namespace WhatIf.Workshop
{
    /// <summary>Versioned, visual geometry exported from the Home Sim floorplan editor.</summary>
    [Serializable]
    public sealed class HomeFloorplan
    {
        public int version;
        public HomeFloorplanBox[] boxes = Array.Empty<HomeFloorplanBox>();
    }

    [Serializable]
    public sealed class HomeFloorplanBox
    {
        public string id = "";
        public string kind = "";
        public string label = "";
        public double x;
        public double z;
        public double bottom;
        public double width;
        public double depth;
        public double height;
        public double rotation;
    }
}
