using System.Collections.Generic;
using UnityEngine;

namespace NightRacer.GraphicsLab
{
    // Adapter isolating GraphicsLab from scene-specific world implementations (KN5 vs WhatIf planet).
    public interface ILabWorld
    {
        bool HasRoute { get; }
        float RouteLengthM { get; }
        bool RouteClosed { get; }
        float WalkSpeedMs { get; }
        void SampleRoute(float s, out Vector3 pos, out Vector3 dir);

        void CaptureOriginal(Transform trackRoot, Transform car);
        string Apply(GraphicsLabConfig cfg, Light sun, Camera cam);
        void ReadState(GraphicsLabState state, Light sun, Camera cam);
        void Restore(List<string> diff);

        void StartCounters(Transform trackRoot, int capacity);
        void SampleCounters();
        void SampleCounterRenderers(float atS);
        LabRenderCountersReport FinishCounters();
    }
}
