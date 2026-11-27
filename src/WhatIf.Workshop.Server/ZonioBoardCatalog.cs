using System.Text.Json;

namespace WhatIf.Workshop.Server;

public static class ZonioBoardCatalog
{
    public const string CatalogFileName = "zonio-boards.v0.json";
    public const string CatalogVersion = "zonio-boards.v0";

    public static ZonioBoardCatalogResponse LoadFromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Catalog path must not be empty.", nameof(path));
        }

        string json = File.ReadAllText(path);
        return ParseAndValidate(json, path);
    }

    public static ZonioBoardCatalogResponse ParseAndValidate(string json, string sourceName = CatalogFileName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidOperationException($"Board catalog '{sourceName}' is empty.");
        }

        ZonioBoardCatalogResponse? catalog = JsonSerializer.Deserialize<ZonioBoardCatalogResponse>(
            json,
            WorkshopProtocol.JsonOptions);

        if (catalog == null)
        {
            throw new InvalidOperationException($"Board catalog '{sourceName}' deserialized to null.");
        }

        Validate(catalog, sourceName);
        return catalog;
    }

    public static void Validate(ZonioBoardCatalogResponse catalog, string sourceName = CatalogFileName)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        if (string.IsNullOrWhiteSpace(catalog.protocol))
        {
            catalog.protocol = WorkshopProtocol.Version;
        }
        else if (!string.Equals(catalog.protocol, WorkshopProtocol.Version, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Board catalog '{sourceName}' has unsupported protocol '{catalog.protocol}' (expected '{WorkshopProtocol.Version}').");
        }

        if (string.IsNullOrWhiteSpace(catalog.catalogVersion))
        {
            throw new InvalidOperationException($"Board catalog '{sourceName}' must specify catalogVersion.");
        }

        BoardModelSpec[] boards = catalog.boards ?? Array.Empty<BoardModelSpec>();
        PeripheralModuleSpec[] modules = catalog.modules ?? Array.Empty<PeripheralModuleSpec>();
        ProtoBoardSpec[] protoBoards = catalog.protoBoards ?? Array.Empty<ProtoBoardSpec>();
        ZonioBoardFamilyBinding[] bindings = catalog.familyBindings ?? Array.Empty<ZonioBoardFamilyBinding>();

        var boardIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (BoardModelSpec board in boards)
        {
            if (board == null || string.IsNullOrWhiteSpace(board.boardId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' contains a board with empty boardId.");
            }
            if (!boardIds.Add(board.boardId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' has duplicate boardId '{board.boardId}'.");
            }
            if (string.IsNullOrWhiteSpace(board.socId))
            {
                throw new InvalidOperationException($"Board '{board.boardId}' in '{sourceName}' has empty socId.");
            }
            ValidatePins(board.pins, $"board '{board.boardId}'", sourceName);
        }

        var moduleIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (PeripheralModuleSpec module in modules)
        {
            if (module == null || string.IsNullOrWhiteSpace(module.moduleId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' contains a module with empty moduleId.");
            }
            if (!moduleIds.Add(module.moduleId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' has duplicate moduleId '{module.moduleId}'.");
            }
            ValidatePins(module.pins, $"module '{module.moduleId}'", sourceName);
        }

        var protoIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ProtoBoardSpec proto in protoBoards)
        {
            if (proto == null || string.IsNullOrWhiteSpace(proto.protoId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' contains a protoboard with empty protoId.");
            }
            if (!protoIds.Add(proto.protoId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' has duplicate protoId '{proto.protoId}'.");
            }
            ValidatePins(proto.holes, $"protoboard '{proto.protoId}'", sourceName);
        }

        var familyIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ZonioBoardFamilyBinding binding in bindings)
        {
            if (binding == null || string.IsNullOrWhiteSpace(binding.familyId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' contains a familyBinding with empty familyId.");
            }
            if (!familyIds.Add(binding.familyId))
            {
                throw new InvalidOperationException($"Board catalog '{sourceName}' has duplicate familyId '{binding.familyId}'.");
            }
            if (string.IsNullOrWhiteSpace(binding.socId))
            {
                throw new InvalidOperationException($"Family binding '{binding.familyId}' in '{sourceName}' has empty socId.");
            }
            if (string.IsNullOrWhiteSpace(binding.boardId) || !boardIds.Contains(binding.boardId))
            {
                throw new InvalidOperationException(
                    $"Family binding '{binding.familyId}' in '{sourceName}' references unknown boardId '{binding.boardId}'.");
            }

            string[] refModules = binding.moduleIds ?? Array.Empty<string>();
            foreach (string modId in refModules)
            {
                if (string.IsNullOrWhiteSpace(modId) || !moduleIds.Contains(modId))
                {
                    throw new InvalidOperationException(
                        $"Family binding '{binding.familyId}' in '{sourceName}' references unknown moduleId '{modId}'.");
                }
            }

            if (!string.IsNullOrWhiteSpace(binding.protoId) && !protoIds.Contains(binding.protoId))
            {
                throw new InvalidOperationException(
                    $"Family binding '{binding.familyId}' in '{sourceName}' references unknown protoId '{binding.protoId}'.");
            }
        }
    }

    public static string FormatTerminalUid(string unitId, string pinId, string subComponentId = "")
    {
        if (string.IsNullOrWhiteSpace(unitId))
        {
            throw new ArgumentException("unitId must not be empty.", nameof(unitId));
        }
        if (string.IsNullOrWhiteSpace(pinId))
        {
            throw new ArgumentException("pinId must not be empty.", nameof(pinId));
        }

        string trimmedUnit = unitId.Trim();
        string trimmedPin = pinId.Trim();
        return string.IsNullOrWhiteSpace(subComponentId)
            ? $"{trimmedUnit}:pin:{trimmedPin}"
            : $"{trimmedUnit}:{subComponentId.Trim()}:pin:{trimmedPin}";
    }

    private static void ValidatePins(TerminalPinSpec[]? pins, string ownerLabel, string sourceName)
    {
        if (pins == null)
        {
            return;
        }

        var pinIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (TerminalPinSpec pin in pins)
        {
            if (pin == null || string.IsNullOrWhiteSpace(pin.pinId))
            {
                throw new InvalidOperationException(
                    $"Board catalog '{sourceName}' has a pin with empty pinId on {ownerLabel}.");
            }
            if (!pinIds.Add(pin.pinId))
            {
                throw new InvalidOperationException(
                    $"Board catalog '{sourceName}' has duplicate pinId '{pin.pinId}' on {ownerLabel}.");
            }
        }
    }
}
