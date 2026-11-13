using System;
using System.Diagnostics;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using GenResult = NightRacer.WorldGen.GenResult;
using Prof = NightRacer.WorldGen.Prof;
using Generator = NightRacer.WorldGen.Generator;
using ScatterModel = NightRacer.WorldGen.ScatterModel;
using TerrainModel = NightRacer.WorldGen.TerrainModel;
using V2 = NightRacer.WorldGen.V2;
using WorldRules = NightRacer.WorldGen.WorldRules;
using WorldSpec = NightRacer.WorldGen.WorldSpec;

namespace WhatIf.Planet.WorldGen
{
    /// <summary>
    /// RG-167 adapter v2: one WorldGen world (terrain + roads) per level-10 region, generated in the region chart (what-if-planet-tile-curvature.md section 6).
    /// Chart = RegionPlane: gnomonic projection onto the tangent plane at the region centre, x along E, z along N (metres); a great circle is a straight line,
    /// so the region's four sides are straight lines and the region is a convex quadrilateral. Base height B(x, z) = PlanetNoise.Height at
    /// normalize(R C + x E + z N) * R, evaluated directly (no grid); Generator.Run(spec, Synthetic rules, B) routes and profiles the roads on B + WorldGen
    /// detail. Content outside the region polygon is cut by the region-border taper of SectorBuild (polygon domain = later, row e5). Not thread safe
    /// (the base provider keeps a noise corner cache and a one-entry memo).
    /// </summary>
    public sealed class RegionWorld
    {
        /// <summary>Width of the region-border taper band (m, chart distance to the nearest region side). Smoothstep inside the band.</summary>
        public const double TaperM = 32.0;
        /// <summary>Lattice intervals per region side (32 sectors x 64).</summary>
        public const int Span = SectorId.PerRegionSide * QuadSector.Sub;

        public readonly RegionId Id;
        public readonly ulong WorldSeed, RegionSeed;
        public readonly Vec3 C, E, N;                      // chart: region centre direction, east, north (RegionPlane)
        public readonly int I0, J0;                        // face lattice index of the region's low corner
        public readonly double[] CornerX = new double[4], CornerZ = new double[4];   // region corners in the chart: (I0,J0), (I0+S,J0), (I0+S,J0+S), (I0,J0+S)
        readonly double[] nx = new double[4], nz = new double[4], nc = new double[4];  // the four sides: unit normal (inward) and offset
        public readonly WorldSpec Spec;
        public GenResult Gen { get; private set; }
        public TerrainModel Model => Gen == null ? null : Gen.Terrain;
        public double GenerateSeconds { get; private set; }
        readonly PlanetNoise.HeightSampler baseSampler;
        readonly PlanetSurface surface;                    // RG-169: the surface base (null = the synthetic PlanetNoise base of RG-167)
        double memoX = double.NaN, memoZ = double.NaN, memoB;

        /// <summary>RG-169: true when the base is the planet surface (RegionWorld.BuildSurface), false for the synthetic PlanetNoise base.</summary>
        public bool SurfaceBase => surface != null;
        /// <summary>RG-169: true when every sample of a coarse 17 x 17 lattice probe is Ocean/Sea: no WorldGen world was generated (Gen and Model are null); sectors are the surface heights only.</summary>
        public bool IsOcean { get; private set; }

        RegionWorld(RegionId id, ulong worldSeed, PlanetSurface surf = null)
        {
            surface = surf;
            if (id.Level != SectorId.RegionLevel) throw new ArgumentException("region level must be " + SectorId.RegionLevel);
            Id = id; WorldSeed = worldSeed; RegionSeed = SectorPlanetInput.RegionSeedOf(id, worldSeed);
            var plane = new RegionPlane(id); C = plane.C; E = plane.E; N = plane.N;
            I0 = id.Col * Span; J0 = id.Row * Span;
            int[] ci = { 0, Span, Span, 0 }, cj = { 0, 0, Span, Span };
            double ext = 0;
            for (int k = 0; k < 4; k++)
            {
                ToChart(Lattice.Direction(id.Face, I0 + ci[k], J0 + cj[k]), out CornerX[k], out CornerZ[k]);
                ext = Math.Max(ext, Math.Max(Math.Abs(CornerX[k]), Math.Abs(CornerZ[k])));
            }
            double area2 = 0; for (int k = 0; k < 4; k++) { int m = (k + 1) & 3; area2 += CornerX[k] * CornerZ[m] - CornerX[m] * CornerZ[k]; }
            double sgn = area2 > 0 ? 1 : -1;   // counter-clockwise polygon: the inward normal is the left normal
            for (int k = 0; k < 4; k++)
            {
                int m = (k + 1) & 3; double ex = CornerX[m] - CornerX[k], ez = CornerZ[m] - CornerZ[k], l = Math.Sqrt(ex * ex + ez * ez);
                nx[k] = -ez / l * sgn; nz[k] = ex / l * sgn; nc[k] = nx[k] * CornerX[k] + nz[k] * CornerZ[k];
            }
            Spec = SectorAdapter.Spec(RegionSeed);
            Spec.SizeKm = Math.Ceiling(2 * ext / 100.0) / 10.0;           // the square [-Half, Half]^2 covers the polygon, 100 m steps
            double s = Spec.Half / 5000.0;                                 // the default motorway runs edge to edge of a 10 km square: keep that for any size
            Spec.MotorwayEntry = new V2(Spec.MotorwayEntry.X * s, Spec.MotorwayEntry.Z * s);
            Spec.MotorwayExit = new V2(Spec.MotorwayExit.X * s, Spec.MotorwayExit.Z * s);
            baseSampler = new PlanetNoise.HeightSampler(worldSeed);
        }

        /// <summary>Builds the chart, the spec and the WorldGen world (Generator.Run with the planet base) of a level-10 region.</summary>
        public static RegionWorld Build(RegionId id, ulong worldSeed)
        {
            var w = new RegionWorld(id, worldSeed);
            var sw = Stopwatch.StartNew();
            w.Gen = Generator.Run(w.Spec, WorldRules.Synthetic(), w.Base);
            w.GenerateSeconds = sw.Elapsed.TotalSeconds;
            return w;
        }

        /// <summary>
        /// RG-169 v3: the world of a region on the planet surface (RG-168): base = PlanetSurface.Height at the chart point's direction, water mask = surface kind Ocean/Sea/Lake
        /// (Beach is land), no WorldGen world for a region whose 17 x 17 probe is all Ocean/Sea (IsOcean). surf = this thread's PlanetSurface of worldSeed (null: a new one).
        /// </summary>
        public static RegionWorld BuildSurface(RegionId id, ulong worldSeed, PlanetSurface surf = null)
        {
            var w = new RegionWorld(id, worldSeed, surf ?? new PlanetSurface(worldSeed));
            var sw = Stopwatch.StartNew();
            using (new Prof.Scope("Surface.ProbeOcean")) w.IsOcean = w.ProbeOcean();
            if (!w.IsOcean)
            {
                // the generator may find no motorway alignment around a moved city: try the next dry site (up to 4), then the region has no world
                for (int attempt = 0; attempt < 4 && w.Gen == null; attempt++)
                {
                    bool picked; using (new Prof.Scope("Surface.PickCity")) picked = w.PickCity(attempt);
                    if (!picked) break;
                    try { using (new Prof.Scope("Generator.Run")) w.Gen = Generator.Run(w.Spec, WorldRules.Synthetic(), w.Base, w.IsWater); } catch (InvalidOperationException) { w.Gen = null; }
                }
                // RG-176: a coast without room for a city gets a village-only world (no motorway, smaller site): a few villages and the roads between them
                if (w.Gen == null)
                {
                    w.Spec.Motorway = false; w.Spec.CityRadiusM = VillageOnlyRadiusM;
                    for (int attempt = 0; attempt < 2 && w.Gen == null; attempt++)
                    {
                        bool picked; using (new Prof.Scope("Surface.PickCity")) picked = w.PickCity(attempt);
                        if (!picked) break;
                        try { using (new Prof.Scope("Generator.Run")) w.Gen = Generator.Run(w.Spec, WorldRules.Synthetic(), w.Base, w.IsWater); } catch (InvalidOperationException) { w.Gen = null; }
                    }
                    w.VillageOnly = w.Gen != null;
                }
                if (w.Gen == null) w.NoSite = true;
            }
            w.GenerateSeconds = sw.Elapsed.TotalSeconds;
            return w;
        }

        /// <summary>True when the region has land but no site for the city that gives a world (9 dry points around it, 200 m clear of the region border, WorldGen finds a motorway): no WorldGen world, the sector is the surface heights only.</summary>
        public bool NoSite { get; private set; }

        /// <summary>RG-176: radius (m) of the village-sized first settlement of the fallback world.</summary>
        public const double VillageOnlyRadiusM = 450;
        /// <summary>RG-176: true when the world is the village-only fallback (Spec.Motorway false): no city, no motorway.</summary>
        public bool VillageOnly { get; private set; }

        /// <summary>Moves Spec.City to the nearest dry site on a spiral around the region centre (400 m rings); false when there is none.</summary>
        bool PickCity(int skip)
        {
            double rc = Spec.CityRadiusM;
            bool Ok(double x, double z)
            {
                if (BorderDist(x, z) < rc + 200 || IsWater(x, z)) return false;
                for (int k = 0; k < 8; k++) { double a = k * Math.PI / 4; if (IsWater(x + 0.55 * rc * Math.Cos(a), z + 0.55 * rc * Math.Sin(a))) return false; }
                return true;
            }
            if (skip == 0 && Ok(0, 0)) return true;
            int seen = skip == 0 ? 0 : 1;
            for (double rho = 400; rho <= 0.7 * Spec.Half; rho += 400)
            {
                int n = Math.Max(8, (int)(2 * Math.PI * rho / 400));
                for (int k = 0; k < n; k++)
                {
                    double a = 2 * Math.PI * k / n, x = rho * Math.Cos(a), z = rho * Math.Sin(a);
                    if (Ok(x, z)) { if (seen++ < skip) continue; Spec.City = new V2(x, z); return true; }
                }
            }
            return false;
        }

        bool ProbeOcean()
        {
            const int n = 16; int step = Span / n;
            for (int b = 0; b <= n; b++)
                for (int a = 0; a <= n; a++)
                {
                    var k = surface.Kind(Lattice.Direction(Id.Face, I0 + a * step, J0 + b * step));
                    if (k != SurfaceKind.Ocean && k != SurfaceKind.Sea) return false;
                }
            return true;
        }

        /// <summary>Surface water at the chart point: Ocean, Sea or Lake (Beach counts as land). Only for a surface-base world.</summary>
        public bool IsWater(double x, double z)
        {
            var k = surface.Kind(ToDir(x, z));
            return k == SurfaceKind.Ocean || k == SurfaceKind.Sea || k == SurfaceKind.Lake;
        }

        /// <summary>
        /// RG-169 rework: the one ScatterModel of a surface-base world (Gen must exist): density = the planet Forest (multiplies the WorldGen mask), water mask = IsWater,
        /// tree line and water line open (the 120 m / -3 m constants are NightRacer-tile heights; on the surface base the Forest field carries the tree line).
        /// </summary>
        public ScatterModel Scatter() => new ScatterModel(Spec, Gen) { DensityFactor = (x, z) => SurfaceAt(x, z).Forest, IsWater = IsWater, TreeLine = double.PositiveInfinity, WaterLine = double.NegativeInfinity };

        /// <summary>Surface sample (kind, forest, ...) at the chart point of a surface-base world.</summary>
        public SurfaceSample SurfaceAt(double x, double z) => surface.Sample(ToDir(x, z));

        [ThreadStatic] static PlanetSurface tsSurface;
        /// <summary>This thread's PlanetSurface of the seed (constructor 10-40 ms once per thread and seed; the surface keeps caches and is not thread safe).</summary>
        public static PlanetSurface ThreadSurface(ulong seed)
        {
            var s = tsSurface;
            if (s == null || s.Seed != seed) tsSurface = s = new PlanetSurface(seed);
            return s;
        }

        /// <summary>Chart, polygon and spec of a region without generating its world (Gen and Model stay null): for geometry-only checks.</summary>
        public static RegionWorld Chart(RegionId id) => new RegionWorld(id, 0);

        /// <summary>Gnomonic chart point of a unit direction (the same expression as RegionPlane.ToLocal, without the array).</summary>
        public void ToChart(Vec3 dir, out double x, out double z)
        {
            double k = CubeSphere.Radius / Vec3.Dot(dir, C);
            x = Vec3.Dot(dir, E) * k; z = Vec3.Dot(dir, N) * k;
        }

        /// <summary>Unit direction of a chart point (inverse gnomonic).</summary>
        public Vec3 ToDir(double x, double z) => (C * CubeSphere.Radius + E * x + N * z).Normalized();

        /// <summary>
        /// Position of the chart point (x, z) at height h, relative to the chart origin R C: (normalize(R C + x E + z N) (R + h)) - R C, written so that no
        /// term is of size R (the scale minus 1 comes from rho^2 / (R + L)); used for metric checks at the 1e-12 level.
        /// </summary>
        public Vec3 Offset(double x, double z, double h)
        {
            double r = CubeSphere.Radius, rho2 = x * x + z * z, l = Math.Sqrt(r * r + rho2), s = (r + h) / l;
            double sm1 = (h - rho2 / (r + l)) / l;   // s - 1 = (R + h - L) / L, R - L = -rho^2 / (R + L)
            return C * (r * sm1) + E * (x * s) + N * (z * s);
        }

        /// <summary>Base height B(x, z): PlanetNoise.Height at the chart point's direction on the sphere (exact, no grid). One-entry memo, so the sector build
        /// and the TerrainModel's base call for the same point evaluate the noise once.</summary>
        public double Base(double x, double z)
        {
            if (x.Equals(memoX) && z.Equals(memoZ)) return memoB;
            memoX = x; memoZ = z; memoB = surface != null ? surface.Height(ToDir(x, z)) : baseSampler.Sample(ToDir(x, z) * CubeSphere.Radius);
            return memoB;
        }

        /// <summary>Chart distance to the nearest region side (positive inside the polygon).</summary>
        public double BorderDist(double x, double z)
        {
            double d = double.MaxValue;
            for (int k = 0; k < 4; k++) d = Math.Min(d, nx[k] * x + nz[k] * z - nc[k]);
            return d;
        }

        /// <summary>Taper weight at a border distance: 0 on the border, smoothstep to 1 at TaperM.</summary>
        public static double Taper(double dist) { double s = Math.Max(0, Math.Min(1.0, dist / TaperM)); return s * s * (3 - 2 * s); }

        /// <summary>True when the face lattice point lies on this region's border (exact integer test; the taper is 0 there).</summary>
        public bool OnBorder(int i, int j) => i == I0 || i == I0 + Span || j == J0 || j == J0 + Span;

        /// <summary>Chart area of the region polygon (m2) and of the part inside the taper band (polygon minus its inward offset by TaperM).</summary>
        public void BandArea(out double area, out double band)
        {
            area = PolyArea(CornerX, CornerZ);
            var ix = new double[4]; var iz = new double[4];
            for (int k = 0; k < 4; k++)
            {
                int p = (k + 3) & 3;   // corner k lies on side p (k-1 -> k) and side k (k -> k+1); intersect both offset lines
                double c1 = nc[p] + TaperM, c2 = nc[k] + TaperM, det = nx[p] * nz[k] - nz[p] * nx[k];
                ix[k] = (c1 * nz[k] - nz[p] * c2) / det; iz[k] = (nx[p] * c2 - c1 * nx[k]) / det;
            }
            band = area - PolyArea(ix, iz);
        }

        static double PolyArea(double[] x, double[] z)
        {
            double a = 0; for (int k = 0; k < 4; k++) { int m = (k + 1) & 3; a += x[k] * z[m] - x[m] * z[k]; }
            return Math.Abs(a) * 0.5;
        }
    }

    /// <summary>
    /// RG-167 sector build v2: a level-15 sector sampled from its region's world. Per lattice vertex d: chart point (x, z) in the REGION chart,
    /// h = planet base(d) + taperRegion(border distance) * (T(x, z) - B(x, z)) with T = the region world's carved Height; vertex = d (R + h). Inside a region
    /// every sector asks the same chart point for a shared vertex, so the heights agree bit for bit and roads cross sector borders; only the region border
    /// tapers (to the pure planet base, bit-identical with the neighbour region). Output in AdaptedSector (X, Z = region chart; EdgeDistM = region border
    /// distance). v1 (SectorAdapter, per-sector chart) is unchanged.
    /// </summary>
    public static class SectorBuild
    {
        /// <summary>Fills o for sector sec of region world w (sec must lie in w's region). Single thread; one batch Height query per sector (RG-170: candidate-set reuse + exact pruning, bit-identical to the RG-167 per-point query).</summary>
        public static void Build(RegionWorld w, QuadSector sec, AdaptedSector o)
        {
            if (!sec.Id.Region.Equals(w.Id)) throw new ArgumentException(sec.Id + " is not in region " + w.Id);
            int face = sec.Id.Face, i0 = sec.Id.Col * QuadSector.Sub, j0 = sec.Id.Row * QuadSector.Sub;
            double r = CubeSphere.Radius;
            const int V = AdaptedSector.Verts;
            var u = new double[V]; var v = new double[V];
            for (int k = 0; k < V; k++) { u[k] = Lattice.Coord(i0 + k); v[k] = Lattice.Coord(j0 + k); }
            var model = w.Model;   // null in an ocean region (RG-169): the sector is the surface heights only
            bool sb = w.SurfaceBase;
            var sampler = sb ? null : new PlanetNoise.HeightSampler(w.WorldSeed);
            var surf = sb ? RegionWorld.ThreadSurface(w.WorldSeed) : null;
            var sc = _scratch ?? (_scratch = new double[4][]);
            for (int q = 0; q < 4; q++) if (sc[q] == null) sc[q] = new double[V * V];
            double[] hx = sc[0], hz = sc[1], hh = sc[2], bh = sc[3];
            int m = 0;
            // pass 1: lattice direction, planet base, chart point, taper; the points that carry a contribution go to one batch Height query (RG-170: bit-identical to Height per point)
            for (int j = 0, n = 0; j < V; j++)
                for (int i = 0; i < V; i++, n++)
                {
                    int I = i0 + i, J = j0 + j;
                    Vec3 d = Lattice.OnEdge(I, J) ? Lattice.Direction(face, I, J) : Lattice.Compose(face, u[i], v[j]);   // exactly as QuadSector.Build
                    double pb = sb ? surf.Height(d) : sampler.Sample(d * r);
                    double x, z; w.ToChart(d, out x, out z);
                    bool rim = w.OnBorder(I, J);
                    double dist = rim ? 0 : w.BorderDist(x, z), t = rim ? 0 : RegionWorld.Taper(dist);
                    o.X[n] = x; o.Z[n] = z; o.PlanetBase[n] = pb; o.Taper[n] = t; o.EdgeDistM[n] = dist; o.World[n] = d;   // World[n] = d until pass 2
                    if (t != 0 && model != null)
                    {
                        // v3 (RG-169, RG-170 decision B): the base of the carve IS the base evaluated here (pb, once per point), passed to the batch query; v2.1 keeps the hook (Base first: the memo)
                        if (sb) { o.Contribution[n] = -pb; bh[m] = pb; } else o.Contribution[n] = -w.Base(x, z);
                        hx[m] = x; hz[m] = z; m++;
                    }
                    else o.Contribution[n] = 0;
                }
            if (model != null) model.HeightBatch(hx, hz, m, hh, sb ? bh : null);
            m = 0;
            for (int n = 0; n < V * V; n++)
            {
                double t = o.Taper[n], pb = o.PlanetBase[n], c = o.Contribution[n];
                if (t != 0 && model != null) { c = c + hh[m++]; o.Contribution[n] = c; }
                double h = t == 0 ? pb : pb + t * c;                           // taper 0 -> the pure planet base, bit for bit
                Vec3 p = o.World[n] * (r + h), rel = p - sec.Centre;
                o.World[n] = p;
                o.Lx[n] = (float)Vec3.Dot(rel, sec.East); o.Ly[n] = (float)Vec3.Dot(rel, sec.Up); o.Lz[n] = (float)Vec3.Dot(rel, sec.North);
            }
        }

        [ThreadStatic] static double[][] _scratch;

        /// <summary>
        /// Index buffer of the 64 x 64 lattice quads, 2 triangles each (24 576 indices), each quad split along its shorter diagonal in world space (at a cube
        /// vertex 4.50 m instead of 7.80 m). Winding counter-clockwise about the sector Up seen from above (i east, j north in a right-handed frame); a
        /// left-handed (Unity) emitter swaps two indices. Returns the number of quads split along (i, j) - (i + 1, j + 1).
        /// </summary>
        public static int Triangles(AdaptedSector s, int[] idx)
        {
            const int V = AdaptedSector.Verts; int m = 0, main = 0;
            for (int j = 0; j < V - 1; j++)
                for (int i = 0; i < V - 1; i++)
                {
                    int a = AdaptedSector.Idx(i, j), b = AdaptedSector.Idx(i + 1, j), c = AdaptedSector.Idx(i + 1, j + 1), d = AdaptedSector.Idx(i, j + 1);
                    if ((s.World[c] - s.World[a]).Length <= (s.World[d] - s.World[b]).Length)
                    { idx[m++] = a; idx[m++] = b; idx[m++] = c; idx[m++] = a; idx[m++] = c; idx[m++] = d; main++; }
                    else
                    { idx[m++] = a; idx[m++] = b; idx[m++] = d; idx[m++] = b; idx[m++] = c; idx[m++] = d; }
                }
            return main;
        }
    }
}
