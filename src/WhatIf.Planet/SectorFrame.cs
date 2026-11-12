using System;

namespace WhatIf.Planet
{
    /// <summary>Sector address: (region, ix, iz) in 256 m steps from the region centre in the region's tangent plane. The grid is for naming only.</summary>
    public readonly struct SectorId : IEquatable<SectorId>
    {
        public readonly RegionId Region; public readonly int Ix, Iz;
        public SectorId(RegionId region, int ix, int iz) { Region = region; Ix = ix; Iz = iz; }
        public bool Equals(SectorId o) => Region.Equals(o.Region) && Ix == o.Ix && Iz == o.Iz;
        public override bool Equals(object obj) => obj is SectorId o && Equals(o);
        public override int GetHashCode() => Region.GetHashCode() * 7919 + Ix * 104729 + Iz;
        public override string ToString() => $"{Region}/{Ix},{Iz}";
    }

    /// <summary>
    /// Tangent frame of one 256 m sector, taken from the sector's OWN centre (WI-ADR-001 row 3): origin = centre on the sphere, up = radial, east = face u axis
    /// projected into the tangent plane, north = up x east. Local (x, z) metres are a point of that tangent plane; the world position drops it onto the sphere
    /// along the radial and adds the height above the sphere. No neighbouring region is needed to load a sector.
    /// </summary>
    public sealed class SectorFrame
    {
        public const double Size = 256.0, Spacing = 4.0;
        public const int Verts = 65;
        public readonly Vec3 Centre, Up, East, North;

        // East = eastHint projected into the tangent plane at the centre, North = up x east. For a sector id the hint is its region's anchor east,
        // so every sector of a region has its grid axes (a sector's own frame) without needing any neighbouring region.
        SectorFrame(Vec3 eastHint, Vec3 centreDir)
        {
            Up = centreDir.Normalized(); Centre = Up * CubeSphere.Radius;
            East = (eastHint - Up * Vec3.Dot(eastHint, Up)).Normalized(); North = Vec3.Cross(Up, East);
        }

        /// <summary>East axis of a region's anchor frame (face u axis projected at the region centre): the orientation of the region's sector grid.</summary>
        public static Vec3 RegionEast(RegionId r)
        {
            Vec3 e, n; CubeSphere.TangentAxes(r.Face, CubeSphere.RegionCentre(r), out e, out n); return e;
        }

        /// <summary>Frame of a sector given by id. Centre = radial drop of (region centre plane point + (ix,iz)*256 m) onto the sphere.</summary>
        public static SectorFrame Create(SectorId id)
        {
            Vec3 c = CubeSphere.RegionCentre(id.Region), e, n;
            CubeSphere.TangentAxes(id.Region.Face, c, out e, out n);
            Vec3 s = c * CubeSphere.Radius + e * (id.Ix * Size) + n * (id.Iz * Size);
            return new SectorFrame(e, s.Normalized());
        }

        /// <summary>Frame at an arbitrary centre direction with a given east hint (used for aligned diagnostics).</summary>
        public static SectorFrame FromCentre(Vec3 eastHint, Vec3 centreDir) => new SectorFrame(eastHint, centreDir);

        /// <summary>Sector whose centre is nearest to a direction, by gnomonic projection into its region's tangent plane.</summary>
        public static SectorId SectorAt(Vec3 dir, int level)
        {
            RegionId r = CubeSphere.RegionOf(dir, level);
            Vec3 c = CubeSphere.RegionCentre(r), e, n;
            CubeSphere.TangentAxes(r.Face, c, out e, out n);
            double k = CubeSphere.Radius / Vec3.Dot(dir.Normalized(), c);
            return new SectorId(r, (int)Math.Round(Vec3.Dot(dir.Normalized(), e) * k / Size), (int)Math.Round(Vec3.Dot(dir.Normalized(), n) * k / Size));
        }

        /// <summary>Unit direction of local (x, z): the planar point Centre + x East + z North dropped along the radial.</summary>
        public Vec3 Direction(double x, double z) => (Centre + East * x + North * z).Normalized();

        /// <summary>World position (planet-fixed double metres) of local (x, z) at height h above the sphere.</summary>
        public Vec3 World(double x, double z, double h) => Direction(x, z) * (CubeSphere.Radius + h);

        /// <summary>
        /// Builds the 65 x 65 vertex grid (4 m) of this sector: height from PlanetNoise at the world position, then the vertex position relative to the
        /// sector centre in the sector frame (float, tile-relative: what a GPU mesh would take). Arrays have Verts*Verts entries, row-major (iz, ix).
        /// </summary>
        public void Build(ulong seed, float[] lx, float[] ly, float[] lz)
        {
            double r = CubeSphere.Radius, half = Size * 0.5;
            Vec3 c = Centre;
            var sampler = new PlanetNoise.HeightSampler(seed);
            int i = 0;
            for (int iz = 0; iz < Verts; iz++)
            {
                double z = -half + iz * Spacing;
                for (int ix = 0; ix < Verts; ix++, i++)
                {
                    double x = -half + ix * Spacing;
                    Vec3 d = (c + East * x + North * z).Normalized();
                    double h = sampler.Sample(d * r);
                    Vec3 rel = d * (r + h) - c;
                    lx[i] = (float)Vec3.Dot(rel, East); ly[i] = (float)Vec3.Dot(rel, Up); lz[i] = (float)Vec3.Dot(rel, North);
                }
            }
        }
    }
}
