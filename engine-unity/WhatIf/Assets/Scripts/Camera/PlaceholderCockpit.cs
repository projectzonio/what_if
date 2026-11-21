using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NightRacer.Game
{
    /// <summary>Original interior trim for the placeholder car. The exterior glazing is one-sided,
    /// so the road is visible from the cabin and the interior frame marks the windshield opening.</summary>
    sealed class PlaceholderCockpit
    {
        readonly GameObject _trim;
        readonly Mesh _mesh;

        PlaceholderCockpit(GameObject trim, Mesh mesh)
        {
            _trim = trim;
            _mesh = mesh;
        }

        public static PlaceholderCockpit Create(Transform car, Renderer body)
        {
            Material trim = null;
            foreach (Material material in body.sharedMaterials)
            {
                if (material != null && material.name == "trim_dark") { trim = material; break; }
            }
            if (trim == null) return null;

            var vertices = new List<Vector3>();
            var indices = new List<int>();
            void Box(Vector3 center, Vector3 size, Quaternion rotation)
            {
                // Separate vertices on each face for the flat-shaded trim.
                Face(Vector3.right, Vector3.up, Vector3.forward);
                Face(Vector3.left, Vector3.up, Vector3.back);
                Face(Vector3.up, Vector3.forward, Vector3.right);
                Face(Vector3.down, Vector3.back, Vector3.right);
                Face(Vector3.forward, Vector3.right, Vector3.up);
                Face(Vector3.back, Vector3.left, Vector3.up);

                void Face(Vector3 normal, Vector3 u, Vector3 v)
                {
                    int index = vertices.Count;
                    Vector3 Corner(Vector3 p) => center + rotation * Vector3.Scale(size * 0.5f, p);
                    vertices.Add(Corner(normal - u - v));
                    vertices.Add(Corner(normal + u - v));
                    vertices.Add(Corner(normal + u + v));
                    vertices.Add(Corner(normal - u + v));
                    indices.Add(index); indices.Add(index + 1); indices.Add(index + 2);
                    indices.Add(index); indices.Add(index + 2); indices.Add(index + 3);
                }
            }

            void Beam(Vector3 from, Vector3 to, float width, float depth)
            {
                Vector3 direction = to - from;
                Box((from + to) * 0.5f, new Vector3(width, depth, direction.magnitude + 0.007f),
                    Quaternion.LookRotation(direction, Vector3.up));
            }

            // Full-width dashboard & front cowl (closes gap at CAB_Z1 = 1.00) and instrument binnacle
            Box(new Vector3(0f, 0.875f, 0.76f), new Vector3(1.56f, 0.15f, 0.56f), Quaternion.identity);
            Box(new Vector3(-0.34f, 0.96f, 0.61f), new Vector3(0.33f, 0.10f, 0.19f), Quaternion.identity);

            // Solid roof / headliner and deeper windshield sunvisor / header strip (zero sky above header up to 72 deg FOV)
            Box(new Vector3(0f, 1.28f, -0.245f), new Vector3(1.28f, 0.06f, 1.41f), Quaternion.identity);
            Box(new Vector3(0f, 1.245f, 0.435f), new Vector3(1.24f, 0.09f, 0.17f), Quaternion.identity);

            // A-pillars, side cantrails (roof rails), B-pillars, interior door panels, and rear cabin bulkhead
            for (int side = -1; side <= 1; side += 2)
            {
                Beam(new Vector3(side * 0.63f, 0.94f, 0.95f), new Vector3(side * 0.56f, 1.26f, 0.39f), 0.055f, 0.06f);
                Box(new Vector3(side * 0.61f, 1.255f, -0.205f), new Vector3(0.08f, 0.07f, 1.29f), Quaternion.identity);
                Box(new Vector3(side * 0.64f, 1.08f, -0.75f), new Vector3(0.07f, 0.36f, 0.09f), Quaternion.identity);
                Box(new Vector3(side * 0.74f, 0.86f, 0.065f), new Vector3(0.20f, 0.16f, 1.83f), Quaternion.identity);
            }
            Box(new Vector3(0f, 1.09f, -0.90f), new Vector3(1.36f, 0.38f, 0.08f), Quaternion.identity);

            var hub = new Vector3(-0.34f, 0.93f, 0.39f);
            Box(hub, new Vector3(0.14f, 0.08f, 0.055f), Quaternion.identity);
            Beam(hub + Vector3.left * 0.155f, hub + Vector3.right * 0.155f, 0.035f, 0.025f);
            Vector3 Rim(float angle) => hub + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * 0.16f;
            const int rimSegments = 20;
            for (int i = 0; i < rimSegments; i++)
                Beam(Rim(i * 2f * Mathf.PI / rimSegments), Rim((i + 1) * 2f * Mathf.PI / rimSegments), 0.029f, 0.028f);

            var mesh = new Mesh { name = "Placeholder cockpit trim" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            var root = new GameObject("Cockpit trim");
            root.layer = body.gameObject.layer;
            root.transform.SetParent(car, false);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = trim;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return new PlaceholderCockpit(root, mesh);
        }

        public void SetVisible(bool visible)
        {
            if (_trim != null && _trim.activeSelf != visible) _trim.SetActive(visible);
        }

        public void Dispose()
        {
            Object.Destroy(_trim);
            Object.Destroy(_mesh);
        }
    }
}
