# sim-lite physics plugin (RG-026)

Second, algorithmically different implementation of the physics SDK v1 contract (`IPhysicsPlugin`), plugin name `sim-lite`. It exists so that RG-028 can show that two different handling models are interchangeable behind the same contract. netstandard2.1, references the SDK only (no other plugin, no engine), allocation-free and deterministic in `Step`.

| File | Content |
|---|---|
| `SimLitePlugin.cs` | per-wheel loads, tyre, wheel-spin integration, assists, body forces |
| `Driveline.cs` | engine, clutch, gearbox (auto + manual edges, reverse convention) |
| `SimLiteParams.cs` | every number; defaults = field initialisers; `Validate` holds the ranges and cross-field rules |
| `SimLiteHandling.cs` | handling JSON (parse, canonical text, interim env carrier) |
| `MiniJson.cs` | strict JSON reader, a copy of the arcade-u2 one (plugins must not reference each other) |
| `handling.default.json` | canonical text of the defaults; a test keeps it equal to the compiled defaults |

Tests: `tests/NightRacer.Physics.Plugins.SimLite.Tests` (run by `scripts/test.ps1`). Harness results, limits derivation, comparison with arcade-u2 and the `Step` cost: `benchmarks/physics-harness/results/sim-lite/`.

## How it differs from arcade-u2

arcade-u2 shapes forces directly from the body velocity; sim-lite integrates state (wheel spin, slip-angle relaxation, clutch) and derives the forces from it.

| Subsystem | arcade-u2 | sim-lite | Why |
|---|---|---|---|
| Tyre force | lateral: grip curve of the slip angle; longitudinal: the drive/brake torque itself; both scaled down into a friction circle `|F| <= mu Fn` | one combined-slip curve: slip ratio and slip angle are each normalised by their peak value, combined into one slip magnitude, `F = D sin(C atan(B s))` split along the slip direction (Magic-Formula shape, no separate friction circle) | traction, braking and cornering trade off through the slip state, not through a cap |
| Load sensitivity | none (`mu` constant per axle) | `mu(Fz) = Mu0 (1 - LoadSensitivity (Fz - Fnom)/Fnom)` per wheel | load transfer changes the balance, as in a real car |
| Wheel spin | no state: the wheel always rolls; reported spin = speed / radius | integrated per wheel each step (backward Euler, 2 sub-steps, Newton on the tyre slope, a never-negative Jacobian), so spin-up and lock-up are real states | the RG-025 user feedback: at full lock, low speed and full power the revs must rise and the rear must step out |
| Driveline | rpm follows the road speed with a lag; launch rpm while slow | slipping / locked / open clutch; locked: the engine is slaved to the driven wheels and its inertia is reflected into them; slipping: engine at idle + throttle x (launch - idle), positive torque only | rpm and drive torque come out of the wheel state, not out of a filter |
| Gearbox | shift tables on engine rpm with light/full throttle thresholds | own thresholds decided on vehicle speed (wheelspin cannot cause an upshift), engage ramps after launch and shifts, downshift may skip gears | not a copy of the arcade-u2 tables |
| Assists | none (the friction circle caps everything) | ABS-lite and TC-lite cap brake and drive torque at the longitudinal force left after the lateral demand (friction ellipse), cut to 60 % once the wheel is past its peak; level 0 switches an assist off | without assists an integrated wheel locks or spins freely, which the tests show |
| Stability | yaw torque that damps the yaw rate above what the steering asks for (drift stabilisation) | no yaw torque: stability comes from the tyres (rear lateral stiffness x1.1, understeer gradient by construction) | the drift recovery is a property of the tyre model |
| Steering | rate-limited angle | first-order actuator (time constant) | different response, measured in step-steer |
| Suspension | spring-damper per wheel from one natural frequency | spring-damper per axle frequency (front 1.5 Hz, rear 1.7 Hz), bump stop | per-axle tuning affects load transfer |

Shared on purpose (the harness and the HUD expect it): gear numbering -1 R / 0 N / 1..n, `EngineRpm`, `GearboxTelemetry`, reverse by brake held at standstill (SDK v1 has no reverse request), ShiftUp/ShiftDown edges for manual shifts, drag and rolling resistance terms.

Cost: about 2 us per `Step` call on the i3-1215U under CoreCLR, about 8x arcade-u2, about 0.01 % of a 50 Hz frame (`results/sim-lite/step-cost-50hz.md`). Bounded work: 4 wheels x 2 sub-steps x 4 Newton iterations.

## Handling data

Plugin-owned JSON, same convention as arcade-u2: `schemaVersion` 1, optional `name`/`note`, sections `tyre`, `wheel`, `suspension`, `steering`, `engine`, `transmission`, `brakes`, `aero`; members are the `SimLiteParams` field names in camelCase. A file may be partial (omitted values keep the default); an unknown section or member, a wrong type or a value that fails `Validate` rejects the whole file, the plugin then runs on the compiled defaults and `HandlingError` holds the reason (not visible to the host: SDK proposal below).

Carrier (interim, RG-024 convention): the environment variable `NIGHTRACER_HANDLING_JSON`, read only in `SimLiteHandling.Load`, called from `Initialize`. The harness sets it with `--handling <file>`, the Unity launcher with `tools/game-unity/run-arcade.ps1 -Plugin sim-lite -Handling <file>`. RG-022 replaces the carrier in that one method. Regenerate the canonical file with `dotnet run --project tests/NightRacer.Physics.Plugins.SimLite.Tests -- --write-defaults src/NightRacer.Physics.Plugins.SimLite/handling.default.json`.

## Known limits

- ShiftDown (Q) cannot select reverse from first; reverse is only the brake-at-standstill convention (same as arcade-u2; an explicit gear request is an SDK proposal).
- No yaw stabilisation: the harness `drift-recovery` (mu 0.6, full power) recovers with the default TC level; behaviour with TC switched off in that scenario was not measured.
- The slip-angle relaxation and the wheel integration hold the car velocity fixed within a step; at 50 Hz this is stable for the reference car (tests at 50 and 100 Hz agree within 3 %), not proven for very light wheels or very low rates.

## SDK proposals (for RG-028)

1. Explicit gear request in `DriverInput` (R/N/1..n), so reverse is not a pedal convention and Q can select R.
2. A handling carrier in the contract (config path or blob handed to `Initialize`) plus a way to report a rejected file to the host.
3. A per-wheel spin / slip telemetry field in `VehicleTelemetry` (today only `WheelForce.SpinRateRadS` / `SlipRatio` carry it, per step) for HUD, audio (RG-035) and tyre smoke.
