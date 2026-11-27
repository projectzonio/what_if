# Physics plugin host (RG-022)

Production loader for physics plugins. netstandard2.1, references only the SDK (`NightRacer.Physics.Sdk`) and the RG-021 manifest validator (`NightRacer.Physics.PluginManifest`); no engine types and no plugin. It ships inside the game player next to the SDK (`tools/game-unity/sync-sdk.ps1` copies all three DLLs into `Assets/Plugins`). Headless tests: `tests/NightRacer.Physics.PluginHost.Tests` (run by `scripts/test.ps1`). Test plugins: `tests/NightRacer.Physics.PluginHost.Fixtures`. Packaging/validation CLI: `src/NightRacer.Physics.PluginTool`.

Why a library plus a thin Unity seam: discovery, validation, loading and the identity checks are engine-neutral and can be tested on CoreCLR without Unity. The Unity side (`engine-unity/NightRacer/Assets/Scripts/Physics/PhysicsPluginSource.cs`) only finds the folder, reads the settings, logs, and handles the drive fallback.

## Folder layout and lifecycle

```
<player folder>/NightRacer.exe
<player folder>/Plugins/Physics/<id>/plugin.json            RG-021 manifest (folder name == id)
<player folder>/Plugins/Physics/<id>/<entry>.dll            only the DLL named in the manifest; never the SDK
<player folder>/Plugins/Physics/<id>/handling.default.json  optional manifest "config"
<player folder>/UserData/physics.json                       optional user settings (see below)
```

- **Discovery** runs once per process, on first use (`PhysicsPluginSource.Catalog`). A plugin copied in while the game runs appears only after a restart.
- **Loading** uses `Assembly.LoadFrom`, and assemblies are never unloaded (Mono cannot unload them). IL2CPP is not allowed while external plugins exist (ADR-020).
- **Selection** happens once, when the drive starts: a new instance (`TryCreate`), then `Initialize` + `Reset` in `VehiclePhysicsAdapter.Configure`. The plugin is chosen by `--plugin <id>` (the provisional launcher passes it) or by the settings; an in-game switch belongs to the future game settings (RG-052, user decision 2026-10-18). There is **no runtime switch mid-drive, no hot reload and no unload**: a plugin added, replaced or removed while the game runs takes effect at the next start only.
- **Drive reset (R, checkpoint reset, playground reset)** is not a switch: `VehiclePhysicsAdapter.RequestTeleport` sets a flag, and the next fixed step applies it *before* any plugin call: pose and zero velocity, `ResetAuditPlugin`-visible plugin `Reset` (gear, RPM, wheel state, timers via `VehicleState.TimeS = 0`), fault latch cleared. No plugin `Step` runs between the request and the `Reset`.

## Public calls

| Call | What it does |
|---|---|
| `PluginCatalog.Discover(root[, hostApi, hostRequires])` | Scans the direct sub-folders of `root`, validates each one (RG-021), then loads and checks it. Never throws. |
| `PluginCatalog.Inspect(folder, hostApi, hostRequires)` | Runs the same checks on one folder (used by the CLI `validate`). |
| `catalog.Offered` / `OfferedIds()` / `Find(id)` | Plugins that passed every check, ordered by id (ordinal). `LoadedPlugin` exposes manifest, folder, entry/config path, `Assembly`, `EntryType`, `Info`, `InformationalVersion`, `Describe()`. |
| `catalog.Failures` | One `PluginFailure` (Stage, Code, Folder, Id, Field, Message) per reason, in scan order. |
| `catalog.TryCreate(id, out plugin, out error)` | Creates a new instance. A throwing constructor withdraws the plugin (`CreateThrew`). |
| `catalog.Withdraw(id, code, message)` | Removes a plugin after a run-time failure (the Unity seam uses it when `Initialize`/`Reset` throws). |
| `catalog.DescribeLines()` | Log lines: a summary, one per offered plugin, one per failure. |
| `PluginSelection.Resolve(requested, source, defaultId, offered)` | Fallback rule: the requested id, else the default id, else the first offered id, else none (`Id == null`, the drive refuses). The notice says why. |
| `HandlingCarrier.Choose(cli, user, manifestConfig, out source)` + `HandlingCarrier.Begin(path)` | Interim handling carrier (below). |
| `PluginCatalog.CheckSdkReference(refs, sdk, out code)` | The SDK identity rule as a pure function. |

## Checks and failure codes

Manifest stage (`Stage = Manifest`, `Code` = the RG-021 `PluginIssueCode`): `ManifestMissing`, `JsonSyntax`, `SchemaViolation`, `InvalidValue`, `PathInvalid`, `PathTraversal`, `EntryMissing`, `ConfigMissing`, `HashMismatch`, `ApiMajorMismatch`, `ApiMinorTooNew`, `CapabilityMissing`, `DuplicateId`, `FolderNameMismatch`, `InternalError`.

Load stage (`Stage = Load`, `PluginLoadCode`), checked in this order:

| Code | Meaning |
|---|---|
| `OwnSdkCopy` | The folder contains a `NightRacer.Physics.Sdk.dll` (at any depth). The SDK ships with the game only. |
| `NotManagedAssembly` | The entry file is not a .NET assembly. |
| `AssemblyLoadFailed` | `GetAssemblyName` or `LoadFrom` failed for another reason. |
| `AssemblyIdentityConflict` | An assembly with the same simple name is already loaded, either by the game (a compiled-in copy) or by this host from different bytes, or the entry is the SDK itself. Identical bytes loaded by the host for another folder are shared instead. |
| `SdkNotReferenced` / `SdkIdentityMismatch` | The plugin must reference the game's `NightRacer.Physics.Sdk` with the same version (1.0.0.0) and public key token. |
| `TypeMissing` / `TypeLoadFailed` / `TypeNotPlugin` / `NoPublicConstructor` | The `entry.type` check. A plugin bound to another SDK copy fails `TypeNotPlugin`, because its interface is a different type. |
| `ConstructorThrew` / `InfoThrew` | The probe instance created at load time. |
| `InfoMismatch` | The loaded `Info.Name` / `RequiredApi` / `Provides` differs from the manifest `id` / `apiVersion` / `capabilities`. |
| `ApiIncompatible` | `PhysicsSdk.CheckCompatibility` on the loaded Info. |

Run-time stage (`Stage = Runtime`): `CreateThrew`, `InitializeThrew` (also covers `Reset` inside `Configure`). A `Step` that throws is not a catalog failure: `VehiclePhysicsAdapter` counts it as a rejected step (`Stats.StepExceptions`), and the existing policy (auto-reset every 0.1 s, fault latch after 2 resets, cleared by a teleport) applies. A `Reset` exception during an auto-reset or teleport is counted in `Stats.ResetExceptions`.

## Scripted reset check (`--reset-after <sim seconds>`, RG-027)

A test aid of the playground drive mode and the KN5 drive mode. After the given simulation time the game requests the same teleport as the R key (to the spawn pose), and `ResetInvariants.Evaluate` checks the result through a `ResetAuditPlugin` that sits between the adapter and the plugin (inside the HUD tap): one plugin `Reset`, no `Step` before it, zero velocity and zero `TimeS` at the `Reset`, one teleport applied, fault latch clear, no rejected step and no exception around it, and gear/RPM of the first step after the reset equal to the first step of the run (only when the plugin reports a gearbox). Without the argument no decorator exists, so the normal path is unchanged (0 B per fixed step). Headless test of the rule: section 12 of `tests/NightRacer.Physics.PluginHost.Tests`.

## Trust

First-party trusted DLLs only. The hash and the checks detect mistakes and corruption; they are not a signature or a sandbox. A loaded plugin is executable code with the game's rights. Managed `try/catch` in the seam and the adapter is error reporting, not isolation: a native crash, an endless loop, a stack overflow or malicious code in a plugin is not contained and can take the game down.

## Settings (`Settings/physics.default.json`, `UserData/physics.json`)

```json
{ "version": 1, "plugin": "arcade-u2", "handling": [ { "plugin": "sim-lite", "file": "my-sim-lite.json" } ] }
```

Layering works like the input, camera and HUD settings. The built-in defaults come first, then the shipped file (`StreamingAssets/Settings/physics.default.json`), then the user file next to the executable. A layer that is invalid (bad JSON, version not 1, `plugin` not an id, a `handling` entry without a `.json` file, a duplicate plugin) is rejected as a whole and logged once; the previous layer stays. A relative `handling[].file` resolves against `UserData/`.

Selection in the drive mode works as follows:
- `--plugin <id>` on the command line comes first; otherwise `plugin` from the settings applies.
- When that plugin is not offered, or its `Initialize`/`Reset` throws, the game falls back to the shipped default (`plugin` of the defaults layer, `arcade-u2`), then to the first offered plugin. A notice goes to the log and to the screen.
- With nothing offered, the drive refuses to start with the error box. The `--playground-report` file gets status `refused`, and a timed or batch run exits with code 3.

The test and smoke runners keep `--plugin <id>` with the `testrig` default. They do not fall back: a missing fixture is a reported error.

## Handling carrier (no SDK change)

Plugins still read the path of their handling JSON from `NIGHTRACER_HANDLING_JSON`, inside `Initialize` only. `VehiclePhysicsAdapter.Configure` wraps `Initialize` in `PhysicsPluginSource.BeginInitialize(plugin)`. That call sets the variable for this plugin and restores the previous value afterwards, so nothing leaks into other plugins or later runs.

The path comes from the first source that applies:
1. `--handling <file>`, which applies only to the plugin selected by `--plugin` or by the settings;
2. the user's `handling` entry for that plugin;
3. the manifest `config`;
4. none, in which case the plugin uses its compiled defaults.

The log names the source once per plugin and path. An SDK field for this, and a way for a plugin to report a rejected file to the host, are RG-028 proposals.

## Packaging (`tools/game-unity/package-plugins.ps1`)

```
package-plugins.ps1 -BuildOut <player folder> [-Ids dummy,testrig,arcade-u2,sim-lite] [-Clean] [-Stamp <text>]
```

The script builds each plugin in Release and runs the CLI `pack`. `pack` copies the DLL (and config) to `<BuildOut>/Plugins/Physics/<id>/` and writes `plugin.json` from the plugin's own `Info`, with the SHA-256 of the copied DLL. The CLI `validate` then runs the full loader on CoreCLR on each folder. `build-player.ps1` calls the script after `GameBuilder.Build` (`-NoPlugins` leaves the folder empty); so do the KN5 and camera `build-player.ps1`.

The CLI also works on its own:

```
dotnet NightRacer.Physics.PluginTool.dll validate <plugin folder | plugins root>   exit 0 valid, 1 rejected (prints the codes), 2 usage
dotnet NightRacer.Physics.PluginTool.dll hash <file>                              lower-case SHA-256 for "sha256"
dotnet NightRacer.Physics.PluginTool.dll pack --dll <file> --id <id> --name <name> --out <root> [--config <file>]
dotnet NightRacer.Physics.PluginTool.dll make-broken <root> --fixtures-dll <file> --sdk-dll <file> [--table <tsv>]   (RG-022 failure table)
```

`tools/plugin-manifest/validate.ps1 <folder>` is the short form of `validate`.

## Known limits

- A plugin assembly that loads but fails a later check stays loaded until the process ends (no unload). It is never instantiated after a load-stage failure (the probe of a `ConstructorThrew`/`InfoMismatch` plugin was instantiated once).
- Dependencies of a plugin other than the SDK and the framework are not resolved. A plugin is one DLL; an extra DLL in its folder is never loaded on purpose.
- `SdkIdentityMismatch` is covered by a pure test of the rule. No real plugin built against another SDK version exists to load.
