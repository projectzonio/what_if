using System.Collections.Generic;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.Streaming;
using NightRacer.StreamingRuntime;
using UnityEngine;

namespace WhatIf.PlanetViewer
{
#if !NIGHTRACER_RETAIL
    public sealed partial class WhatIfRunner : NightRacer.AgentPort.IAgentHost
    {
        NightRacer.AgentPort.AgentPort agentPort;
        CameraRig agentRig;
        bool agentQuit, agentDrive;

        bool AgentQuitRequested { get { return agentQuit; } }

        bool AttachAgentPort()
        {
            if (!Has("--agent-port")) return true;
            string err;
            agentPort = NightRacer.AgentPort.AgentPort.Create(gameObject, this, Arg("--agent-port-transport", "auto"), SI("--agent-port-per-frame", 4), out err);
            if (agentPort == null) { Refuse("--agent-port: " + err); return false; }
            rep.notes.Add("RG-124 " + agentPort.Describe());
            Check("agent port opened", true, agentPort.Describe());
            return true;
        }

        void AgentPortFinish()
        {
            if (agentPort == null) return;
            rep.notes.Add("RG-124 " + agentPort.Summary());
            agentPort.Close();
        }

        string NightRacer.AgentPort.IAgentHost.RunKind { get { return Arg("--stream-run", "fly"); } }
        string NightRacer.AgentPort.IAgentHost.ReportDir { get { return reportDir; } }
        Camera NightRacer.AgentPort.IAgentHost.Camera { get { return cam; } }
        CameraRig NightRacer.AgentPort.IAgentHost.Rig { get { return agentRig != null ? agentRig : (cam != null ? cam.GetComponent<CameraRig>() : null); } }
        GameObject NightRacer.AgentPort.IAgentHost.Car { get { return car; } }
        VehiclePhysicsAdapter NightRacer.AgentPort.IAgentHost.Adapter { get { return adapter; } }
        StepInfo NightRacer.AgentPort.IAgentHost.LastStep { get { return LastStep; } }
        bool NightRacer.AgentPort.IAgentHost.CanDrive { get { return agentDrive; } }
        bool NightRacer.AgentPort.IAgentHost.CanQuit { get { string k = Arg("--stream-run", "fly"); return k == "agent" || k == "manual"; } }
        void NightRacer.AgentPort.IAgentHost.Quit() { agentQuit = true; }
        WorldGenMap NightRacer.AgentPort.IAgentHost.World { get { return null; } }
        int NightRacer.AgentPort.IAgentHost.LoadedSectors { get { return 0; } }
        IEnumerable<SectorId> NightRacer.AgentPort.IAgentHost.LoadedCells { get { return new SectorId[0]; } }
        string NightRacer.AgentPort.IAgentHost.CarCell { get { return null; } }
        string NightRacer.AgentPort.IAgentHost.SpawnNames { get { return "start"; } }
        void NightRacer.AgentPort.IAgentHost.PrepareView(Vector3 at) { }
        string NightRacer.AgentPort.IAgentHost.Surface(Collider c) { return "other"; }
        bool NightRacer.AgentPort.IAgentHost.SpawnPose(string name, out Vector3 pos, out Vector3 dir, out string error)
        {
            pos = dir = Vector3.zero;
            error = name == "start" ? "no route in this run" : "unknown spawn '" + name + "' (start)";
            return false;
        }
    }
#else
    public sealed partial class WhatIfRunner
    {
        bool AgentQuitRequested { get { return false; } }
        bool AttachAgentPort() { if (!Has("--agent-port")) return true; Refuse("--agent-port is compiled out of the retail build (NIGHTRACER_RETAIL, ADR-033)"); return false; }
        void AgentPortFinish() { }
    }
#endif
}
