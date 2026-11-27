using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-037: the in-game physics plugin choice of the drive mode. F4 picks the next offered plugin and saves it as the user setting
    /// (UserData/physics.json, the same file the settings layer already reads); the switch takes effect at the next manual reset (R): the drive
    /// is then restarted from the spawn pad with the new plugin. The on-screen hint is a PgNoticeBox, added only after a key press (no OnGUI cost otherwise).
    /// </summary>
    public sealed class PgPluginSwitch : MonoBehaviour
    {
        public const KeyCode CycleKey = KeyCode.F4;
        /// <summary>Test fixtures that ship in the player folder for the regression runners; they are not a driving choice.</summary>
        static readonly HashSet<string> Fixtures = new HashSet<string>(StringComparer.Ordinal) { "dummy", "testrig", "dummy-3", "probe" };

        public string Current;
        public string Pending;
        public Func<int> ResetCount;
        public Action<string> Restart;
        int _resets;
        float _t0, _demoAt;
        int _demoStage;
        string _saveError = "";

        /// <summary>The next driving choice after <paramref name="current"/> in the offered order (wraps; null when there is nothing to choose from).</summary>
        public static string Next(IList<string> offered, string current)
        {
            var ids = new List<string>();
            foreach (string id in offered) if (!Fixtures.Contains(id)) ids.Add(id);
            if (ids.Count == 0) return null;
            int i = ids.IndexOf(current);
            return ids[(i + 1) % ids.Count];
        }

        public void Init(string current, Func<int> resetCount, Action<string> restart)
        {
            Current = current; Pending = current; ResetCount = resetCount; Restart = restart;
            _resets = resetCount();
            _t0 = Time.realtimeSinceStartup;
            // test aid `--plugin-switch-demo <s>`: the F4 cycle at s seconds and the reset 2 s later, to prove the switch in a headless-input player run
            if (!float.TryParse(PlaygroundGame.Arg("--plugin-switch-demo", "0"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _demoAt)) _demoAt = 0f;
            if (PhysicsPluginSource.SessionPlugin != null) _demoAt = 0f;   // after the switch the demo is over (no endless reloads)
        }

        void Update()
        {
            float age = Time.realtimeSinceStartup - _t0;
            bool demoCycle = _demoAt > 0f && _demoStage == 0 && age > _demoAt;
            bool demoReset = _demoAt > 0f && _demoStage == 1 && age > _demoAt + 2f;
            if (demoCycle) _demoStage = 1;
            if (demoReset) { _demoStage = 2; if (Pending != Current) { string go = Pending; Pending = Current; Restart(go); return; } }
            if (UnityEngine.Input.GetKeyDown(CycleKey) || demoCycle)
            {
                string next = Next(PhysicsPluginSource.Catalog.OfferedIds(), Pending);
                if (next != null && next != Pending)
                {
                    Pending = next;
                    _saveError = PhysicsSettingsLoader.SaveUserPlugin(Pending);
                    if (_saveError.Length > 0) Debug.LogWarning("[NightRacer] physics setting not saved: " + _saveError);
                    string hint = "physics: " + Current + " -> " + Pending + " after reset (R)" + (_saveError.Length > 0 ? " [not saved: " + _saveError + "]" : "");
                    Debug.Log("[NightRacer] " + hint);
                    PgNoticeBox old = GetComponent<PgNoticeBox>();
                    if (old != null) Destroy(old);
                    gameObject.AddComponent<PgNoticeBox>().Message = hint;
                }
            }
            int n = ResetCount();
            if (n != _resets)
            {
                _resets = n;
                if (Pending != Current) { string go = Pending; Pending = Current; Restart(go); }
            }
        }
    }
}
