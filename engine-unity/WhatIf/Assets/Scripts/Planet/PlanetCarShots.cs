using System.Collections;
using System.IO;
using NightRacer.Game;
using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Kn5Test
{
    // RG-192 rework 1: scripted chase-camera shots with the car (the KN5 car when --car-kn5 is given) for the side-by-side with Gunsai.
    //   --stream-run manual --planet-spawn p2road --planet-script chase [--planet-shot-w 1920]: the car stands on the spawn, shot "c1-rest"; 2.5 s of gentle throttle, shot "c2-roll"; the run then ends.
    public sealed partial class Kn5TestRunner
    {
        IEnumerator PlanetChaseScript()
        {
            string dir = Path.Combine(reportDir, "shots-" + series); Directory.CreateDirectory(dir);
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            string sp = Arg("--planet-spawn", "p1");
            shotW = (int)SF("--planet-shot-w", 960f); shotH = shotW * 9 / 16;
            yield return PlayerWait(6f);
            yield return PlanetWalkShot(dir, "c1-rest-" + sp);
            float t = 0; while (t < 2.5f && !AgentQuitRequested) { adapter.Input = new DriverInput { Throttle = 0.6f }; yield return null; t += Time.unscaledDeltaTime; }
            adapter.Input = default(DriverInput);
            yield return PlanetWalkShot(dir, "c2-roll-" + sp);
            prep.rows.Add("chase shots at " + sp + " in " + dir + ", car visual " + (car != null && car.GetComponent<Kn5CarVisual>() != null ? "present" : "absent"));
            walkDone = true;
        }
    }
}
