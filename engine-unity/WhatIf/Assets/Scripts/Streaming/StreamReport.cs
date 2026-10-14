using System;
using System.Collections.Generic;

namespace NightRacer.StreamingRuntime
{
    // RG-044 stream-mode report (stream-<series>.json next to the generic kn5-stream-<series>.json). JsonUtility DTO: public fields, no dictionaries.
    // Counts, timings and sizes only; no geometry, no names from the map content beyond sector ids.
    [Serializable]
    public class StreamReport
    {
        // configuration
        public string map = "", run = "", texturesProfile = "";
        public bool streamingOff;
        public float cellSize, loadRadius, unloadRadius, collisionRadius, lookAheadS, budgetMs, criticalBudgetMs, speedMs;
        public long budgetBytes;
        public int updateFrames;
        public string lodDistances = "";
        // map / index
        public int sectors, files;
        public long mapTriangles, cpuIndexedTriangles;
        public double estimatedMapMiB;
        public double parseSeconds, indexSeconds, generatorSeconds;
        public double privateMiBAfterParse, privateMiBAfterIndex;
        // start
        public int initialSectors;
        public double initialLoadSeconds, traceSeconds, timeToDrivableS;
        public double routeLengthM; public int routePoints; public string routeNote = "";
        // frames
        public double durationS, warmupS;
        public int frames;
        public double p50Ms, p95Ms, p99Ms, maxMs, avgFps;
        public int framesOver33, framesOver50, framesWithWork, framesOver33WithWork, framesOver33WithoutWork, framesOver50WithWork;
        public double workMsP95, workMsMax, maxUnitMs, sectorBuildMsP50, sectorBuildMsP95, sectorBuildMsMax, sectorUnitMsP95;
        // streaming
        public int loads, unloads, evictions, budgetOvershoots, lodChanges, queueDrops, peakLoadedSectors, peakPendingLoads, loadedAtEnd;
        public long peakEstimatedBytes;
        // memory
        public double startPrivateMiB, peakPrivateMiB, endPrivateMiB, peakWorkingSetMiB, peakUnityAllocatedMiB, peakTextureMiB, peakGraphicsDriverMiB;
        // collision continuity (per physics step)
        public long physicsSteps, crossings, noColliderSteps, notRoadSteps, fellSteps, unloadWhileContact, criticalMissingSteps;
        public List<string> firstProblems = new List<string>();
        // drive
        public bool driveCompleted; public double driveProgressM, driveMaxOffsetM, driveSimSeconds; public int driveStepsBelow3Wheels, driveStepsNoContact;
        // source counters
        public SourceCounters counters = new SourceCounters();
        public int instancesDrawnMax, materialFallbacks, materialAndTextureErrors;
        public List<string> notes = new List<string>();
    }
}
