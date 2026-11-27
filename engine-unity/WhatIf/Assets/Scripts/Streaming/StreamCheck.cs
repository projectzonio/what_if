using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NightRacer.Streaming;
using UnityEngine;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.StreamingRuntime
{
    // RG-044 collision continuity checks, run once per PHYSICS step (FixedUpdate) for the car, or for the virtual car that rides the route in a camera flythrough:
    //   - a collider of a loaded sector is under the point (ray down)                      -> NoCollider counts the steps without one (fall-through risk)
    //   - that collider is a road collider                                                 -> NotRoad counts the steps on something else
    //   - the point does not sink below the expected road height                            -> Fell
    //   - no sector the point touched in the last RecentSteps steps is unloaded            -> UnloadWhileContact (the planner is told to keep them: SetPinned)
    //   - every sector-cell boundary crossing is logged with the state of the neighbourhood -> Crossings, CrossingLog
    public sealed class StreamCheck
    {
        public static int GroundMask
        {
            get
            {
                int carLayer = NightRacer.Game.VehiclePhysicsAdapter.CarLayer;
                return carLayer >= 0 ? ~(1 << carLayer) : ~0;
            }
        }

        public const int RecentSteps = 12, MaxLogLines = 4000;
        readonly ISectorSource src;
        readonly SectorStreamer streamer;
        readonly SectorGrid grid;
        readonly Queue<SectorId> recent = new Queue<SectorId>();
        readonly HashSet<SectorId> pins = new HashSet<SectorId>();
        SectorId lastCell; bool haveCell;
        public long Steps, NoCollider, NotRoad, ManagedHits, CriticalMissingSteps, Fell, UnloadWhileContact, Crossings;
        public readonly StringBuilder CrossingLog = new StringBuilder("step,t_s,route_s,from,to,x,z,critical_missing,hit_sector,hit_road,loaded,pending\n");
        public readonly List<string> FirstProblems = new List<string>();
        public SectorId LastHit; public bool LastHitValid;
        public float FellBelowM = 6f;

        public StreamCheck(ISectorSource src, SectorStreamer streamer)
        {
            this.src = src; this.streamer = streamer; grid = src.Map.Grid;
            streamer.BeforeUnload = id => { if (pins.Contains(id) || (haveCell && id == lastCell)) { UnloadWhileContact++; Problem("sector " + id + " unloaded while the car touches it"); } };
        }

        void Problem(string text) { if (FirstProblems.Count < 20) FirstProblems.Add(text); }

        // p = car (or virtual car) position, expectedY = road height there (NaN when unknown), t / routeS only for the log
        public void Step(Vector3 p, float expectedY, double t, float routeS)
        {
            Steps++;
            SectorId cell = grid.CellOf(p.x, p.z);
            bool crossed = haveCell && cell != lastCell;
            RaycastHit hit;
            bool got = UPhysics.Raycast(p + Vector3.up * 2f, Vector3.down, out hit, 10f, GroundMask, QueryTriggerInteraction.Ignore);
            bool road = false; SectorId hitSector = default(SectorId); bool managed = false;
            if (!got) { NoCollider++; Problem("step " + Steps + ": no collider under (" + p.x.ToString("F1", CultureInfo.InvariantCulture) + ", " + p.z.ToString("F1", CultureInfo.InvariantCulture) + ") y " + p.y.ToString("F1", CultureInfo.InvariantCulture)); }
            else
            {
                managed = src.TryGetSector(hit.collider, out hitSector);
                road = src.IsRoad(hit.collider);
                if (managed) ManagedHits++; else { NoCollider++; Problem("step " + Steps + ": the collider under the car belongs to no loaded sector (" + hit.collider.name + ")"); }
                if (!road) NotRoad++;
            }
            if (!float.IsNaN(expectedY) && p.y < expectedY - FellBelowM) { Fell++; Problem("step " + Steps + ": fell " + (expectedY - p.y).ToString("F1", CultureInfo.InvariantCulture) + " m below the road"); }
            int missing = streamer.Planner.CriticalMissing;
            if (missing > 0) CriticalMissingSteps++;
            if (crossed)
            {
                Crossings++;
                if (Crossings <= MaxLogLines)
                    CrossingLog.Append(Steps).Append(',').Append(t.ToString("F3", CultureInfo.InvariantCulture)).Append(',').Append(routeS.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                        .Append('"').Append(lastCell).Append("\",\"").Append(cell).Append("\",").Append(p.x.ToString("F1", CultureInfo.InvariantCulture)).Append(',').Append(p.z.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                        .Append(missing).Append(',').Append(managed ? "\"" + hitSector + "\"" : "").Append(',').Append(road ? 1 : 0).Append(',').Append(streamer.Planner.LoadedCount).Append(',').Append(streamer.Planner.PendingLoads).Append('\n');
            }
            lastCell = cell; haveCell = true;
            // pins: the sector under the car for the last RecentSteps steps, plus the car's own cell
            if (managed) { recent.Enqueue(hitSector); LastHit = hitSector; LastHitValid = true; } else recent.Enqueue(new SectorId(int.MinValue, int.MinValue));
            while (recent.Count > RecentSteps) recent.Dequeue();
            pins.Clear();
            foreach (SectorId id in recent) if (id.X != int.MinValue) pins.Add(id);
            pins.Add(cell);
            streamer.Planner.SetPinned(pins);
        }
    }

    // Runs a delegate in every physics step (the bot decision and the checks must be in step with the physics, not with the render frames).
    public sealed class StreamProbe : MonoBehaviour
    {
        public Action Step;
        void FixedUpdate() { if (Step != null) Step(); }
    }
}
