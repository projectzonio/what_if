using System.Text;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

public sealed class WorkshopStateStore
{
    public const string StateFileName = "state.v0.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _stateDir;
    private readonly string _stateFilePath;
    private readonly Dictionary<string, OccupantState> _occupants = new(StringComparer.Ordinal);
    private string _updatedUtc = "";

    public string StateDir => _stateDir;
    public string StateFilePath => _stateFilePath;

    public WorkshopStateStore(string stateDir)
    {
        if (string.IsNullOrWhiteSpace(stateDir))
        {
            throw new ArgumentException("State directory path must not be empty.", nameof(stateDir));
        }

        _stateDir = Path.GetFullPath(stateDir);
        _stateFilePath = Path.Combine(_stateDir, StateFileName);
        LoadIfPresent();
    }

    public OccupantState UpdateOccupant(
        string occupantId,
        string buildingId,
        int floorIndex,
        double x,
        double y,
        double z,
        string utc)
    {
        if (string.IsNullOrWhiteSpace(occupantId))
        {
            throw new ArgumentException("occupantId must not be empty.", nameof(occupantId));
        }

        lock (_gate)
        {
            var entry = new OccupantState
            {
                occupantId = occupantId,
                buildingId = buildingId ?? "",
                floorIndex = floorIndex,
                x = x,
                y = y,
                z = z,
                updatedUtc = utc ?? ""
            };

            _occupants[occupantId] = entry;
            _updatedUtc = entry.updatedUtc;
            PersistLocked();
            return CloneOccupant(entry);
        }
    }

    public StateResponse GetSnapshot()
    {
        lock (_gate)
        {
            return BuildSnapshotLocked();
        }
    }

    private void LoadIfPresent()
    {
        if (!File.Exists(_stateFilePath))
        {
            return;
        }

        string json = File.ReadAllText(_stateFilePath, Utf8NoBom);
        StateResponse? loaded = JsonSerializer.Deserialize<StateResponse>(json, WorkshopProtocol.JsonOptions);
        if (loaded == null)
        {
            return;
        }

        _updatedUtc = loaded.updatedUtc ?? "";
        if (loaded.occupants == null)
        {
            return;
        }

        for (int i = 0; i < loaded.occupants.Length; i++)
        {
            OccupantState? occ = loaded.occupants[i];
            if (occ != null && !string.IsNullOrWhiteSpace(occ.occupantId))
            {
                _occupants[occ.occupantId] = CloneOccupant(occ);
            }
        }
    }

    private void PersistLocked()
    {
        Directory.CreateDirectory(_stateDir);
        StateResponse snapshot = BuildSnapshotLocked();
        string json = JsonSerializer.Serialize(snapshot, WorkshopProtocol.IndentedJsonOptions) + "\n";
        byte[] bytes = Utf8NoBom.GetBytes(json);

        string tmpPath = Path.Combine(_stateDir, $"{StateFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tmpPath, _stateFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try
                {
                    File.Delete(tmpPath);
                }
                catch
                {
                    // Best-effort cleanup if move failed.
                }
            }
        }
    }

    private StateResponse BuildSnapshotLocked()
    {
        var keys = new List<string>(_occupants.Keys);
        keys.Sort(StringComparer.Ordinal);

        var items = new OccupantState[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            items[i] = CloneOccupant(_occupants[keys[i]]);
        }

        return new StateResponse
        {
            protocol = WorkshopProtocol.Version,
            updatedUtc = _updatedUtc,
            occupants = items
        };
    }

    private static OccupantState CloneOccupant(OccupantState src)
    {
        return new OccupantState
        {
            occupantId = src.occupantId ?? "",
            buildingId = src.buildingId ?? "",
            floorIndex = src.floorIndex,
            x = src.x,
            y = src.y,
            z = src.z,
            updatedUtc = src.updatedUtc ?? ""
        };
    }
}
