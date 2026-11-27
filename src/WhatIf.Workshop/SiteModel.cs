using System;

namespace WhatIf.Workshop
{
    /// <summary>
    /// Open catalog of v0 plot kinds on a Workshop site. Custom kinds remain valid strings.
    /// </summary>
    public static class PlotKinds
    {
        public const string Building = "building";
        public const string Substation = "substation";
        public const string GeneratorYard = "generator-yard";
        public const string Street = "street";
        public const string Empty = "empty";
        public const string Range300 = "range-300";
    }

    /// <summary>
    /// Workshop site in a local horizontal plane (metres: x = east, z = north, y = up).
    /// Public camelCase fields + [Serializable] allow direct use with both Unity JsonUtility and System.Text.Json (IncludeFields).
    /// </summary>
    [Serializable]
    public sealed class SiteDef
    {
        public string id = "";
        public string name = "";
        public PlotDef[] plots = Array.Empty<PlotDef>();
    }

    /// <summary>
    /// Rectangular parcel in site-local coordinates [x, x + width] x [z, z + depth] (metres), rotated by rotationDeg.
    /// When kind == "building", buildingId identifies the BuildingDef placed on this plot.
    /// </summary>
    [Serializable]
    public sealed class PlotDef
    {
        public string id = "";
        public string kind = PlotKinds.Empty;
        public double x;
        public double z;
        public double width;
        public double depth;
        public double rotationDeg;
        public string buildingId = "";
    }
}
