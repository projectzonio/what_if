using System;
using System.Collections.Generic;

namespace WhatIf.Workshop
{
    /// <summary>
    /// v0 module role names.
    /// </summary>
    public static class WorkshopRoles
    {
        public const string Clock = "clock";
        public const string Elevator = "elevator";
        public const string BuildingGenerator = "building-generator";
    }

    /// <summary>
    /// Serializable descriptor of a registered module implementation.
    /// </summary>
    [Serializable]
    public sealed class ModuleManifest
    {
        public string id = "";
        public string role = "";
        public string implementation = "";
        public string version = "";
        public string[] provides = Array.Empty<string>();
        public string[] requires = Array.Empty<string>();
    }

    /// <summary>
    /// Single role -> implementation binding inside ModuleSelection (array-backed for Unity JsonUtility compatibility).
    /// </summary>
    [Serializable]
    public sealed class ModuleBinding
    {
        public string role = "";
        public string implementation = "";
    }

    /// <summary>
    /// Configuration mapping role -> implementation name.
    /// Changing an entry swaps the implementation resolved by ModuleRegistry without changing caller code.
    /// </summary>
    [Serializable]
    public sealed class ModuleSelection
    {
        public ModuleBinding[] bindings = Array.Empty<ModuleBinding>();

        public ModuleSelection Set(string role, string implementation)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                throw new ArgumentException("Role must not be empty.", nameof(role));
            }
            if (string.IsNullOrWhiteSpace(implementation))
            {
                throw new ArgumentException($"Implementation for role '{role}' must not be empty.", nameof(implementation));
            }

            if (bindings == null)
            {
                bindings = Array.Empty<ModuleBinding>();
            }

            for (int i = 0; i < bindings.Length; i++)
            {
                if (bindings[i] != null && string.Equals(bindings[i].role, role, StringComparison.Ordinal))
                {
                    bindings[i].implementation = implementation;
                    return this;
                }
            }

            var updated = new ModuleBinding[bindings.Length + 1];
            Array.Copy(bindings, updated, bindings.Length);
            updated[bindings.Length] = new ModuleBinding { role = role, implementation = implementation };
            bindings = updated;
            return this;
        }

        public bool TryGet(string role, out string implementation)
        {
            if (bindings != null && !string.IsNullOrWhiteSpace(role))
            {
                for (int i = 0; i < bindings.Length; i++)
                {
                    ModuleBinding b = bindings[i];
                    if (b != null && string.Equals(b.role, role, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(b.implementation))
                    {
                        implementation = b.implementation;
                        return true;
                    }
                }
            }
            implementation = null;
            return false;
        }
    }

    /// <summary>
    /// Context passed to module factories during ModuleRegistry.Resolve.
    /// </summary>
    public sealed class ModuleContext
    {
        private readonly Dictionary<string, BuildingDef> _buildings = new Dictionary<string, BuildingDef>(StringComparer.Ordinal);

        public ModuleRegistry Registry { get; internal set; }
        public ModuleSelection Selection { get; internal set; }
        public double DoorReachMeters { get; set; } = TeleportElevator.DefaultDoorReachMeters;
        public IEnumerable<BuildingDef> Buildings { get { return _buildings.Values; } }

        public ModuleContext()
        {
        }

        public ModuleContext(IEnumerable<BuildingDef> buildings, double doorReachMeters = TeleportElevator.DefaultDoorReachMeters)
        {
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

        public ModuleContext AddBuilding(BuildingDef building)
        {
            if (building == null || string.IsNullOrWhiteSpace(building.id))
            {
                throw new ArgumentException("BuildingDef must have a non-empty id.", nameof(building));
            }
            _buildings[building.id] = building;
            return this;
        }

        public bool TryGetBuilding(string buildingId, out BuildingDef building)
        {
            if (string.IsNullOrWhiteSpace(buildingId))
            {
                building = null;
                return false;
            }
            return _buildings.TryGetValue(buildingId, out building);
        }

        internal ModuleContext WithResolution(ModuleRegistry registry, ModuleSelection selection)
        {
            var clone = new ModuleContext(_buildings.Values, DoorReachMeters)
            {
                Registry = registry,
                Selection = selection
            };
            return clone;
        }
    }

    /// <summary>
    /// Registry of modular Workshop implementations keyed by (role, implementation).
    /// Unknown roles or implementations always throw an InvalidOperationException naming the role (never a silent default).
    /// </summary>
    public sealed class ModuleRegistry
    {
        private sealed class Entry
        {
            public ModuleManifest Manifest;
            public Type RoleType;
            public Func<ModuleContext, object> Factory;
        }

        private readonly Dictionary<string, Dictionary<string, Entry>> _roles =
            new Dictionary<string, Dictionary<string, Entry>>(StringComparer.Ordinal);
        private readonly List<ModuleManifest> _manifests = new List<ModuleManifest>();
        private readonly ModuleContext _defaultContext;

        public ModuleRegistry(ModuleContext defaultContext = null)
        {
            _defaultContext = defaultContext ?? new ModuleContext();
        }

        public void Register<TRole>(string role, string implementation, Func<ModuleContext, TRole> factory)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                throw new ArgumentException("Module role must not be empty.", nameof(role));
            }
            if (string.IsNullOrWhiteSpace(implementation))
            {
                throw new ArgumentException($"Module implementation for role '{role}' must not be empty.", nameof(implementation));
            }

            var manifest = new ModuleManifest
            {
                id = role + "." + implementation,
                role = role,
                implementation = implementation,
                version = "0.1.0",
                provides = new[] { role },
                requires = Array.Empty<string>()
            };
            Register(manifest, factory);
        }

        public void Register<TRole>(ModuleManifest manifest, Func<ModuleContext, TRole> factory)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }
            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }
            if (string.IsNullOrWhiteSpace(manifest.role))
            {
                throw new ArgumentException("ModuleManifest.role must not be empty.", nameof(manifest));
            }
            if (string.IsNullOrWhiteSpace(manifest.implementation))
            {
                throw new ArgumentException($"ModuleManifest.implementation for role '{manifest.role}' must not be empty.", nameof(manifest));
            }

            Dictionary<string, Entry> implMap;
            if (!_roles.TryGetValue(manifest.role, out implMap))
            {
                implMap = new Dictionary<string, Entry>(StringComparer.Ordinal);
                _roles[manifest.role] = implMap;
            }

            if (implMap.ContainsKey(manifest.implementation))
            {
                for (int i = _manifests.Count - 1; i >= 0; i--)
                {
                    if (_manifests[i].role == manifest.role && _manifests[i].implementation == manifest.implementation)
                    {
                        _manifests.RemoveAt(i);
                    }
                }
            }

            implMap[manifest.implementation] = new Entry
            {
                Manifest = manifest,
                RoleType = typeof(TRole),
                Factory = ctx => factory(ctx)
            };
            _manifests.Add(manifest);
        }

        public TRole Resolve<TRole>(string role, ModuleSelection selection)
        {
            return Resolve<TRole>(role, selection, _defaultContext);
        }

        public TRole Resolve<TRole>(string role, ModuleSelection selection, ModuleContext context)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                throw new ArgumentException("Module role must not be empty.", nameof(role));
            }
            if (selection == null)
            {
                throw new ArgumentNullException(nameof(selection));
            }

            Dictionary<string, Entry> implMap;
            if (!_roles.TryGetValue(role, out implMap) || implMap.Count == 0)
            {
                throw new InvalidOperationException($"Unknown module role '{role}': no implementations are registered.");
            }

            string implementation;
            if (!selection.TryGet(role, out implementation))
            {
                throw new InvalidOperationException(
                    $"No implementation selected in ModuleSelection for module role '{role}'.");
            }

            Entry entry;
            if (!implMap.TryGetValue(implementation, out entry))
            {
                var available = new List<string>(implMap.Keys);
                available.Sort(StringComparer.Ordinal);
                throw new InvalidOperationException(
                    $"Unknown implementation '{implementation}' for module role '{role}'. Registered: {string.Join(", ", available)}.");
            }

            ModuleContext effectiveContext = (context ?? _defaultContext).WithResolution(this, selection);
            object instance = entry.Factory(effectiveContext);
            if (!(instance is TRole typed))
            {
                throw new InvalidOperationException(
                    $"Implementation '{implementation}' registered for module role '{role}' cannot be cast to '{typeof(TRole).Name}'.");
            }
            return typed;
        }

        public ModuleManifest[] GetManifests()
        {
            return _manifests.ToArray();
        }
    }
}
