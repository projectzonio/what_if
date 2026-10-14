using System;
using System.Collections.Generic;
using System.Diagnostics;
using NightRacer.Streaming;
using UnityEngine;

namespace NightRacer.StreamingRuntime
{
    // RG-044. One sector build = a sequence of small units (a material, a mesh + its collider, ...). The streamer runs units until the frame's millisecond
    // budget is used up, so that no single frame pays for a whole sector; it always runs at least one unit when work is pending.
    public interface ISectorJob
    {
        bool Step();   // one unit of work on the main thread; true when the sector is complete
    }

    public interface ISectorSource
    {
        SectorMap Map { get; }
        ISectorJob Begin(SectorId id);
        void Unload(SectorId id);
        void SetLod(SectorId id, int lod);                    // visuals only; colliders stay at full resolution
        bool TryGetSector(Collider c, out SectorId id);       // colliders that belong to a loaded sector
        bool IsRoad(Collider c);
        void Draw(Camera cam);                                // per-frame draw of instanced decoration (no-op for the KN5 source)
        SourceCounters Counters { get; }
        // true: Unload destroys at once (synchronous loops with no frame boundary: the route tracing pass, UnloadAll); false: Destroy at the end of the frame
        bool DestroyImmediately { get; set; }
    }

    [Serializable]
    public class SourceCounters
    {
        public int sectorsBuilt, sectorsDestroyed, meshesBuilt, collidersBuilt, materialsBuilt, materialsDestroyed, texturesReleased;
        public long meshRuntimeBytesBuilt, trianglesBuilt, collisionTrianglesBuilt, instancesBuilt;
        public double contentGenerationMs;   // pure-data generation (long map), included in the unit times
    }

    [Serializable]
    public class SectorTiming
    {
        public string id;
        public int units;
        public double totalMs, maxUnitMs;
        public long estimatedBytes;
    }

    public sealed class SectorStreamer
    {
        public readonly StreamingPlanner Planner;
        public readonly ISectorSource Source;
        public float BudgetMs = 3f, CriticalBudgetMs = 8f;
        public int UpdateEveryFrames = 4;

        ISectorJob job;
        SectorId jobId;
        int jobUnits;
        double jobMs, jobMaxUnit;
        int lastUpdateFrame = int.MinValue;
        readonly List<SectorId> unloads = new List<SectorId>();
        readonly List<LodChange> lods = new List<LodChange>();
        readonly Stopwatch frameWatch = new Stopwatch();

        // per frame (valid after Tick)
        public double FrameWorkMs, FrameMaxUnitMs;
        public int FrameLoaded, FrameUnloaded, FrameUnits;
        // totals
        public int TotalLoaded, TotalUnloaded, TotalUnits;
        public double TotalWorkMs, MaxUnitMs;
        public readonly List<SectorTiming> Timings = new List<SectorTiming>();
        // called for every sector just before it is destroyed (the runner checks it against the sectors the car touches)
        public Action<SectorId> BeforeUnload;

        public SectorStreamer(ISectorSource source, StreamingSettings settings)
        {
            Source = source; Planner = new StreamingPlanner(source.Map, settings);
        }

        public bool Busy { get { return job != null || Planner.PendingLoads > 0; } }
        public int InFlight { get { return job != null ? 1 : 0; } }

        // One frame: replan every UpdateEveryFrames frames, apply unloads / LOD changes, then spend the budget on loads.
        public void Tick(Vector3 pos, Vector3 vel, int frame)
        {
            FrameWorkMs = 0; FrameMaxUnitMs = 0; FrameLoaded = 0; FrameUnloaded = 0; FrameUnits = 0;
            frameWatch.Restart();
            if (frame - lastUpdateFrame >= UpdateEveryFrames)
            {
                Planner.Update(pos.x, pos.z, vel.x, vel.z);
                lastUpdateFrame = frame;
            }
            ApplyDecisions();
            Pump(Planner.CriticalMissing > 0 ? CriticalBudgetMs : BudgetMs);
            FrameWorkMs = frameWatch.Elapsed.TotalMilliseconds;
            TotalWorkMs += FrameWorkMs;
        }

        // Synchronous: replan at pos and build everything that is wanted, with no time budget (start of a run, route tracing).
        public int LoadNow(Vector3 pos, Vector3 vel)
        {
            bool imm = Source.DestroyImmediately; Source.DestroyImmediately = true;
            try { return LoadNowCore(pos, vel); } finally { Source.DestroyImmediately = imm; }
        }

        int LoadNowCore(Vector3 pos, Vector3 vel)
        {
            Planner.Update(pos.x, pos.z, vel.x, vel.z);
            lastUpdateFrame = int.MinValue;
            ApplyDecisions();
            int before = TotalLoaded;
            while (job != null || Planner.PendingLoads > 0)
            {
                if (!StepOne()) break;
                ApplyDecisions();
            }
            ApplyDecisions();
            return TotalLoaded - before;
        }

        // Destroys every loaded sector (used between the route tracing pass and the measured run).
        public void UnloadAll()
        {
            bool imm = Source.DestroyImmediately; Source.DestroyImmediately = true;
            try { UnloadAllCore(); } finally { Source.DestroyImmediately = imm; }
        }

        void UnloadAllCore()
        {
            while (job != null) StepOne();
            Planner.SetPinned(null);
            Planner.Update(1e7f, 1e7f, 0, 0);   // far away from every sector: all of them are beyond UnloadRadius and nothing is wanted
            lastUpdateFrame = int.MinValue;
            ApplyDecisions();
        }

        void ApplyDecisions()
        {
            unloads.Clear(); Planner.TakeUnloads(unloads);
            for (int i = 0; i < unloads.Count; i++)
            {
                if (BeforeUnload != null) BeforeUnload(unloads[i]);
                Source.Unload(unloads[i]);
                TotalUnloaded++; FrameUnloaded++;
            }
            lods.Clear(); Planner.TakeLodChanges(lods);
            for (int i = 0; i < lods.Count; i++) Source.SetLod(lods[i].Id, lods[i].Lod);
        }

        void Pump(float budgetMs)
        {
            bool first = true;
            while (first || frameWatch.Elapsed.TotalMilliseconds < budgetMs)
            {
                if (!StepOne()) break;
                first = false;
                ApplyDecisions();
            }
        }

        // One unit of work; false when there is nothing to do (queue empty or nothing fits the memory budget).
        bool StepOne()
        {
            if (job == null)
            {
                if (!Planner.TryDequeueLoad(out jobId)) return false;
                ApplyDecisions();   // budget evictions free memory BEFORE the new sector allocates
                job = Source.Begin(jobId);
                jobUnits = 0; jobMs = 0; jobMaxUnit = 0;
            }
            long t0 = Stopwatch.GetTimestamp();
            bool done = job.Step();
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            jobUnits++; jobMs += ms; if (ms > jobMaxUnit) jobMaxUnit = ms;
            FrameUnits++; TotalUnits++; if (ms > FrameMaxUnitMs) FrameMaxUnitMs = ms; if (ms > MaxUnitMs) MaxUnitMs = ms;
            if (done)
            {
                Planner.MarkLoaded(jobId);
                SectorInfo info; Source.Map.TryGet(jobId, out info);
                Timings.Add(new SectorTiming { id = jobId.ToString(), units = jobUnits, totalMs = jobMs, maxUnitMs = jobMaxUnit, estimatedBytes = info != null ? info.Bytes : 0 });
                TotalLoaded++; FrameLoaded++;
                job = null;
            }
            return true;
        }
    }
}
