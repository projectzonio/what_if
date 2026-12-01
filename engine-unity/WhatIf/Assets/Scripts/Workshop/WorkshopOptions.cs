using System;
using System.Globalization;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Command-line options of the Workshop client (WI-015).
    ///   --workshop-server &lt;url&gt;     server base address, default http://127.0.0.1:5280
    ///   --floor &lt;n&gt;                 spawn floor (default 0), always at the landing of elevator e1
    ///   --workshop-building &lt;id&gt;    building id, default building.skyscraper.v0
    ///   --workshop-demo &lt;dir&gt;       automatic walk: screenshots of floor 0, 5, 107 into dir, then quit (evidence)
    ///   --workshop-measure &lt;dir&gt;    frame-time measurement: --workshop-measure-seconds (default 60) at floor 0 and at floor 5, JSON into dir, then quit
    ///   --workshop-measure-seconds &lt;s&gt;
    ///   --workshop-shot &lt;dir&gt;       one screenshot of the current screen after ~2 s (error screen evidence), then quit
    ///   --oracle-scenario &lt;json&gt;   WI-055 outcome oracle along the player's path (tools/whatif-workshop/oracle/*.json); the client stays in
    ///                                player mode (locked cursor, input on), runs the steps, writes oracle-client.json + oracle-final.png, quits 0/1/3
    ///   --oracle-out &lt;dir&gt;          where the oracle writes its files (default: directory of -logFile)
    ///   --oracle-server-log &lt;file&gt;  server-requests.log for expect checks "serverLog~..."
    ///   --oracle-mutant &lt;name&gt;      deliberately broken handler to prove the oracle can fail (create-no-listener | cover-build-panel)
    ///   --workshop-ui-log &lt;file&gt;    UI action log (default: next to -logFile as &lt;name&gt;.ui.log; never persistentDataPath)
    ///   --workshop-log-level &lt;lvl&gt;  debug|info|warn|error for the UI log (default info)
    /// </summary>
    public sealed class WorkshopOptions
    {
        public string Server = "http://127.0.0.1:5280";
        public string BuildingId = "building.skyscraper.v0";
        public int SpawnFloor;
        public string DemoDir;
        public string MeasureDir;
        public float MeasureSeconds = 60f;
        public string ShotDir;
        public string Reality1TestDir;
        public string Reality1AssemblyDir;
        public string ZonioDashboardUrl;
        public string OracleScenario;
        public string OracleOut;
        public string OracleServerLog;
        public string OracleMutant;
        public string PlayerLogFile;

        public static WorkshopOptions Parse(string[] args)
        {
            var o = new WorkshopOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "--workshop-server": if (next != null) o.Server = next.TrimEnd('/'); break;
                    case "--workshop-building": if (next != null) o.BuildingId = next; break;
                    case "--floor": if (next != null && int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) o.SpawnFloor = f; break;
                    case "--workshop-demo": o.DemoDir = next; break;
                    case "--workshop-measure": o.MeasureDir = next; break;
                    case "--workshop-measure-seconds": if (next != null && float.TryParse(next, NumberStyles.Float, CultureInfo.InvariantCulture, out float s)) o.MeasureSeconds = s; break;
                    case "--workshop-shot": o.ShotDir = next; break;
                    case "--workshop-reality1-test": o.Reality1TestDir = next; break;
                    case "--workshop-reality1-assembly": o.Reality1AssemblyDir = next; break;
                    case "--zonio-dashboard-url": o.ZonioDashboardUrl = next; break;
                    case "--oracle-scenario": o.OracleScenario = next; break;
                    case "--oracle-out": o.OracleOut = next; break;
                    case "--oracle-server-log": o.OracleServerLog = next; break;
                    case "--oracle-mutant": o.OracleMutant = next; break;
                    case "-logFile": o.PlayerLogFile = next; break;
                }
            }
            return o;
        }

        public string WebSocketUrl
        {
            get
            {
                string s = Server;
                if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = "wss://" + s.Substring(8);
                else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = "ws://" + s.Substring(7);
                return s + "/v0/events";
            }
        }
    }
}
