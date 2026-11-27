using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace NightRacer.Game
{
    [Serializable] public class PgRow { public string[] cells; }

    [Serializable]
    public class PgTable
    {
        public string name;
        public string[] columns;
        public List<PgRow> rows = new List<PgRow>();
        public void Add(params string[] cells) { rows.Add(new PgRow { cells = cells }); }
    }

    /// <summary>One entry of the generated marker list. RG-037 and later tickets read these to drive to a test element.</summary>
    [Serializable]
    public class PgMarkerRow
    {
        public string name, element, surface;
        public float x, y, z, yawDeg, pitchDeg;
    }

    /// <summary>One JSON report per test (schema nr-playground-test-1). Exit code of the process: 0 all passed, 1 a check failed, 2 refused data.</summary>
    [Serializable]
    public class PlaygroundReport
    {
        public string schema = "nr-playground-test-1";
        public string scenario, status = "running", error = "";
        public int exitCode;
        public string unityVersion, platform, scriptingBackend, sdkAssembly, plugin, layoutHash;
        public float hz, fixedDt;
        public List<PhysMetric> metrics = new List<PhysMetric>();
        public List<PhysCheck> checks = new List<PhysCheck>();
        public List<PgTable> tables = new List<PgTable>();
        public List<string> notes = new List<string>();
        public List<PgMarkerRow> markers = new List<PgMarkerRow>();

        public bool Check(string name, bool pass, string detail = "")
        {
            checks.Add(new PhysCheck { name = name, pass = pass, detail = detail });
            return pass;
        }

        public void Metric(string name, double value, string unit = "") { metrics.Add(new PhysMetric { name = name, value = value, unit = unit }); }

        public PgTable Table(string name, params string[] columns)
        {
            var t = new PgTable { name = name, columns = columns };
            tables.Add(t);
            return t;
        }

        public static string F(double v) { return v.ToString("G6", CultureInfo.InvariantCulture); }

        public void FillMarkers(PlaygroundSpec spec)
        {
            markers.Clear();
            foreach (PgMarker m in spec.Markers)
                markers.Add(new PgMarkerRow { name = m.Name, element = m.Element, surface = m.Surface, x = m.Position.x, y = m.Position.y, z = m.Position.z, yawDeg = m.YawDeg, pitchDeg = m.PitchDeg });
        }
    }
}
