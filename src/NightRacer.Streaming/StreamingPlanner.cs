using System;
using System.Collections.Generic;

namespace NightRacer.Streaming
{
    public sealed class StreamingSettings
    {
        // Visual wish: a sector whose content is nearer than LoadRadius (to the car or to the look-ahead point) is queued. It is dropped again only beyond
        // UnloadRadius: the gap is the hysteresis that prevents load/unload thrashing at a boundary.
        public float LoadRadius = 600f, UnloadRadius = 760f;
        // Collision continuity: sectors with content nearer than CollisionRadius to the CAR, plus the 3 x 3 cells around the car's cell, are critical:
        // loaded first, never evicted, never unloaded, allowed to exceed the memory budget (a hole in the road is worse than a budget miss).
        public float CollisionRadius = 150f;
        public float LookAheadSeconds = 3f;
        public long BudgetBytes = long.MaxValue;
        // visual LOD: level 0 below LodDistances[0], level 1 below LodDistances[1], ... a level changes only when the distance is LodHysteresis beyond the edge
        public float[] LodDistances = { 250f, 500f };
        public float LodHysteresis = 40f;

        public void Validate()
        {
            if (!(LoadRadius > 0f)) throw new ArgumentException("LoadRadius must be positive");
            if (UnloadRadius < LoadRadius) throw new ArgumentException("UnloadRadius must not be smaller than LoadRadius");
            if (CollisionRadius < 0f || CollisionRadius > LoadRadius) throw new ArgumentException("CollisionRadius must be within 0..LoadRadius");
            if (LodHysteresis < 0f) throw new ArgumentException("LodHysteresis must not be negative");
            for (int i = 1; i < LodDistances.Length; i++) if (LodDistances[i] <= LodDistances[i - 1]) throw new ArgumentException("LodDistances must increase");
        }
    }

    public enum SectorState { Unloaded = 0, Queued = 1, Loading = 2, Loaded = 3 }

    public struct LodChange
    {
        public SectorId Id; public int Lod;
    }

    // Deterministic, engine-neutral streaming decisions. The caller (Unity layer) does the work and reports back:
    //   Update(x, z, vx, vz)      -> recompute wanted / critical sets, queue loads, decide unloads and LOD changes
    //   TryDequeueLoad(out id)    -> the next sector to build (critical first, then nearest, then SectorId); state Loading; false when nothing fits the budget
    //   MarkLoaded(id)            -> the builder finished the sector
    //   TakeUnloads(list)         -> sectors to destroy NOW (the planner has already forgotten them); TakeLodChanges(list) likewise
    //   SetPinned(ids)            -> sectors that must stay (e.g. a wheel touches their collider)
    public sealed class StreamingPlanner
    {
        sealed class Entry
        {
            public SectorInfo Info; public SectorState State; public float Distance; public bool Critical; public int Lod; public int Loads; public bool InActive;
        }

        readonly SectorMap map;
        readonly StreamingSettings cfg;
        readonly Dictionary<SectorId, Entry> entries = new Dictionary<SectorId, Entry>();
        readonly List<Entry> byOrder = new List<Entry>();
        readonly List<Entry> active = new List<Entry>();   // entries that are not Unloaded: the only ones every update has to look at (a map can have 100 000 sectors)
        readonly int[] refCount;
        readonly HashSet<SectorId> pinned = new HashSet<SectorId>();
        readonly List<SectorId> pendingUnloads = new List<SectorId>();
        readonly List<LodChange> pendingLod = new List<LodChange>();
        readonly List<Entry> queue = new List<Entry>();
        long usedBytes;   // Loading + Loaded sectors' own bytes + the bytes of resources with refCount > 0

        public int Loads, Unloads, Evictions, BudgetOvershoots, LodChanges, QueueDrops;
        public long PeakBytes;
        public SectorId CarCell { get; private set; }

        public StreamingPlanner(SectorMap map, StreamingSettings settings)
        {
            settings.Validate();
            this.map = map; cfg = settings;
            refCount = new int[map.ResourceBytes.Length];
            foreach (SectorInfo s in map.All) { var e = new Entry { Info = s, Lod = -1 }; entries.Add(s.Id, e); byOrder.Add(e); }
        }

        public StreamingSettings Settings { get { return cfg; } }
        public SectorState StateOf(SectorId id) { Entry e; return entries.TryGetValue(id, out e) ? e.State : SectorState.Unloaded; }
        public int LodOf(SectorId id) { Entry e; return entries.TryGetValue(id, out e) ? e.Lod : -1; }
        public long UsedBytes { get { return usedBytes; } }
        public int LoadCountOf(SectorId id) { Entry e; return entries.TryGetValue(id, out e) ? e.Loads : 0; }
        public int PendingLoads { get { return queue.Count; } }
        public int LoadedCount { get { int n = 0; foreach (Entry e in active) if (e.State == SectorState.Loaded) n++; return n; } }
        public int LoadingCount { get { int n = 0; foreach (Entry e in active) if (e.State == SectorState.Loading) n++; return n; } }

        // loaded sectors in SectorId order
        public IEnumerable<SectorId> Loaded()
        {
            var l = new List<SectorId>();
            foreach (Entry e in active) if (e.State == SectorState.Loaded) l.Add(e.Info.Id);
            l.Sort();
            return l;
        }

        public void SetPinned(IEnumerable<SectorId> ids)
        {
            pinned.Clear();
            if (ids != null) foreach (SectorId id in ids) pinned.Add(id);
        }

        // True when every critical sector of the last Update is Loaded.
        public bool CriticalReady
        {
            get { foreach (Entry e in active) if (e.Critical && e.State != SectorState.Loaded) return false; return true; }
        }

        // The critical sectors that are not loaded yet (the road under / around the car is incomplete while this is non-zero).
        public int CriticalMissing { get { int n = 0; foreach (Entry e in active) if (e.Critical && e.State != SectorState.Loaded) n++; return n; } }

        public void Update(float x, float z, float vx, float vz)
        {
            float ax = x + vx * cfg.LookAheadSeconds, az = z + vz * cfg.LookAheadSeconds;
            bool ahead = (ax - x) * (ax - x) + (az - z) * (az - z) > 1f;
            CarCell = map.Grid.CellOf(x, z);
            queue.Clear();
            // 1. the entries that are already in play (Queued / Loading / Loaded, plus ones evicted since the last update)
            int w = 0;
            for (int i = 0; i < active.Count; i++)
            {
                Entry e = active[i];
                Evaluate(e, x, z, ax, az, ahead);
                if (e.State == SectorState.Unloaded) { e.Critical = false; e.InActive = false; continue; }
                active[w++] = e;
            }
            active.RemoveRange(w, active.Count - w);
            // 2. sectors nobody has looked at: only the cells that can be within reach of the car or of the look-ahead point
            float reach = Math.Max(cfg.LoadRadius, map.Grid.CellSize) + map.MaxOverhang + 1f;
            Discover(x, z, reach, x, z, ax, az, ahead);
            if (ahead) Discover(ax, az, reach, x, z, ax, az, ahead);
            queue.Sort(CompareLoad);
        }

        // distance / critical flag of one entry, and its transition (the rules of the earlier full scan, unchanged)
        void Evaluate(Entry e, float x, float z, float ax, float az, bool ahead)
        {
            SectorInfo s = e.Info;
            float dCar = s.DistanceTo(x, z);
            e.Distance = ahead ? Math.Min(dCar, s.DistanceTo(ax, az)) : dCar;
            e.Critical = dCar <= cfg.CollisionRadius || (Math.Abs(s.Id.X - CarCell.X) <= 1 && Math.Abs(s.Id.Z - CarCell.Z) <= 1);
            bool keep = e.Critical || pinned.Contains(s.Id);
            switch (e.State)
            {
                case SectorState.Unloaded:
                case SectorState.Queued:
                    if (e.Critical || e.Distance <= cfg.LoadRadius || (e.State == SectorState.Queued && e.Distance <= cfg.UnloadRadius)) { e.State = SectorState.Queued; queue.Add(e); }
                    else if (e.State == SectorState.Queued) { e.State = SectorState.Unloaded; QueueDrops++; }
                    break;
                case SectorState.Loaded:
                    if (!keep && e.Distance > cfg.UnloadRadius) Unload(e, false);
                    else UpdateLod(e);
                    break;
            }
        }

        // Unloaded entries inside the cells around (px, pz) +- reach become candidates. A radius larger than the map (e.g. "everything") scans all entries.
        void Discover(float px, float pz, float reach, float x, float z, float ax, float az, bool ahead)
        {
            SectorGrid g = map.Grid;
            SectorId lo = g.CellOf(px - reach, pz - reach), hi = g.CellOf(px + reach, pz + reach);
            long cells = (long)(hi.X - lo.X + 1) * (hi.Z - lo.Z + 1);
            if (cells > entries.Count)
            {
                foreach (Entry e in byOrder) Consider(e, x, z, ax, az, ahead);
                return;
            }
            for (int cz = lo.Z; cz <= hi.Z; cz++)
                for (int cx = lo.X; cx <= hi.X; cx++)
                {
                    Entry e;
                    if (entries.TryGetValue(new SectorId(cx, cz), out e)) Consider(e, x, z, ax, az, ahead);
                }
        }

        void Consider(Entry e, float x, float z, float ax, float az, bool ahead)
        {
            if (e.State != SectorState.Unloaded || e.InActive) return;
            Evaluate(e, x, z, ax, az, ahead);
            if (e.State != SectorState.Unloaded) { active.Add(e); e.InActive = true; }
        }

        static int CompareLoad(Entry a, Entry b)
        {
            if (a.Critical != b.Critical) return a.Critical ? -1 : 1;
            int c = a.Distance.CompareTo(b.Distance);
            return c != 0 ? c : a.Info.Id.CompareTo(b.Info.Id);
        }

        void UpdateLod(Entry e)
        {
            int target = LodFor(e.Distance, e.Lod);
            if (target != e.Lod) { e.Lod = target; LodChanges++; pendingLod.Add(new LodChange { Id = e.Info.Id, Lod = target }); }
        }

        int LodFor(float d, int current)
        {
            float[] ed = cfg.LodDistances;
            int plain = 0;
            while (plain < ed.Length && d > ed[plain]) plain++;
            if (current < 0) return plain;
            // hysteresis: move to a farther level only when the distance is LodHysteresis beyond the edge, back to a nearer level only when LodHysteresis inside
            int lod = current;
            while (lod < ed.Length && d > ed[lod] + cfg.LodHysteresis) lod++;
            while (lod > 0 && d <= ed[lod - 1] - cfg.LodHysteresis) lod--;
            return lod;
        }

        long CostOf(Entry e)
        {
            long c = e.Info.Bytes;
            foreach (int r in e.Info.Resources) if (refCount[r] == 0) c += map.ResourceBytes[r];
            return c;
        }

        void Acquire(Entry e)
        {
            usedBytes += e.Info.Bytes;
            foreach (int r in e.Info.Resources) { if (refCount[r]++ == 0) usedBytes += map.ResourceBytes[r]; }
            if (usedBytes > PeakBytes) PeakBytes = usedBytes;
        }

        void Release(Entry e)
        {
            usedBytes -= e.Info.Bytes;
            foreach (int r in e.Info.Resources) { if (--refCount[r] == 0) usedBytes -= map.ResourceBytes[r]; }
        }

        void Unload(Entry e, bool eviction)
        {
            Release(e);
            e.State = SectorState.Unloaded; e.Lod = -1;
            pendingUnloads.Add(e.Info.Id);
            Unloads++; if (eviction) Evictions++;
        }

        // The next sector to build, or false. A non-critical sector that does not fit the budget evicts farther, unpinned, non-critical LOADED sectors
        // (farthest first, ties by SectorId); it never evicts anything nearer than itself, so two sectors cannot evict each other in turn. If it still does
        // not fit it stays queued. A critical sector is always dequeued, over the budget if it has to be (BudgetOvershoots).
        public bool TryDequeueLoad(out SectorId id)
        {
            for (int i = 0; i < queue.Count; i++)
            {
                Entry e = queue[i];
                if (e.State != SectorState.Queued) continue;
                if (usedBytes + CostOf(e) > cfg.BudgetBytes)
                {
                    while (usedBytes + CostOf(e) > cfg.BudgetBytes)
                    {
                        Entry victim = null;
                        foreach (Entry v in active)
                        {
                            if (v.State != SectorState.Loaded || v.Critical || pinned.Contains(v.Info.Id)) continue;
                            if (!e.Critical && !(v.Distance > e.Distance)) continue;
                            if (victim == null || v.Distance > victim.Distance || (v.Distance == victim.Distance && v.Info.Id.CompareTo(victim.Info.Id) > 0)) victim = v;
                        }
                        if (victim == null) break;
                        Unload(victim, true);
                    }
                    if (usedBytes + CostOf(e) > cfg.BudgetBytes)
                    {
                        if (!e.Critical) continue;
                        BudgetOvershoots++;
                    }
                }
                queue.RemoveAt(i);
                e.State = SectorState.Loading; e.Loads++; Loads++;
                Acquire(e);
                id = e.Info.Id;
                return true;
            }
            id = default(SectorId);
            return false;
        }

        public void MarkLoaded(SectorId id)
        {
            Entry e;
            if (!entries.TryGetValue(id, out e) || e.State != SectorState.Loading) throw new InvalidOperationException("sector " + id + " is not being loaded");
            e.State = SectorState.Loaded;
            e.Lod = LodFor(e.Distance, -1);
            pendingLod.Add(new LodChange { Id = id, Lod = e.Lod });
        }

        // Cancels a Loading sector (the builder could not finish): it goes back to Unloaded and its resources are released.
        public void Abort(SectorId id)
        {
            Entry e;
            if (!entries.TryGetValue(id, out e) || e.State != SectorState.Loading) throw new InvalidOperationException("sector " + id + " is not being loaded");
            Release(e); e.State = SectorState.Unloaded; e.Lod = -1; Loads--; e.Loads--;
        }

        public void TakeUnloads(List<SectorId> into) { into.AddRange(pendingUnloads); pendingUnloads.Clear(); }
        public void TakeLodChanges(List<LodChange> into) { into.AddRange(pendingLod); pendingLod.Clear(); }
    }
}
