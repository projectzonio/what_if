using UnityEngine;

namespace WhatIf.PlanetViewer
{
    // Shared opaque URP Lit material factory backed by Resources/Planet/WhatIf_Opaque.
    public static class WhatIfMaterial
    {
        static Material templateMat;

        public static Material Opaque(string name = null)
        {
            if (templateMat == null)
                templateMat = Resources.Load<Material>("Planet/WhatIf_Opaque");

            Material m;
            if (templateMat != null)
            {
                m = new Material(templateMat);
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");
                m = new Material(sh);
            }
            if (!string.IsNullOrEmpty(name))
                m.name = name;
            return m;
        }
    }
}
