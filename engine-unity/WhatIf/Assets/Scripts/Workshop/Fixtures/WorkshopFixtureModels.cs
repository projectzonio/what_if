using System;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    // --- WI-087 Unity DTOs matching src/WhatIf.Workshop.Server/ProtocolModels.cs (JsonUtility-compatible) ---

    [Serializable]
    public sealed class WorkshopOpeningDef
    {
        public string openingId = "";
        public string buildingId = "";
        public int floorIndex;
        public string wallSide = "";
        public double x;
        public double y;
        public double z;
        public double width;
        public double height;
        public double depth;
        public double centerX;
        public double centerY;
        public double centerZ;
        public double inwardNormalX;
        public double inwardNormalZ;
        public double yawDeg;
    }

    [Serializable]
    public sealed class WorkshopAnchorDef
    {
        public string anchorId = "";
        public string anchorKind = "";
        public string ownerSpawnId = "";
        public string ownerKind = "";
        public string openingId = "";
        public string surface = "";
        public string buildingId = "";
        public int floorIndex;
        public double x;
        public double y;
        public double z;
        public double yawDeg;
        public string occupiedBySpawnId = "";
        public string occupiedByUnitId = "";
    }

    [Serializable]
    public sealed class WorkshopTerminalDef
    {
        public string terminalUid = "";
        public string pinId = "";
        public string label = "";
        public string poleRole = "L";
        public double nominalVoltageV = 230.0;
        public float localX;
        public float localY;
        public float localZ;
    }

    [Serializable]
    public sealed class WorkshopFixtureDescriptor
    {
        public string spawnId = "";
        public string definitionId = "";
        public string kind = "";
        public string buildingId = "";
        public int floorIndex;
        public string placementState = "placed";
        public string heldBy = "";
        public long revision = 1;
        public string targetKind = "";
        public string openingId = "";
        public string slotId = "";
        public string surface = "";
        public double x;
        public double y;
        public double z;
        public double yawDeg;
        public WorkshopAnchorDef[] anchors = Array.Empty<WorkshopAnchorDef>();
        public WorkshopTerminalDef[] terminals = Array.Empty<WorkshopTerminalDef>();
        public string updatedUtc = "";
    }

    [Serializable]
    public sealed class WorkshopCatalogItemDef
    {
        public string definitionId = "";
        public string label = "";
        public string itemKind = "";
        public string family = "";
        public string targetKind = "";
        public string acceptedAnchorKind = "";
        public string notes = "";
    }

    [Serializable]
    public sealed class WorkshopUnitMountLink
    {
        public string unitId = "";
        public string spawnId = "";
        public string family = "";
        public string targetKind = "";
        public string openingId = "";
        public string mountId = "";
        public string parentSpawnId = "";
        public string parentUnitId = "";
    }

    [Serializable]
    public sealed class WorkshopMountsResponse
    {
        public string protocol = "v0";
        public string buildingId = "";
        public int floorIndex;
        public long catalogRevision;
        public WorkshopCatalogItemDef[] catalog = Array.Empty<WorkshopCatalogItemDef>();
        public WorkshopOpeningDef[] openings = Array.Empty<WorkshopOpeningDef>();
        public WorkshopFixtureDescriptor[] fixtures = Array.Empty<WorkshopFixtureDescriptor>();
        public WorkshopAnchorDef[] anchors = Array.Empty<WorkshopAnchorDef>();
        public WorkshopUnitMountLink[] unitMounts = Array.Empty<WorkshopUnitMountLink>();
    }

    [Serializable]
    public sealed class WorkshopCreateFixtureRequest
    {
        public string idempotencyKey = "";
        public string definitionId = "";
        public string spawnId = "";
        public bool held = true;
        public string heldBy = "player";
        public string buildingId = "";
        public int floorIndex;
        public string targetKind = "";
        public string openingId = "";
        public string slotId = "";
        public double x;
        public double y;
        public double z;
        public double yawDeg;
    }

    [Serializable]
    public sealed class WorkshopMutateFixtureRequest
    {
        public string idempotencyKey = "";
        public long expectedRevision;
        public string operation = "";
        public string heldBy = "player";
        public string buildingId = "";
        public int floorIndex;
        public string targetKind = "";
        public string openingId = "";
        public string slotId = "";
        public double x;
        public double y;
        public double z;
        public double yawDeg;
    }

    [Serializable]
    public sealed class WorkshopRemoveFixtureRequest
    {
        public string idempotencyKey = "";
        public string reason = "";
    }

    [Serializable]
    public sealed class WorkshopFixtureResponse
    {
        public string protocol = "v0";
        public string requestId = "";
        public string idempotencyKey = "";
        public string operation = "";
        public string status = "confirmed";
        public string spawnId = "";
        public string definitionId = "";
        public long revision;
        public WorkshopFixtureDescriptor fixture;
        public string errorCode = "";
        public string message = "";
        public string updatedUtc = "";
    }

    [Serializable]
    public sealed class ExtendedUnitPlacementDto
    {
        public string buildingId = "";
        public int floorIndex;
        public string slotId = "";
        public string targetKind = "slot";
        public string openingId = "";
        public string mountId = "";
        public string parentSpawnId = "";
        public string parentUnitId = "";
        public double x;
        public double y;
        public double z;
        public double yawDeg;
    }

    [Serializable]
    public sealed class ExtendedUnitPlacementMutationRequest
    {
        public string idempotencyKey = "";
        public string expectedRunId = "";
        public string expectedGeneration = "";
        public long expectedRevision;
        public string operation = "";
        public string heldBy = "";
        public ExtendedUnitPlacementDto placement = new ExtendedUnitPlacementDto();
    }

    /// <summary>
    /// Attached to per-opening and per-anchor trigger colliders so raycasts identify the exact
    /// semantic opening or mounting anchor without confusion from the shared perimeter collider.
    /// </summary>
    public sealed class WorkshopRaycastTarget : MonoBehaviour
    {
        public string TargetKind = "";        // opening | anchor
        public string OpeningId = "";
        public string AnchorId = "";
        public string AnchorKind = "";        // window_blind | luminaire_relay | wall_touch
        public string ParentSpawnId = "";
        public Vector3 AnchorPosition;
        public float YawDeg;
    }
}
