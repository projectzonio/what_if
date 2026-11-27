using UnityEngine;

namespace WhatIf.PlanetViewer
{
    // Planet and scatter shaders read _WiFogMode instead of Unity built-in FOG_* variants (stripped at build time when scene fog starts off).
    public sealed class WhatIfFogSync : MonoBehaviour
    {
        static readonly int FogModeId = Shader.PropertyToID("_WiFogMode");
        static WhatIfFogSync instance;

        public static void Ensure()
        {
            if (instance != null) return;
            var go = new GameObject("WhatIfFogSync") { hideFlags = HideFlags.HideAndDontSave };
            instance = go.AddComponent<WhatIfFogSync>();
            instance.Apply();
        }

        void Update() { Apply(); }

        void Apply()
        {
            float m = !RenderSettings.fog ? 0f
                : RenderSettings.fogMode == FogMode.Linear ? 1f
                : RenderSettings.fogMode == FogMode.Exponential ? 2f : 3f;
            Shader.SetGlobalFloat(FogModeId, m);
        }
    }
}
