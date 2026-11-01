using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NightRacer.GraphicsLab
{
    // --graphics-lab-selftest: settings validation and restoration in the exported player (not a screenshot pixel test):
    //   1. a table of bad presets, each must be refused by the parser/validator with THIS player's capabilities;
    //   2. the given preset was applied and read back without a mismatch (checked by Run before this coroutine);
    //   3. Restore() puts every touched value back: the read-back state equals the state captured before apply, the active pipeline is the original asset
    //      and the project URP asset fingerprint is unchanged (the clone never wrote through).
    public sealed partial class GraphicsLabSession
    {
        const string Head = "{\"schema\":\"nightracer.graphics-lab.v1\",\"name\":\"bad\"";

        static readonly string[,] BadPresets =
        {
            { "unknown key", Head + ",\"bloom\":true}" },
            { "wrong schema", "{\"schema\":\"nightracer.graphics-lab.v0\",\"name\":\"bad\"}" },
            { "missing name", "{\"schema\":\"nightracer.graphics-lab.v1\"}" },
            { "duplicate key", Head + ",\"msaa\":2,\"msaa\":4}" },
            { "nested object", Head + ",\"shadows\":{\"mode\":\"hard\"}}" },
            { "null value", Head + ",\"msaa\":null}" },
            { "wrong type", Head + ",\"msaa\":\"4\"}" },
            { "msaa 3", Head + ",\"msaa\":3}" },
            { "msaa 16", Head + ",\"msaa\":16}" },
            { "shadow resolution 4096", Head + ",\"shadowResolution\":4096}" },
            { "shadow distance 1000", Head + ",\"shadowDistance\":1000}" },
            { "cascades 3", Head + ",\"shadowCascades\":3}" },
            { "cascade 2 split 0.95", Head + ",\"shadowCascades\":2,\"shadowCascade2Split\":0.95}" },   // RG-111
            { "render scale 3", Head + ",\"renderScale\":3}" },
            { "aniso 3", Head + ",\"anisoTrack\":3}" },
            { "texture profile ultra", Head + ",\"textureCar\":\"ultra\"}" },
            { "frame cap with vsync", Head + ",\"vsync\":1,\"frameCap\":60}" },
            { "shadows without light", Head + ",\"light\":false,\"shadows\":\"hard\"}" },
            { "sky dome", Head + ",\"sky\":\"dome\"}" },   // RG-083
            { "sun pitch 120", Head + ",\"sunPitch\":120}" },
            { "sun colour not hex", Head + ",\"sunColor\":\"orange\"}" },
            { "fog distance without fog", Head + ",\"fogDistance\":500}" },
            { "fxaa (capability)", Head + ",\"postAA\":\"fxaa\"}" },
            { "smaa (capability)", Head + ",\"postAA\":\"smaa\"}" },
            { "post-processing on (capability)", Head + ",\"postProcessing\":\"on\"}" },
            { "hdr (capability)", Head + ",\"hdr\":true}" },
            { "trailing content", Head + "} x" },
        };

        IEnumerator SelfTest()
        {
            var st = new SelfTestReport();
            report.selftest = st;
            int refused = 0, cases = BadPresets.GetLength(0);
            for (int i = 0; i < cases; i++)
            {
                var errors = new List<string>();
                GraphicsLabConfig c = GraphicsLabConfig.Parse(BadPresets[i, 1], caps, errors);
                // a capability case is only a valid test while the player really lacks the capability; otherwise it is reported, not counted as refused
                var rc = new RefusalCase { name = BadPresets[i, 0], json = BadPresets[i, 1], refused = c == null && errors.Count > 0, firstError = errors.Count > 0 ? errors[0] : "(accepted)" };
                st.refusals.Add(rc);
                if (rc.refused) refused++;
            }
            ctx.AddCheck("graphics lab selftest: bad presets refused", refused == cases, refused + " of " + cases + " refused");
            st.applyMismatches = cfg.Mismatches(ReadState()).ToArray();
            yield return null;

            List<string> diff = Restore();
            yield return null; yield return null;
            st.afterRestore = ReadState();
            string before = JsonUtility.ToJson(original.state), after = JsonUtility.ToJson(st.afterRestore);
            st.stateRestoredExactly = before == after;
            if (!st.stateRestoredExactly) diff.Add("read-back state differs: before " + before + " after " + after);
            st.restoreDifferences = diff.ToArray();
            ctx.AddCheck("graphics lab selftest: preset applied and read back", st.applyMismatches.Length == 0, st.applyMismatches.Length == 0 ? cfg.name : string.Join(" | ", st.applyMismatches));
            ctx.AddCheck("graphics lab selftest: restore returns every value and leaves the project URP asset unchanged", diff.Count == 0, diff.Count == 0 ? "state identical to before apply, pipeline " + st.afterRestore.pipelineAsset : string.Join(" | ", diff));
            report.status = refused == cases && st.applyMismatches.Length == 0 && diff.Count == 0 ? "pass" : "fail";
        }
    }
}
