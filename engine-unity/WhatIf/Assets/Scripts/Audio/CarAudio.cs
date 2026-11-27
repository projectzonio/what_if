using System;
using System.Globalization;
using System.IO;
using System.Text;
using NightRacer.Audio;
using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-035 Unity layer of the car audio. A telemetry CONSUMER only: it reads the same read-only <see cref="HudTelemetryTap"/> as the HUD (and the nitro state
    /// of <see cref="NitroDrive"/>) and never feeds anything back into the simulation. The mixing lives in NightRacer.Audio (engine-neutral); this component
    ///  - picks the voice: the recorded-sample mixer when the selected car has a readable PCM16 bank (<see cref="CarBankLocator"/>, local test material, ADR-023),
    ///    otherwise the procedural synthesis (the only sound allowed in anything shared); an unsupported or encrypted bank is reported and falls back, never worked around;
    ///  - maps tap telemetry to <see cref="AudioTelemetry"/> once per frame and publishes it through a lock-free mailbox,
    ///  - plays through <c>OnAudioFilterRead</c> on one AudioSource (a silent looping clip drives it): the callback runs once per DSP buffer, so the sound is
    ///    one buffer behind the published parameters (round 1 used a streamed clip whose read-ahead added a delay on top),
    ///  - handles the keys (F11 mute, F9 / F10 volume) and the run flags, and writes the smoke evidence (`--audio-report &lt;dir&gt;`): a 10 Hz telemetry/parameter CSV
    ///    and audio-summary-&lt;plugin&gt;-&lt;on|off&gt;.json with the callback metrics, the publish-to-callback delay, the rpm tracking error and the frame-time percentiles.
    /// Flags: `--no-audio` (nothing is created except the frame recorder when a report is requested; the A/B switch), `--audio-volume &lt;0..1&gt;`,
    /// `--audio-report &lt;dir&gt;`, `--audio-bank &lt;file&gt;`, `--audio-engine &lt;id&gt;` (e.g. C30A, C32B), `--audio-skid &lt;sample name&gt;`, `--audio-procedural`
    /// (force the fallback voice), `--audio-view int` (interior recordings when the engine has them), `--quality &lt;name&gt;` (measurement aid).
    /// </summary>
    public sealed class CarAudio : MonoBehaviour
    {
        const int MaxFrameSamples = 200000;
        const int WarmUpFrames = 120;

        HudTelemetryTap _tap;
        Rigidbody _rb;
        NitroDrive _nitro;
        string _plugin = "";
        SynthMailbox _mailbox;
        CarAudioControl _control;
        ICarVoice _voice;
        AudioSource _source;
        AudioClip _silence;
        int _sampleRate;
        bool _noAudio, _warnedFallback, _quitDone;
        float _volume = 0.8f;
        string _voiceKind = "off", _bankNote = "", _engineId = "";
        string _notes = "";
        SampleCarMixer _samples;

        // report
        string _reportDir = "";
        StringBuilder _csv;
        float _nextLog, _t0;
        float[] _frames;
        int _frameCount;
        double _n, _sr, _sh, _srr, _shh, _srh;                       // telemetry rpm <-> voice rpm correlation sums
        double _errSum; long _errN; float[] _err = new float[20000]; int _errCount;   // |telemetry rpm - voice rpm| per frame
        double _ageSum, _ageMax; long _ageN;                          // time since the last fixed step when the snapshot was published
        double _skidHighSum, _skidLowSum; long _skidHighN, _skidLowN;
        float _rpmMin = float.MaxValue, _rpmMax, _skidMax;
        int _shifts, _lastGearSeen = int.MinValue;
        bool _hasGearboxSeen;

        public bool Active => _voice != null;
        public SynthParams Last => _control != null ? _control.Last : default;

        static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }
        static bool HasArg(string name) { return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0; }

        /// <summary>The ONE place where a car gets its audio. <paramref name="tap"/> may be null (the voice then runs speed-only from the rigidbody and says so once);
        /// <paramref name="profile"/> gives idle / redline (null = defaults); <paramref name="nitro"/> may be null.</summary>
        public static CarAudio Attach(GameObject host, HudTelemetryTap tap, Rigidbody rb, string pluginId, VehicleProfile profile, NitroDrive nitro)
        {
            CarAudio a = host.AddComponent<CarAudio>();
            a._tap = tap; a._rb = rb; a._plugin = pluginId ?? ""; a._nitro = nitro;
            a.Init(profile);
            return a;
        }

        void Init(VehicleProfile profile)
        {
            _noAudio = HasArg("--no-audio");
            _reportDir = Arg("--audio-report", "");
            float vol;
            if (float.TryParse(Arg("--audio-volume", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out vol)) _volume = Mathf.Clamp01(vol);
            if (_reportDir.Length > 0)
            {
                _reportDir = Path.GetFullPath(_reportDir);
                Directory.CreateDirectory(_reportDir);
                _frames = new float[MaxFrameSamples];
                _csv = new StringBuilder(64 * 1024);
                _csv.AppendLine("t_s,speed_mps,rpm,gear,throttle,slip_ratio,slip_angle_rad,voice_rpm,load,skid,shift_counter,nitro,tap_age_ms,low_clip,speed_fallback");
            }
            string q = Arg("--quality", "");
            if (q.Length > 0)
            {
                int qi = Array.IndexOf(QualitySettings.names, q);
                if (qi >= 0) QualitySettings.SetQualityLevel(qi, true); else Debug.LogWarning("[NightRacer] audio: unknown --quality " + q);
            }
            _t0 = Time.realtimeSinceStartup;
            if (_noAudio) { Debug.Log("[NightRacer] audio: disabled by --no-audio"); return; }

            _mailbox = new SynthMailbox();
            float idle = 0f, redline = 0f;
            if (profile != null && profile.Handling != null && profile.Handling.engine != null) { idle = profile.Handling.engine.idleRpm; redline = profile.Handling.engine.redlineRpm; }
            _control = new CarAudioControl(_mailbox, idle, redline);
            if (!(idle > 100f && redline > idle * 1.5f && redline < 30000f)) { idle = AudioMapping.IdleRpm; redline = AudioMapping.RedlineRpm; }
            _sampleRate = AudioSettings.outputSampleRate;

            _voice = null;
            if (!HasArg("--audio-procedural")) _voice = TryCreateSamples(idle, redline);
            if (_voice == null)
            {
                _voice = new CarAudioMixer(_sampleRate, _mailbox) { MasterVolume = _volume };
                _voiceKind = "procedural";
            }
            _voice.MasterVolume = _volume;

            if (FindFirstObjectByType<AudioListener>() == null)
            {
                Camera cam = Camera.main;
                (cam != null ? cam.gameObject : gameObject).AddComponent<AudioListener>();
            }
            // one voice per car: OnAudioFilterRead runs the mixer once per DSP buffer on the audio thread (no allocation, no lock, see Fill); the looping clip is silence
            _silence = AudioClip.Create("nr-car-audio-silence", _sampleRate, 1, _sampleRate, false);
            _source = gameObject.AddComponent<AudioSource>();
            _source.clip = _silence; _source.loop = true; _source.playOnAwake = false;
            _source.spatialBlend = 0f; _source.dopplerLevel = 0f; _source.priority = 0; _source.volume = 1f;
            _source.Play();
            AudioConfiguration cfg = AudioSettings.GetConfiguration();
            Debug.Log("[NightRacer] audio: " + _voiceKind + (_engineId.Length > 0 ? " " + _engineId : "") + " voice on, " + _sampleRate + " Hz, DSP buffer " + cfg.dspBufferSize + ", voices " + cfg.numRealVoices
                + ", volume " + _volume.ToString("0.00", CultureInfo.InvariantCulture) + ", idle/redline " + idle.ToString("0", CultureInfo.InvariantCulture) + "/" + redline.ToString("0", CultureInfo.InvariantCulture)
                + (_bankNote.Length > 0 ? "; " + _bankNote : "") + " (F11 mute, F9/F10 volume)");
        }

        /// <summary>The recorded-sample voice, or null (and a logged reason) when there is no usable bank.</summary>
        ICarVoice TryCreateSamples(float idle, float redline)
        {
            string path = CarBankLocator.Find(out string how);
            if (path == null) { _bankNote = "no bank: " + how; Debug.Log("[NightRacer] audio: " + _bankNote + "; procedural voice"); return null; }
            try
            {
                float t0 = Time.realtimeSinceStartup;
                using (FileStream fs = File.OpenRead(path))
                {
                    Fsb5Bank bank = Fsb5Bank.Open(fs);
                    if (!bank.Ok)
                    {
                        _bankNote = "bank " + Path.GetFileName(path) + " not used: " + bank.Status + " (" + bank.Detail + ")";
                        Debug.LogWarning("[NightRacer] audio: " + _bankNote + "; procedural voice (nothing is decrypted or converted)");
                        return null;
                    }
                    string reqEngine = Arg("--audio-engine", "");
                    CarSamples set = CarSamples.Load(bank, CarBankLocator.CarId, reqEngine.Length > 0 ? reqEngine : null, Arg("--audio-skid", ""), out string why);
                    if (set == null)
                    {
                        _bankNote = "bank " + Path.GetFileName(path) + " has no usable engine set: " + why;
                        Debug.LogWarning("[NightRacer] audio: " + _bankNote + "; procedural voice");
                        return null;
                    }
                    _engineId = set.EngineId;
                    _notes = string.Join("; ", set.Notes);
                    _samples = new SampleCarMixer(_sampleRate, _mailbox, set, idle, redline, Arg("--audio-view", "ext") == "int") { MasterVolume = _volume };
                    _voiceKind = "samples";
                    _bankNote = "bank " + Path.GetFileName(path) + " (" + how + "), engine " + set.EngineId + ": " + set.OnExt.Clips.Length + "+" + set.OffExt.Clips.Length + " exterior layers, loaded in "
                        + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("0", CultureInfo.InvariantCulture) + " ms" + (_notes.Length > 0 ? "; " + _notes : "");
                    return _samples;
                }
            }
            catch (Exception e)
            {
                _bankNote = "bank " + Path.GetFileName(path) + " failed: " + e.GetType().Name + " " + e.Message;
                Debug.LogWarning("[NightRacer] audio: " + _bankNote + "; procedural voice");
                _samples = null;
                return null;
            }
        }

        // Audio thread. Must not touch any Unity API, allocate, or lock.
        void OnAudioFilterRead(float[] data, int channels)
        {
            ICarVoice v = _voice;
            if (v == null || channels <= 0) return;
            try { v.FillTimed(data, 0, data.Length / channels, channels); }
            catch (Exception) { Array.Clear(data, 0, data.Length); }
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (_frames != null && Time.frameCount > WarmUpFrames && _frameCount < _frames.Length) _frames[_frameCount++] = dt;
            if (_voice == null) return;

            if (UnityEngine.Input.GetKeyDown(KeyCode.F11)) { _voice.Muted = !_voice.Muted; Debug.Log("[NightRacer] audio: " + (_voice.Muted ? "muted" : "unmuted")); }
            if (UnityEngine.Input.GetKeyDown(KeyCode.F9)) SetVolume(_volume - 0.1f);
            if (UnityEngine.Input.GetKeyDown(KeyCode.F10)) SetVolume(_volume + 0.1f);

            var t = new AudioTelemetry();
            if (_tap != null && _tap.HasTelemetry)
            {
                VehicleTel(out t);
                if (!_tap.HasGearbox && !_warnedFallback)
                {
                    _warnedFallback = true;
                    Debug.Log("[NightRacer] audio: plugin has no gearbox telemetry, speed-derived engine sound");
                }
            }
            else
            {
                if (!_warnedFallback) { _warnedFallback = true; Debug.Log("[NightRacer] audio: no telemetry tap / telemetry capability, speed-only engine sound"); }
                t.SpeedMps = _rb != null ? _rb.linearVelocity.magnitude : 0f;
                t.Throttle = 0.5f;
            }
            t.Nitro = _nitro != null && _nitro.LastBoost > 0.01f;
            _control.Update(in t);
            if (_csv != null) Log(in t);
        }

        void VehicleTel(out AudioTelemetry t)
        {
            NightRacer.Physics.VehicleTelemetry v = _tap.Telemetry;
            float ratio = 0f, angle = 0f;
            int n = _tap.Wheels;
            for (int i = 0; i < n; i++)
            {
                float r = Mathf.Abs(_tap.SlipRatio[i]), a = Mathf.Abs(_tap.SlipAngleRad[i]);
                if (r > ratio) ratio = r;
                if (a > angle) angle = a;
            }
            t = new AudioTelemetry
            {
                SpeedMps = v.SpeedMps, EngineRpm = v.EngineRpm, Gear = v.Gear, Throttle = v.ThrottleApplied,
                SlipRatio = ratio, SlipAngleRad = angle, HasGearbox = _tap.HasGearbox,
            };
        }

        void SetVolume(float v)
        {
            _volume = Mathf.Clamp01(v);
            _voice.MasterVolume = _volume;
            Debug.Log("[NightRacer] audio: volume " + _volume.ToString("0.00", CultureInfo.InvariantCulture));
        }

        // ------------------------------------------------------------------------------------------------------------------------ smoke evidence
        void Log(in AudioTelemetry t)
        {
            SynthParams p = _control.Last;
            float slip = Mathf.Max(t.SlipRatio, t.SlipAngleRad * 2f);
            float voiceRpm = _voice.SmoothedRpm;
            float ageMs = Mathf.Max(0f, (Time.time - Time.fixedTime) * 1000f);
            _ageSum += ageMs; _ageN++; if (ageMs > _ageMax) _ageMax = ageMs;
            if (t.HasGearbox)
            {
                _hasGearboxSeen = true;
                if (_lastGearSeen != int.MinValue && t.Gear != _lastGearSeen && t.Gear >= 1 && _lastGearSeen >= 1) _shifts++;
                _lastGearSeen = t.Gear;
                _n++; _sr += t.EngineRpm; _sh += voiceRpm; _srr += (double)t.EngineRpm * t.EngineRpm; _shh += (double)voiceRpm * voiceRpm; _srh += (double)t.EngineRpm * voiceRpm;
                if (t.EngineRpm < _rpmMin) _rpmMin = t.EngineRpm;
                if (t.EngineRpm > _rpmMax) _rpmMax = t.EngineRpm;
                if (Time.frameCount > WarmUpFrames)
                {
                    float e = Mathf.Abs(t.EngineRpm - voiceRpm);
                    _errSum += e; _errN++;
                    if (_errCount < _err.Length) _err[_errCount++] = e;
                }
            }
            if (p.Skid > _skidMax) _skidMax = p.Skid;
            if (slip > 0.6f) { _skidHighSum += p.Skid; _skidHighN++; }
            else if (slip < 0.1f) { _skidLowSum += p.Skid; _skidLowN++; }
            float now = Time.realtimeSinceStartup - _t0;
            if (now < _nextLog) return;
            _nextLog = now + 0.1f;
            var ci = CultureInfo.InvariantCulture;
            _csv.Append(now.ToString("0.00", ci)).Append(',').Append(t.SpeedMps.ToString("0.00", ci)).Append(',').Append(t.EngineRpm.ToString("0", ci)).Append(',').Append(t.Gear).Append(',')
                .Append(t.Throttle.ToString("0.00", ci)).Append(',').Append(t.SlipRatio.ToString("0.000", ci)).Append(',').Append(t.SlipAngleRad.ToString("0.000", ci)).Append(',')
                .Append(voiceRpm.ToString("0", ci)).Append(',').Append(p.Load.ToString("0.00", ci)).Append(',').Append(p.Skid.ToString("0.000", ci)).Append(',').Append(p.ShiftCounter).Append(',')
                .Append(t.Nitro ? 1 : 0).Append(',').Append(ageMs.ToString("0.0", ci)).Append(',').Append(_samples != null ? _samples.LowClipIndex : -1).Append(',').Append(p.SpeedFallback ? 1 : 0).Append('\n');
        }

        static double Corr(double n, double sx, double sy, double sxx, double syy, double sxy)
        {
            double cov = sxy - sx * sy / n, vx = sxx - sx * sx / n, vy = syy - sy * sy / n;
            return vx > 1e-9 && vy > 1e-9 ? cov / Math.Sqrt(vx * vy) : 0.0;
        }

        static string F(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("0.####", CultureInfo.InvariantCulture); }
        static string J(string s) { return (s ?? "").Replace("\\", "/").Replace("\"", "'").Replace("\n", " ").Replace("\r", " "); }

        void WriteReport()
        {
            if (_reportDir.Length == 0) return;
            try
            {
                string tag = _plugin.Length > 0 ? _plugin : "unknown";
                string suffix = _noAudio ? "-off" : "-on";
                File.WriteAllText(Path.Combine(_reportDir, "audio-" + tag + suffix + ".csv"), _csv.ToString());
                var sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"plugin\": \"").Append(J(tag)).Append("\",\n");
                sb.Append("  \"audio\": \"").Append(_noAudio ? "off" : "on").Append("\",\n");
                sb.Append("  \"voice\": \"").Append(_voiceKind).Append("\",\n");
                sb.Append("  \"engine_set\": \"").Append(J(_engineId)).Append("\",\n");
                sb.Append("  \"bank\": \"").Append(J(_bankNote)).Append("\",\n");
                sb.Append("  \"device\": \"").Append(J(SystemInfo.deviceModel)).Append(" / ").Append(J(SystemInfo.graphicsDeviceName)).Append(" / ").Append(J(SystemInfo.processorType)).Append("\",\n");
                sb.Append("  \"resolution\": \"").Append(Screen.width).Append('x').Append(Screen.height).Append("\",\n");
                sb.Append("  \"quality\": \"").Append(QualitySettings.names[QualitySettings.GetQualityLevel()]).Append("\",\n");
                sb.Append("  \"run_seconds\": ").Append(F(Time.realtimeSinceStartup - _t0)).Append(",\n");
                if (_frameCount > 10)
                {
                    float[] f = new float[_frameCount];
                    Array.Copy(_frames, f, _frameCount);
                    Array.Sort(f);
                    double sum = 0; foreach (float x in f) sum += x;
                    sb.Append("  \"frames\": { \"count\": ").Append(_frameCount).Append(", \"mean_ms\": ").Append(F(sum / _frameCount * 1000.0))
                        .Append(", \"p50_ms\": ").Append(F(f[(int)(0.50 * (_frameCount - 1))] * 1000.0)).Append(", \"p95_ms\": ").Append(F(f[(int)(0.95 * (_frameCount - 1))] * 1000.0))
                        .Append(", \"p99_ms\": ").Append(F(f[(int)(0.99 * (_frameCount - 1))] * 1000.0)).Append(", \"max_ms\": ").Append(F(f[_frameCount - 1] * 1000.0)).Append(" },\n");
                }
                if (_voice != null)
                {
                    CallbackMonitor m = _voice.Monitor;
                    LatencyMonitor lat = _voice.Latency;
                    AudioConfiguration cfg = AudioSettings.GetConfiguration();
                    double bufMs = m.AverageBufferMs(_sampleRate);
                    sb.Append("  \"callbacks\": { \"count\": ").Append(m.Callbacks).Append(", \"sample_rate\": ").Append(_sampleRate).Append(", \"dsp_buffer_size\": ").Append(cfg.dspBufferSize)
                        .Append(", \"avg_buffer_ms\": ").Append(F(bufMs)).Append(", \"mean_us\": ").Append(F(m.MeanUs)).Append(", \"p99_us\": ").Append(F(m.PercentileUs(0.99)))
                        .Append(", \"max_us\": ").Append(F(m.MaxUs)).Append(", \"min_lead_ms\": ").Append(F(m.MinLeadMs)).Append(", \"starved\": ").Append(m.Starved).Append(", \"over_budget\": ").Append(m.OverBudget)
                        .Append(", \"missed\": ").Append(m.Missed).Append(", \"max_gap_ms\": ").Append(F(m.MaxGapMs)).Append(", \"late_gaps\": ").Append(m.LateGaps)
                        .Append(", \"end_lead_ms\": ").Append(F(m.EndLeadMs)).Append(" },\n");
                    sb.Append("  \"latency\": { \"publish_to_callback_count\": ").Append(lat.Count).Append(", \"mean_ms\": ").Append(F(lat.MeanMs)).Append(", \"p99_ms\": ").Append(F(lat.PercentileMs(0.99)))
                        .Append(", \"max_ms\": ").Append(F(lat.MaxMs)).Append(", \"one_buffer_ms\": ").Append(F(bufMs)).Append(", \"tap_age_at_publish_mean_ms\": ").Append(F(_ageN > 0 ? _ageSum / _ageN : double.NaN))
                        .Append(", \"tap_age_at_publish_max_ms\": ").Append(F(_ageMax)).Append(" },\n");
                }
                double errP95 = double.NaN;
                if (_errCount > 20) { float[] e = new float[_errCount]; Array.Copy(_err, e, _errCount); Array.Sort(e); errP95 = e[(int)(0.95 * (_errCount - 1))]; }
                sb.Append("  \"telemetry\": { \"has_gearbox\": ").Append(_hasGearboxSeen ? "true" : "false").Append(", \"rpm_min\": ").Append(F(_rpmMax > 0 ? _rpmMin : 0)).Append(", \"rpm_max\": ").Append(F(_rpmMax))
                    .Append(", \"gear_shifts\": ").Append(_shifts).Append(", \"shift_events_sent\": ").Append(_control != null ? _control.Last.ShiftCounter : 0)
                    .Append(", \"shift_sounds\": ").Append(_samples != null ? _samples.ShiftSounds : -1).Append(", \"limiter_hits\": ").Append(_samples != null ? _samples.LimiterHits : -1)
                    .Append(", \"pops\": ").Append(_samples != null ? _samples.PopsFired : -1)
                    .Append(", \"rpm_vs_voice_rpm_correlation\": ").Append(F(_n > 2 ? Corr(_n, _sr, _sh, _srr, _shh, _srh) : double.NaN))
                    .Append(", \"rpm_tracking_error_mean\": ").Append(F(_errN > 0 ? _errSum / _errN : double.NaN)).Append(", \"rpm_tracking_error_p95\": ").Append(F(errP95))
                    .Append(", \"skid_max\": ").Append(F(_skidMax)).Append(", \"skid_mean_when_slip_high\": ").Append(F(_skidHighN > 0 ? _skidHighSum / _skidHighN : double.NaN))
                    .Append(", \"skid_mean_when_slip_low\": ").Append(F(_skidLowN > 0 ? _skidLowSum / _skidLowN : double.NaN))
                    .Append(", \"samples_slip_high\": ").Append(_skidHighN).Append(", \"samples_slip_low\": ").Append(_skidLowN).Append(" }\n");
                sb.Append("}\n");
                File.WriteAllText(Path.Combine(_reportDir, "audio-summary-" + tag + suffix + ".json"), sb.ToString());
                Debug.Log("[NightRacer] audio: report written to " + _reportDir);
            }
            catch (Exception e) { Debug.LogWarning("[NightRacer] audio: report failed: " + e.Message); }
        }

        void OnApplicationQuit()
        {
            if (_quitDone) return;
            _quitDone = true;
            WriteReport();
        }

        void OnDestroy()
        {
            if (!_quitDone) { _quitDone = true; WriteReport(); }
            if (_source != null) _source.Stop();
            if (_silence != null) Destroy(_silence);
        }
    }

    /// <summary>Smoke aid (`--audio-autodrive &lt;seconds&gt;`, replaces the keyboard): full throttle, a brake lift, a gentle weave at full throttle, a final brake.
    /// It exercises the RPM sweep, gear changes, the throttle on/off layers and the skid without a driver. When a route is given, a pure-pursuit steer keeps the car
    /// on the centre line (speed capped at <see cref="MaxSpeed"/>); without one it drives straight. Same adapter input path as a human.</summary>
    public sealed class CarAudioAutoDrive : MonoBehaviour
    {
        public VehiclePhysicsAdapter Adapter;
        public System.Collections.Generic.IList<Vector3> Route;
        public float Seconds = 40f;
        public float MaxSpeed = 22f;
        public float LookAheadM = 18f;
        float _t;
        int _near;
        void FixedUpdate()
        {
            _t += Time.fixedDeltaTime;
            float f = _t / Mathf.Max(1f, Seconds);
            Rigidbody body = Adapter.Body;
            float speed = body.linearVelocity.magnitude;
            var input = new DriverInput();
            if (f < 0.35f) input.Throttle = 1f;
            else if (f < 0.45f) input.Brake = 0.8f;
            else if (f < 0.9f) { input.Throttle = 1f; }
            else input.Brake = 1f;
            if (input.Throttle > 0f && speed > MaxSpeed) { input.Throttle = 0f; input.Brake = 0.3f; }
            input.Steer = PursuitSteer(body);
            if (f >= 0.45f && f < 0.9f) input.Steer = Mathf.Clamp(input.Steer + 0.3f * Mathf.Sin(_t * 2.1f), -1f, 1f);
            Adapter.Input = input;
        }

        float PursuitSteer(Rigidbody body)
        {
            if (Route == null || Route.Count < 3) return 0f;
            Vector3 p = body.position;
            float best = float.MaxValue;
            for (int i = Mathf.Max(0, _near - 20); i < Mathf.Min(Route.Count, _near + 80); i++)
            {
                float d = (Route[i] - p).sqrMagnitude;
                if (d < best) { best = d; _near = i; }
            }
            int j = _near;
            float acc = 0f;
            while (j + 1 < Route.Count && acc < LookAheadM) { acc += (Route[j + 1] - Route[j]).magnitude; j++; }
            Vector3 local = body.transform.InverseTransformPoint(Route[j]);
            return Mathf.Clamp(Mathf.Atan2(local.x, Mathf.Max(0.1f, local.z)) * 1.5f, -1f, 1f);
        }
    }
}
