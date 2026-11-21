# What If · NightRacer planet demo

Copy the entire demo folder to a writable directory on a Windows x64 PC and double-click **Start-Demo.cmd**. The demo starts in orbit, descends to the city and gives you control of the car as the streets finish loading.

| Control | Action |
| --- | --- |
| W / S / A / D | Accelerate, brake or reverse, steer |
| C / gamepad Y | Cycle camera (chase, bumper, free-look, cockpit) |
| Mouse / Z / X / I / K / right stick | Free-look orbit (in free-look camera mode) |
| F | Leave the car. Press F nearby to get back in. |
| W / A / S / D and mouse | Walk and look around |
| 1 / 2 / 3 / 4 | Move to the city, coast, forest or forest road by a tile border |
| O | Return to orbit and repeat the descent to the city |
| H | Toggle demo captions |
| N / J | Open the car map / jump to a selected waypoint |
| R | Return to the driving checkpoint |
| Esc | Exit the demo |

For the scripted tour and six screenshots, run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\demo.ps1 -Check` from this folder. The player writes reports and JPEGs to `Runtime/Reports` and its writable map cache to `Runtime/RoadMapCache`.

`manifest.csv` lists the shipped files, byte sizes and SHA-256 hashes. The Unity Windows/Mono player contains the original car, the procedural planet and the first-party physics host. `Plugins/Physics` contains the first-party Arcade U2 driving plugin. `RoadMapBundle` contains precomputed V1 seed 1 map data. The CC0 texture and vegetation sources and licence evidence are documented in each `Content/CC0` asset folder. Seasonal meadow grass uses the original What If rig and the CC0 sources listed in its runtime manifest under `Content/Seasonal`.
