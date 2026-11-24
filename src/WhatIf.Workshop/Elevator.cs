using System;
using System.Collections.Generic;

namespace WhatIf.Workshop
{
    public interface IElevator
    {
        ElevatorResult Request(ElevatorRequest r);
    }

    [Serializable]
    public sealed class ElevatorRequest
    {
        public string buildingId = "";
        public string shaftId = "";
        public int fromFloor;
        public int toFloor;
        public string occupantId = "";
        public double x;
        public double y;
        public double z;
    }

    [Serializable]
    public sealed class ElevatorResult
    {
        public bool ok;
        public string reason = "";
        public int floorIndex;
        public double x;
        public double y;
        public double z;
        public double durationSeconds;
    }

    /// <summary>
    /// v0 instant-teleport elevator: validates building, elevator shaft, floor bounds, and door reach on fromFloor,
    /// then returns the landing point in front of the shaft door on toFloor with durationSeconds = 0.
    /// </summary>
    public sealed class TeleportElevator : IElevator
    {
        /// <summary>Proposal (unmeasured): 2.0 m reach around the shaft door on the departure floor.</summary>
        public const double DefaultDoorReachMeters = 2.0;

        private readonly Dictionary<string, BuildingDef> _buildings = new Dictionary<string, BuildingDef>(StringComparer.Ordinal);

        public double DoorReachMeters { get; }

        public TeleportElevator(BuildingDef building, double doorReachMeters = DefaultDoorReachMeters)
            : this(building != null ? new[] { building } : Array.Empty<BuildingDef>(), doorReachMeters)
        {
        }

        public TeleportElevator(IEnumerable<BuildingDef> buildings, double doorReachMeters = DefaultDoorReachMeters)
        {
            if (double.IsNaN(doorReachMeters) || double.IsInfinity(doorReachMeters) || doorReachMeters <= 0.0)
            {
                throw new ArgumentException("doorReachMeters must be a finite positive number.", nameof(doorReachMeters));
            }
            DoorReachMeters = doorReachMeters;

            if (buildings != null)
            {
                foreach (BuildingDef b in buildings)
                {
                    if (b != null && !string.IsNullOrWhiteSpace(b.id))
                    {
                        _buildings[b.id] = b;
                    }
                }
            }
        }

        public ElevatorResult Request(ElevatorRequest r)
        {
            if (r == null)
            {
                return Reject(null, "missing-request");
            }
            if (string.IsNullOrWhiteSpace(r.buildingId))
            {
                return Reject(r, "missing-building-id");
            }

            BuildingDef building;
            if (!_buildings.TryGetValue(r.buildingId, out building) || building == null || building.floors == null)
            {
                return Reject(r, "unknown-building:" + r.buildingId);
            }

            int floorCount = building.floors.Length;
            if (r.fromFloor < 0 || r.fromFloor >= floorCount)
            {
                return Reject(r, "from-floor-out-of-range:" + r.fromFloor);
            }
            if (r.toFloor < 0 || r.toFloor >= floorCount)
            {
                return Reject(r, "to-floor-out-of-range:" + r.toFloor);
            }

            ShaftDef shaft = FindShaft(building.core, r.shaftId);
            if (shaft == null)
            {
                return Reject(r, "unknown-shaft:" + (r.shaftId ?? ""));
            }
            if (!string.Equals(shaft.kind, ShaftKinds.Elevator, StringComparison.Ordinal))
            {
                return Reject(r, "shaft-not-elevator:" + shaft.kind);
            }
            if (r.fromFloor < shaft.fromFloor || r.fromFloor >= shaft.fromFloor + shaft.floorCount
                || r.toFloor < shaft.fromFloor || r.toFloor >= shaft.fromFloor + shaft.floorCount)
            {
                return Reject(r, "floor-not-served-by-shaft");
            }

            if (double.IsNaN(r.x) || double.IsInfinity(r.x)
                || double.IsNaN(r.y) || double.IsInfinity(r.y)
                || double.IsNaN(r.z) || double.IsInfinity(r.z))
            {
                return Reject(r, "invalid-occupant-position");
            }

            FloorDef departureFloor = building.floors[r.fromFloor];
            double dx = r.x - shaft.doorX;
            double dy = r.y - departureFloor.elevation;
            double dz = r.z - shaft.doorZ;
            double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (distance > DoorReachMeters)
            {
                return Reject(r, "out-of-door-reach");
            }

            FloorDef targetFloor = building.floors[r.toFloor];
            return new ElevatorResult
            {
                ok = true,
                reason = "",
                floorIndex = r.toFloor,
                x = shaft.landingX,
                y = targetFloor.elevation,
                z = shaft.landingZ,
                durationSeconds = 0.0
            };
        }

        private static ShaftDef FindShaft(CoreDef core, string shaftId)
        {
            if (core == null || core.shafts == null || string.IsNullOrWhiteSpace(shaftId))
            {
                return null;
            }
            for (int i = 0; i < core.shafts.Length; i++)
            {
                ShaftDef s = core.shafts[i];
                if (s != null && string.Equals(s.id, shaftId, StringComparison.Ordinal))
                {
                    return s;
                }
            }
            return null;
        }

        private static ElevatorResult Reject(ElevatorRequest r, string reason)
        {
            return new ElevatorResult
            {
                ok = false,
                reason = reason,
                floorIndex = r != null ? r.fromFloor : 0,
                x = r != null ? r.x : 0.0,
                y = r != null ? r.y : 0.0,
                z = r != null ? r.z : 0.0,
                durationSeconds = 0.0
            };
        }
    }
}
