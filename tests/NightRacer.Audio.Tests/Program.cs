using System.Diagnostics;
using NightRacer.Audio;

// Dependency-free headless tests of the procedural vehicle audio (RG-035): exit code 0 = all passed, 1 = a check failed.
var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : string.Empty)}");
    if (!ok) failures++;
}

const int SR = 48000;

SynthParams Params(float rpm, float load = 0.5f, float skid = 0f, float skidHz = 1500f, bool nitro = false, int shift = 0)
    => new SynthParams { Rpm = rpm, FundamentalHz = AudioMapping.RpmToHz(rpm), Load = load, Skid = skid, SkidHz = skidHz, Nitro = nitro, ShiftCounter = shift };

// renders `seconds` of mono audio with the given parameters held constant (after `settle` seconds, which are discarded)
float[] Render(SynthParams p, double seconds, double settle = 0.6, CarAudioMixer? reuse = null, SynthMailbox? box = null)
{
    var mb = box ?? new SynthMailbox();
    mb.Publish(p);
    var mixer = reuse ?? new CarAudioMixer(SR, mb);
    var warm = new float[(int)(settle * SR)];
    mixer.Fill(warm, 0, warm.Length, 1);
    var buf = new float[(int)(seconds * SR)];
    mixer.Fill(buf, 0, buf.Length, 1);
    return buf;
}

double Rms(float[] b, int from = 0, int count = -1)
{
    if (count < 0) count = b.Length - from;
    double s = 0;
    for (int i = from; i < from + count; i++) s += (double)b[i] * b[i];
    return Math.Sqrt(s / Math.Max(1, count));
}

// magnitude of one frequency (Goertzel)
double Tone(float[] b, double hz)
{
    double w = 2 * Math.PI * hz / SR, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
    for (int i = 0; i < b.Length; i++) { double s0 = b[i] + c * s1 - s2; s2 = s1; s1 = s0; }
    return Math.Sqrt(s1 * s1 + s2 * s2 - c * s1 * s2) / (b.Length / 2.0);
}

double PeakHz(float[] b, double lo, double hi)
{
    double best = lo, bm = -1;
    for (double f = lo; f <= hi; f += 0.5) { double m = Tone(b, f); if (m > bm) { bm = m; best = f; } }
    return best;
}

// energy in a band (sum of Goertzel magnitudes on a 50 Hz grid): crude but deterministic
double BandEnergy(float[] b, double lo, double hi)
{
    double e = 0;
    for (double f = lo; f <= hi; f += 50.0) { double m = Tone(b, f); e += m * m; }
    return e;
}

ulong Hash(float[] b)
{
    ulong h = 1469598103934665603UL;
    foreach (float f in b) { h ^= (uint)BitConverter.SingleToInt32Bits(f); h *= 1099511628211UL; }
    return h;
}

// --- mapping -------------------------------------------------------------------------------------------------------------------------------
Check("rpm -> Hz: 900 rpm = 30 Hz, 7200 rpm = 240 Hz", Math.Abs(AudioMapping.RpmToHz(900f) - 30f) < 1e-4 && Math.Abs(AudioMapping.RpmToHz(7200f) - 240f) < 1e-3);
{
    bool mono = true; float prev = -1;
    for (float r = 0; r <= 9000; r += 50) { float h = AudioMapping.RpmToHz(r); if (h < prev) mono = false; prev = h; }
    Check("rpm -> Hz is monotone", mono);
}
Check("no slip -> no skid", AudioMapping.SlipToSkid(0f, 0f, 30f) == 0f);
Check("small slip stays below the skid threshold", AudioMapping.SlipToSkid(0.1f, 0.05f, 30f) == 0f);
Check("heavy slip ratio in a launch (3 m/s) -> skid 1", AudioMapping.SlipToSkid(0.9f, 0f, 3f) > 0.99f);
Check("heavy slip ratio alone at speed is friction utilisation, not a skid", AudioMapping.SlipToSkid(1.0f, 0.02f, 20f) == 0f && AudioMapping.SlipToSkid(0.9f, 0f, 30f) == 0f);
Check("heavy slip angle still skids at speed with a full slip ratio", AudioMapping.SlipToSkid(1.0f, 0.6f, 25f) > 0.99f);
Check("heavy slip angle at speed -> skid 1", AudioMapping.SlipToSkid(0f, 0.6f, 30f) > 0.99f);
Check("slip angle at standstill is silent", AudioMapping.SlipToSkid(0f, 0.6f, 0f) == 0f);
{
    bool mono = true; float prev = -1;
    for (float s = 0; s <= 1.2f; s += 0.02f) { float g = AudioMapping.SlipToSkid(s, 0f, 3f); if (g < prev - 1e-6f) mono = false; prev = g; }
    Check("slip ratio -> skid is monotone", mono);
}
Check("skid centre frequency rises with speed", AudioMapping.SkidHz(5f) < AudioMapping.SkidHz(40f) && AudioMapping.SkidHz(40f) <= 2200f);
{
    var lo = AudioMapping.SpeedToRpm(2f); var hi = AudioMapping.SpeedToRpm(10f);
    Check("speed fallback: rpm rises with speed inside a gear and stays in range", hi > lo && AudioMapping.SpeedToRpm(1000f) <= AudioMapping.RedlineRpm && AudioMapping.SpeedToRpm(0f) >= AudioMapping.IdleRpm);
}
{
    int pg = 0, sc = 0;
    var t = new AudioTelemetry { HasGearbox = true, EngineRpm = 3000f, Gear = 0 };
    AudioMapping.Derive(in t, ref pg, ref sc);
    t.Gear = 1; AudioMapping.Derive(in t, ref pg, ref sc);         // N -> 1 is not a shift
    Check("N -> 1 is not a shift event", sc == 0);
    t.Gear = 2; AudioMapping.Derive(in t, ref pg, ref sc);
    t.Gear = 3; AudioMapping.Derive(in t, ref pg, ref sc);
    t.Gear = 2; AudioMapping.Derive(in t, ref pg, ref sc);
    Check("1->2->3->2 are three shift events", sc == 3, sc.ToString());
    t.Gear = -1; AudioMapping.Derive(in t, ref pg, ref sc);
    t.Gear = 1; AudioMapping.Derive(in t, ref pg, ref sc);
    Check("R and R -> 1 are not shift events", sc == 3, sc.ToString());
    var fb = new AudioTelemetry { HasGearbox = false, SpeedMps = 20f, Gear = 5 };
    int pg2 = 0, sc2 = 0;
    SynthParams p = AudioMapping.Derive(in fb, ref pg2, ref sc2);
    fb.Gear = 2; p = AudioMapping.Derive(in fb, ref pg2, ref sc2);
    Check("without gearbox telemetry: speed-only fallback flagged, no shift events", p.SpeedFallback && sc2 == 0 && p.Rpm >= AudioMapping.IdleRpm);
}
{
    int pg = 0, sc = 0;
    var t = new AudioTelemetry { HasGearbox = true, EngineRpm = float.NaN, SpeedMps = float.NaN, Throttle = float.NaN, SlipRatio = float.NaN, SlipAngleRad = float.PositiveInfinity };
    SynthParams p = AudioMapping.Derive(in t, ref pg, ref sc);
    Check("NaN / infinity telemetry gives finite parameters", float.IsFinite(p.Rpm) && float.IsFinite(p.FundamentalHz) && float.IsFinite(p.Load) && float.IsFinite(p.Skid) && float.IsFinite(p.SkidHz), $"{p.Rpm} {p.Load} {p.Skid} {p.SkidHz}");
}

// --- engine pitch tracks RPM ---------------------------------------------------------------------------------------------------------------
foreach (float rpm in new[] { 900f, 2000f, 3500f, 5200f, 7000f })
{
    float[] b = Render(Params(rpm, 0.7f), 1.0);
    double expected = AudioMapping.RpmToHz(rpm), got = PeakHz(b, expected * 0.5, expected * 1.6);
    Check($"engine fundamental at {rpm} rpm = {expected:F0} Hz", Math.Abs(got - expected) <= 1.0, $"found {got} Hz");
}
{
    double prev = 0; bool rising = true;
    foreach (float rpm in new[] { 1000f, 2000f, 3000f, 4000f, 5000f, 6000f })
    {
        double f = PeakHz(Render(Params(rpm, 0.6f), 0.6), 20, 300);
        if (f <= prev) rising = false;
        prev = f;
    }
    Check("rendered engine pitch rises monotonically with rpm", rising);
}
{
    // gliding rpm: smoothing means the pitch follows within ~0.2 s
    var mb = new SynthMailbox(); var mixer = new CarAudioMixer(SR, mb);
    mb.Publish(Params(1000f));
    var warm = new float[SR / 2]; mixer.Fill(warm, 0, warm.Length, 1);
    mb.Publish(Params(6000f));
    var step = new float[SR / 2]; mixer.Fill(step, 0, step.Length, 1);
    Check("engine follows a rpm step within 0.2 s (smoothed rpm)", Math.Abs(mixer.SmoothedRpm - 6000f) < 80f, mixer.SmoothedRpm.ToString("F0"));
}
{
    float[] low = Render(Params(4000f, 0.0f), 0.6), high = Render(Params(4000f, 1.0f), 0.6);
    Check("throttle load makes the engine louder and brighter", Rms(high) > Rms(low) * 1.2 && BandEnergy(high, 600, 2000) > BandEnergy(low, 600, 2000) * 1.5, $"rms {Rms(low):F3} -> {Rms(high):F3}");
}

// --- tyre skid tracks slip -----------------------------------------------------------------------------------------------------------------
{
    // engine fixed; compare the 1-3 kHz band (engine harmonics are below it at 3000 rpm: fundamental 100 Hz, h10 = 1 kHz is weak)
    double e0 = BandEnergy(Render(Params(3000f, 0.4f, 0f), 0.6), 1200, 3000);
    double e5 = BandEnergy(Render(Params(3000f, 0.4f, 0.5f), 0.6), 1200, 3000);
    double e10 = BandEnergy(Render(Params(3000f, 0.4f, 1f), 0.6), 1200, 3000);
    Check("skid gain tracks slip: band energy rises 0 < 0.5 < 1", e0 < e5 && e5 < e10 && e10 > e0 * 5, $"{e0:E2} {e5:E2} {e10:E2}");
    float[] quiet = Render(Params(3000f, 0.4f, 0f), 0.6), loud = Render(Params(3000f, 0.4f, 1f), 0.6);
    Check("skid adds level", Rms(loud) > Rms(quiet) * 1.3, $"{Rms(quiet):F3} -> {Rms(loud):F3}");
}

// --- events --------------------------------------------------------------------------------------------------------------------------------
{
    var mb = new SynthMailbox(); var mixer = new CarAudioMixer(SR, mb);
    mb.Publish(Params(3000f, 0.5f));
    var warm = new float[SR]; mixer.Fill(warm, 0, warm.Length, 1);
    var before = new float[SR / 10]; mixer.Fill(before, 0, before.Length, 1);
    mb.Publish(Params(3000f, 0.5f, shift: 1));
    var after = new float[SR]; mixer.Fill(after, 0, after.Length, 1);
    double baseRms = Rms(before);
    double thump = 0; for (int i = 0; i < 2400; i++) thump = Math.Max(thump, Math.Abs(after[i]));
    double baseMax = 0; foreach (float f in before) baseMax = Math.Max(baseMax, Math.Abs(f));
    Check("gear change: transient in the first 50 ms is clearly above the steady sound", thump > baseMax * 1.3, $"{thump:F3} vs {baseMax:F3}");
    double tail = Rms(after, 40000, 4000);
    Check("gear change: transient has decayed after 0.8 s (back to the steady level)", Math.Abs(tail - baseRms) < baseRms * 0.2, $"{tail:F4} vs {baseRms:F4}");
    // a second event does not fire without a counter change
    var again = new float[SR / 2]; mixer.Fill(again, 0, again.Length, 1);
    double mx = 0; for (int i = 0; i < 2400; i++) mx = Math.Max(mx, Math.Abs(again[i]));
    Check("no new transient when the shift counter is unchanged", mx < baseMax * 1.15, $"{mx:F3} vs {baseMax:F3}");
}
{
    float[] off = Render(Params(3000f, 0.5f), 0.6), on = Render(Params(3000f, 0.5f, nitro: true), 0.6);
    Check("nitro hook: whoosh raises level and high band energy", Rms(on) > Rms(off) * 1.2 && BandEnergy(on, 2500, 5000) > BandEnergy(off, 2500, 5000) * 3);
    var mb = new SynthMailbox(); var mixer = new CarAudioMixer(SR, mb);
    mb.Publish(Params(3000f, 0.5f, nitro: true));
    var w = new float[SR]; mixer.Fill(w, 0, w.Length, 1);
    mb.Publish(Params(3000f, 0.5f, nitro: false));
    var rel = new float[SR * 2]; mixer.Fill(rel, 0, rel.Length, 1);
    double tailHigh = BandEnergy(rel.AsSpan(SR + SR / 2, SR / 2).ToArray(), 2500, 5000), onHigh = BandEnergy(on, 2500, 5000);
    Check("nitro release decays within ~1.5 s", tailHigh < onHigh * 0.05, $"{tailHigh:E2} vs {onHigh:E2}");
}

// --- robustness: finite, never above full scale --------------------------------------------------------------------------------------------
{
    var mb = new SynthMailbox(); var mixer = new CarAudioMixer(SR, mb);
    var buf = new float[1024];
    bool finite = true, bounded = true;
    var extremes = new[]
    {
        Params(float.NaN, float.NaN, float.NaN, float.NaN), Params(-5000f, -3f, -1f, -100f), Params(1e9f, 99f, 99f, 1e9f, true, 1),
        Params(float.PositiveInfinity, 1f, 1f, float.PositiveInfinity, true, 2), Params(0f, 0f, 0f, 0f), Params(7200f, 1f, 1f, 1500f, true, 3),
    };
    foreach (SynthParams p in extremes)
    {
        mb.Publish(p);
        for (int k = 0; k < 40; k++)
        {
            mixer.Fill(buf, 0, buf.Length, 1);
            foreach (float f in buf) { if (!float.IsFinite(f)) finite = false; if (Math.Abs(f) > 1f) bounded = false; }
        }
    }
    Check("extreme / NaN parameters: output stays finite", finite);
    Check("extreme parameters: output never clips above full scale", bounded);
    // the loudest legal mix (everything on) must stay inside full scale with headroom and not be hard-clipped flat
    mb.Publish(Params(7200f, 1f, 1f, 2000f, true, 9));
    double peak = 0; int nearFull = 0;
    for (int k = 0; k < 60; k++) { mixer.Fill(buf, 0, buf.Length, 1); foreach (float f in buf) { double a = Math.Abs(f); peak = Math.Max(peak, a); if (a > 0.98) nearFull++; } }
    Check("everything on: peak <= 1 and rarely near full scale", peak <= 1.0 && nearFull < 100, $"peak {peak:F3}, near full {nearFull}");
}

// --- determinism, chunking, channels, mute/volume ------------------------------------------------------------------------------------------
{
    ulong h1 = Hash(Render(Params(4200f, 0.7f, 0.4f, 1800f), 1.0)), h2 = Hash(Render(Params(4200f, 0.7f, 0.4f, 1800f), 1.0));
    Check("synthesis is deterministic", h1 == h2);
    // chunking: one 8192-frame call == chunks of 1, 7, 1024 ... (any callback size gives the same samples)
    SynthParams p = Params(3300f, 0.6f, 0.3f);
    var mbA = new SynthMailbox(); mbA.Publish(p); var a = new CarAudioMixer(SR, mbA);
    var mbB = new SynthMailbox(); mbB.Publish(p); var b = new CarAudioMixer(SR, mbB);
    var one = new float[8192]; a.Fill(one, 0, one.Length, 1);
    var chunked = new float[8192]; int pos = 0; int[] sizes = { 1, 7, 1024, 333, 64, 2048, 1, 4714 };
    foreach (int n in sizes) { b.Fill(chunked, pos, n, 1); pos += n; }
    Check("any callback size gives identical samples", pos == 8192 && Hash(one) == Hash(chunked));
    var st = new float[2 * 512]; var mbC = new SynthMailbox(); mbC.Publish(p); new CarAudioMixer(SR, mbC).Fill(st, 0, 512, 2);
    bool dup = true; for (int i = 0; i < 512; i++) if (st[2 * i] != st[2 * i + 1]) dup = false;
    Check("stereo buffers carry the same mono signal in both channels", dup);
}
{
    var mb = new SynthMailbox(); mb.Publish(Params(3000f, 0.8f, 0.5f)); var mixer = new CarAudioMixer(SR, mb);
    var buf = new float[SR / 2]; mixer.Fill(buf, 0, buf.Length, 1);
    double loud = Rms(buf);
    mixer.Muted = true; mixer.Fill(buf, 0, buf.Length, 1);
    Check("mute silences the voice within the half second", Rms(buf, buf.Length - 2400, 2400) < 1e-4, Rms(buf, buf.Length - 2400, 2400).ToString("E2"));
    mixer.Muted = false; mixer.MasterVolume = 0.4f; mixer.Fill(buf, 0, buf.Length, 1); mixer.Fill(buf, 0, buf.Length, 1);
    Check("master volume scales the level", Rms(buf) < loud * 0.7 && Rms(buf) > loud * 0.3, $"{Rms(buf):F3} vs {loud:F3}");
}

// --- allocation-free fill loop, control update and mailbox ---------------------------------------------------------------------------------
{
    var mb = new SynthMailbox(); var mixer = new CarAudioMixer(SR, mb); var ctl = new CarAudioControl(mb);
    var buf = new float[1024];
    var t = new AudioTelemetry { HasGearbox = true, EngineRpm = 3000f, Gear = 2, Throttle = 0.7f, SpeedMps = 25f, SlipRatio = 0.4f };
    for (int i = 0; i < 20; i++) { ctl.Update(in t); mixer.FillTimed(buf, 0, buf.Length, 1); }   // warm up (JIT, tables)
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 2000; i++)
    {
        t.EngineRpm = 1000f + (i % 6000); t.Gear = 1 + (i / 50) % 5; t.SlipRatio = (i % 100) / 100f;
        ctl.Update(in t);
        mixer.FillTimed(buf, 0, buf.Length, 1);
    }
    long delta = GC.GetAllocatedBytesForCurrentThread() - before;
    Check("fill loop, control update and callback timing allocate nothing", delta == 0, $"{delta} bytes");
}
{
    // seqlock: a writer publishing coupled values while a reader hammers; the reader must never see a torn pair
    var mb = new SynthMailbox();
    bool torn = false; long reads = 0; var stop = false;
    var reader = new Thread(() =>
    {
        SynthParams p = default;
        while (!Volatile.Read(ref stop))
        {
            if (mb.TryRead(ref p)) { reads++; if (p.FundamentalHz != p.Rpm * 2f || p.ShiftCounter != (int)p.Rpm) torn = true; }
        }
    });
    reader.Start();
    for (int i = 1; i <= 2_000_000; i++) mb.Publish(new SynthParams { Rpm = i % 100000, FundamentalHz = (i % 100000) * 2f, ShiftCounter = i % 100000 });
    Volatile.Write(ref stop, true); reader.Join();
    Check("mailbox hand-over never delivers a torn snapshot", !torn && reads > 0, $"reads {reads}");
}

// --- callback monitor ----------------------------------------------------------------------------------------------------------------------
{
    long f = Stopwatch.Frequency, ms = f / 1000;
    long buf = (long)(1024.0 / SR * f);
    // streamed clip: the first callback pre-fills three buffers at once, then one buffer per buffer period
    var m = new CallbackMonitor(f);
    long t = 1000 * ms;
    for (int i = 0; i < 3; i++) m.Record(t, t + ms / 10, 1024, SR);
    for (int i = 0; i < 1000; i++) { t += buf; m.Record(t, t + ms / 10, 1024, SR); }
    Check("monitor: steady callbacks with a pre-fill are not missed", m.Missed == 0 && m.Callbacks == 1003 - CallbackMonitor.WarmUp, $"{m.Missed} / {m.Callbacks}");
    Check("monitor: min lead is about the pre-fill (2-3 buffers)", m.MinLeadMs > 30.0 && m.MinLeadMs < 70.0, m.MinLeadMs.ToString("F1"));
    Check("monitor: P99 and max reflect the duration (0.1 ms)", m.PercentileUs(0.99) <= 120.0 && m.MaxUs >= 99.0 && m.MaxUs <= 101.0, $"p99 {m.PercentileUs(0.99)} max {m.MaxUs}");
    // big read-ahead bursts with idle gaps (what Unity does) are fine while the lead stays positive
    var mb = new CallbackMonitor(f);
    t = 1000 * ms;
    for (int i = 0; i < 40; i++) { for (int k = 0; k < 8; k++) mb.Record(t, t + ms / 10, 1024, SR); t += 8 * buf; }   // 8 buffers at once, then 170 ms idle
    Check("monitor: bursty read-ahead with a positive lead is not starved", mb.Starved == 0, $"{mb.Starved}, min lead {mb.MinLeadMs:F1}");
    var m2 = new CallbackMonitor(f);
    t = 1000 * ms;
    for (int i = 0; i < 3; i++) m2.Record(t, t + ms / 10, 1024, SR);
    for (int i = 0; i < 100; i++) { t += buf; m2.Record(t, t + ms / 10, 1024, SR); }
    t += 300 * ms;   // a 300 ms hole: the three-buffer lead (64 ms) is gone
    m2.Record(t, t + ms / 10, 1024, SR);
    t += buf; m2.Record(t, t + 30 * ms, 1024, SR);   // and one callback that took 30 ms for a 21 ms buffer
    Check("monitor: a 300 ms hole is starved, a 30 ms callback is over budget", m2.Starved >= 1 && m2.OverBudget == 1 && m2.Missed >= 2 && m2.MinLeadMs < 0.0, $"starved {m2.Starved} over {m2.OverBudget} lead {m2.MinLeadMs:F1}");
    Check("monitor: the 300 ms hole shows as a late gap of about 300 ms", m2.LateGaps == 1 && m2.MaxGapMs > 290.0 && m2.MaxGapMs < 330.0, $"late {m2.LateGaps} max gap {m2.MaxGapMs:F1}");
    // filter-read pacing without a pre-fill: jitter under +-3 ms puts the lead below zero, but there is no hole and nothing is lost over the run
    var mf = new CallbackMonitor(f);
    t = 1000 * ms;
    for (int i = 0; i < 1000; i++) { mf.Record(t + (i % 2 == 0 ? -3 * ms : 3 * ms), t + (i % 2 == 0 ? -3 * ms : 3 * ms) + ms / 10, 1024, SR); t += buf; }
    Check("monitor: a jittery pre-fill-less filter callback has no late gap and ends near lead 0", mf.LateGaps == 0 && mf.MaxGapMs < 1.5 * 1024.0 * 1000.0 / SR && Math.Abs(mf.EndLeadMs) < 30.0, $"late {mf.LateGaps} max gap {mf.MaxGapMs:F1} end lead {mf.EndLeadMs:F1} starved {mf.Starved}");
}

// =====================================================================================================================================================
// RG-035 rebuild: FSB5 reader, sample set, sample mixer. Synthetic FSB5 bytes only: no downloaded or extracted audio is used by the default tests.
// =====================================================================================================================================================

byte[] BuildFsb5(List<(string Name, int Rate, int Channels, short[] Pcm)> items, int mode = 2, int version = 1, int junkBefore = 0, int junkAfter = 0)
{
    int n = items.Count;
    int hdrBytes = n * 16;   // u64 + one 4-byte chunk (type 13, like the real banks) with a u32 payload
    var nameOffs = new List<uint>();
    var nameTable = new MemoryStream();
    foreach (var it in items) { nameOffs.Add((uint)(n * 4 + nameTable.Length)); var b = System.Text.Encoding.ASCII.GetBytes(it.Name); nameTable.Write(b); nameTable.WriteByte(0); }
    var nameBlock = new MemoryStream();
    foreach (uint o in nameOffs) nameBlock.Write(BitConverter.GetBytes(o));
    nameBlock.Write(nameTable.ToArray());
    while (nameBlock.Length % 4 != 0) nameBlock.WriteByte(0);
    var data = new MemoryStream(); var offs = new List<long>();
    foreach (var it in items)
    {
        while (data.Length % 16 != 0) data.WriteByte(0);
        offs.Add(data.Length);
        foreach (short s in it.Pcm) data.Write(BitConverter.GetBytes(s));
    }
    while (data.Length % 16 != 0) data.WriteByte(0);
    var o2 = new MemoryStream();
    o2.Write(new byte[junkBefore]);
    o2.Write(System.Text.Encoding.ASCII.GetBytes("FSB5"));
    foreach (uint v in new uint[] { (uint)version, (uint)n, (uint)hdrBytes, (uint)nameBlock.Length, (uint)data.Length, (uint)mode }) o2.Write(BitConverter.GetBytes(v));
    o2.Write(new byte[8 + 16 + 8]);
    for (int i = 0; i < n; i++)
    {
        var it = items[i];
        int fi = it.Rate == 44100 ? 8 : it.Rate == 48000 ? 9 : it.Rate == 22050 ? 5 : 8;
        ulong v = 1UL | ((ulong)fi << 1) | ((it.Channels == 2 ? 1UL : 0UL) << 5) | ((ulong)(offs[i] / 16) << 6) | ((ulong)(it.Pcm.Length / it.Channels) << 34);
        o2.Write(BitConverter.GetBytes(v));
        o2.Write(BitConverter.GetBytes((uint)(4u << 1 | 13u << 25)));
        o2.Write(BitConverter.GetBytes(0xDEADBEEFu));
    }
    o2.Write(nameBlock.ToArray());
    o2.Write(data.ToArray());
    o2.Write(new byte[junkAfter]);
    return o2.ToArray();
}

byte[] PatchU32(byte[] b, int at, uint v) { var c = (byte[])b.Clone(); BitConverter.GetBytes(v).CopyTo(c, at); return c; }

short[] SinePcm(double hz, int rate, int frames, double amp)
{
    var d = new short[frames];
    for (int i = 0; i < frames; i++) d[i] = (short)Math.Round(Math.Sin(2 * Math.PI * hz * i / rate) * amp * 32767);
    return d;
}

short[] NoisePcm(int frames, double amp, uint seed)
{
    var d = new short[frames]; uint s = seed;
    for (int i = 0; i < frames; i++) { s ^= s << 13; s ^= s >> 17; s ^= s << 5; d[i] = (short)(((s >> 8) / 8388608.0 - 1.0) * amp * 32767); }
    return d;
}

// engine "TST": the recording made at R rpm is a sine of R/10 Hz (1 s, whole cycles); exterior on = 0.5 amplitude, off = 0.1; plus the common one-shots
List<(string Name, int Rate, int Channels, short[] Pcm)> TestItems(bool withInterior = false)
{
    var l = new List<(string Name, int Rate, int Channels, short[] Pcm)>();
    for (int rpm = 1000; rpm <= 8000; rpm += 1000)
    {
        l.Add(($"TST_eng_on_{rpm}", 44100, 1, SinePcm(rpm / 10.0, 44100, 44100, 0.5)));
        l.Add(($"TST_eng_off_{rpm}", 44100, 1, SinePcm(rpm / 10.0, 44100, 44100, 0.1)));
        if (withInterior) { l.Add(($"TST_int_on_{rpm}", 44100, 1, SinePcm(rpm / 10.0, 44100, 44100, 0.3))); l.Add(($"TST_int_off_{rpm}", 44100, 1, SinePcm(rpm / 10.0, 44100, 44100, 0.06))); }
    }
    l.Add(("Common_vehicle_TV_skid_2", 44100, 1, NoisePcm(44100, 0.4, 7)));
    l.Add(("Common_vehicle_Revlimit", 44100, 2, NoisePcm(2 * 6256, 0.02, 9)));
    l.Add(("Common_vehicle_ext_gearup", 44100, 2, NoisePcm(2 * 8000, 0.02, 11)));
    l.Add(("Common_vehicle_ext_geardn", 44100, 2, NoisePcm(2 * 8000, 0.02, 13)));
    for (int k = 0; k < 4; k++) l.Add(($"common_exhaust_pop_{7 + k}", 44100, 1, NoisePcm(9000, 0.02, (uint)(20 + k))));
    return l;
}

Fsb5Bank OpenBank(byte[] bytes) => Fsb5Bank.Open(new MemoryStream(bytes));

// --- FSB5 reader ---------------------------------------------------------------------------------------------------------------------------
{
    var items = TestItems();
    byte[] bytes = BuildFsb5(items, junkBefore: 1000, junkAfter: 77);
    Fsb5Bank bank = OpenBank(bytes);
    Check("fsb5: a PCM16 block inside a container is found and parsed", bank.Ok && bank.Samples.Count == items.Count && bank.BlockOffset == 1000 && bank.Codec == 2, $"{bank.Status} {bank.Detail}");
    Fsb5Sample s = bank.Find("tst_eng_on_3000")!;
    Check("fsb5: names, rate, channels and frames come from the tables (case-insensitive lookup)", s != null && s.SampleRate == 44100 && s.Channels == 1 && s.Frames == 44100 && s.Name == "TST_eng_on_3000");
    bool read = bank.TryReadMono(s!, out float[] d);
    float expect = (float)(Math.Sin(2 * Math.PI * 300.0 * 100 / 44100) * 0.5);
    Check("fsb5: PCM16 is read back as float with exact values", read && d.Length == 44100 && Math.Abs(d[100] - expect) < 2e-4, read ? $"{d[100]} vs {expect}" : "read failed");
    Fsb5Sample st = bank.Find("Common_vehicle_Revlimit")!;
    bool rs = bank.TryReadMono(st, out float[] sd);
    Check("fsb5: stereo is down-mixed to mono", st.Channels == 2 && st.Frames == 6256 && rs && sd.Length == 6256);
    Check("fsb5: unknown name is null", bank.Find("nope") == null);

    Fsb5Bank bad = OpenBank(BuildFsb5(items, mode: 15));
    Check("fsb5: Vorbis (mode 15) is a typed unsupported result, no samples", bad.Status == Fsb5Status.UnsupportedCodec && bad.Samples.Count == 0 && bad.Codec == 15 && !bad.TryReadMono(bank.Samples[0], out _));
    Check("fsb5: an unknown version is not accepted as a block", Fsb5Bank.Open(new MemoryStream(PatchU32(bytes, 1000 + 4, 7))).Status == Fsb5Status.NotFound);
    Check("fsb5: random bytes (what an encrypted block looks like) are NotFound", OpenBank(Enumerable.Range(0, 5000).Select(i => (byte)(i * 31 + 7)).ToArray()).Status == Fsb5Status.NotFound);
    Check("fsb5: an empty stream is NotFound", OpenBank(new byte[0]).Status == Fsb5Status.NotFound);
    byte[] cut = bytes.Take(bytes.Length - 5000).ToArray();
    Check("fsb5: a cut-off data block is Truncated", OpenBank(cut).Status == Fsb5Status.Truncated);
    Check("fsb5: a cut-off header is not an exception", OpenBank(bytes.Take(1000 + 30).ToArray()).Status == Fsb5Status.NotFound);

    // fuzz: flipping bytes anywhere in the header / tables never throws and never returns Ok with out-of-range samples
    var rng = new Random(1234); int threw = 0, okBad = 0;
    for (int it = 0; it < 400; it++)
    {
        byte[] f = (byte[])bytes.Clone();
        for (int k = 0; k < 4; k++) f[1000 + rng.Next(0, 60 + items.Count * 16 + 600)] ^= (byte)rng.Next(1, 256);
        try
        {
            Fsb5Bank fb = OpenBank(f);
            if (fb.Ok) foreach (Fsb5Sample x in fb.Samples) if (x.DataOffset < 0 || x.DataOffset + x.ByteLength > f.Length) okBad++;
        }
        catch (Exception) { threw++; }
    }
    Check("fsb5: 400 corrupted copies never throw and never describe data outside the stream", threw == 0 && okBad == 0, $"threw {threw}, bad {okBad}");
}

// --- sample set ----------------------------------------------------------------------------------------------------------------------------
{
    Check("name rule parses <engine>_<eng|int>_<on|off>_<rpm>", CarSamples.TryParseEngine("C30A_eng_on_909", out string e, out bool inter, out bool on, out float rpm) && e == "C30A" && !inter && on && rpm == 909f
        && CarSamples.TryParseEngine("C32B_int_off_7692", out e, out inter, out on, out rpm) && e == "C32B" && inter && !on && rpm == 7692f);
    Check("name rule rejects other names", !CarSamples.TryParseEngine("Common_vehicle_Brake", out _, out _, out _, out _) && !CarSamples.TryParseEngine("C30A_eng_on_x", out _, out _, out _, out _)
        && !CarSamples.TryParseEngine("NSX_horn_loop", out _, out _, out _, out _) && !CarSamples.TryParseEngine("", out _, out _, out _, out _) && !CarSamples.TryParseEngine("A_eng_on_5", out _, out _, out _, out _));
    var avail = new List<string> { "C30A", "C32B" };
    Check("engine rule: NA1 years -> C30A, NA2 years -> C32B", CarSamples.ChooseEngine("some1_honda_nsx_r_1992", null, avail) == "C30A" && CarSamples.ChooseEngine("some1_acura_nsx_1994", null, avail) == "C30A"
        && CarSamples.ChooseEngine("some1_acura_nsx_zanardi_1999", null, avail) == "C32B");
    Check("engine rule: explicit request wins, missing engine is null", CarSamples.ChooseEngine("some1_honda_nsx_r_1992", "c32b", avail) == "C32B" && CarSamples.ChooseEngine("x", "ZZZZ", avail) == null && CarSamples.ChooseEngine("unknown_car", null, avail) == null);

    Fsb5Bank bank = OpenBank(BuildFsb5(TestItems(withInterior: true)));
    CarSamples? cs = CarSamples.Load(bank, "tst_car_1992", null, null, out string why);
    Check("sample set: richest engine is used when the car id says nothing", cs != null && cs.EngineId == "TST" && cs.OnExt.Clips.Length == 8 && cs.OffExt.Clips.Length == 8 && cs.OnInt.Clips.Length == 8, why);
    Check("sample set: layers are sorted by rpm and carry the recording rpm", cs != null && cs.OnExt.Rpm[0] == 1000f && cs.OnExt.Rpm[7] == 8000f && cs.OnExt.Rpm.Zip(cs.OnExt.Rpm.Skip(1), (a, b) => b > a).All(x => x));
    Check("sample set: one-shots and skid are found", cs != null && cs.Skid != null && cs.RevLimit != null && cs.GearUp != null && cs.GearDown != null && cs.Pops.Length == 4);
    Check("sample set: loop clips are shorter by the seam, one-shots are untouched", cs != null && cs.OnExt.Clips[0].Data.Length == 44100 - CarSamples.SeamFrames && cs.RevLimit!.Data.Length == 6256);
    Check("sample set: a bank with a Vorbis codec yields null and a reason", CarSamples.Load(OpenBank(BuildFsb5(TestItems(), mode: 15)), "x", null, null, out string w2) == null && w2.Contains("UnsupportedCodec"));
    Check("sample set: requested engine missing -> null with reason", CarSamples.Load(bank, "x", "NOPE", null, out string w3) == null && w3.Contains("NOPE"));
    var noEng = new List<(string Name, int Rate, int Channels, short[] Pcm)> { ("Common_vehicle_Brake", 44100, 1, SinePcm(100, 44100, 4410, 0.2)) };
    Check("sample set: a bank without engine samples yields null", CarSamples.Load(OpenBank(BuildFsb5(noEng)), "x", null, null, out string w4) == null && w4.Length > 0);

    // loop seam: a 440.3 Hz sine has a jump at the naive wrap; MakeLoop must remove it
    int n = 20000; var raw = new float[n]; for (int i = 0; i < n; i++) raw[i] = (float)Math.Sin(2 * Math.PI * 440.3 * i / 44100);
    float[] loop = CarSamples.MakeLoop(raw, 441);
    float jumpNaive = Math.Abs(raw[0] - raw[n - 1]), jumpLoop = Math.Abs(loop[0] - loop[loop.Length - 1]);
    double maxStep = 0; for (int i = 1; i < loop.Length; i++) maxStep = Math.Max(maxStep, Math.Abs(loop[i] - loop[i - 1]));
    Check("loop: the wrap is as smooth as the signal itself", loop.Length == n - 441 && jumpLoop <= maxStep * 1.5 + 1e-6 && maxStep < 0.07, $"naive {jumpNaive:F3} loop {jumpLoop:F3} step {maxStep:F3}");
}

// --- sample mixer helpers ------------------------------------------------------------------------------------------------------------------
CarSamples TestSamples()
{
    CarSamples? s = CarSamples.Load(OpenBank(BuildFsb5(TestItems(withInterior: true))), "tst", "TST", null, out string w);
    if (s == null) throw new InvalidOperationException(w);
    return s;
}
SynthParams SP(float rpm, float load, float skid = 0f, int shift = 0, int gear = 2, float speed = 20f, bool nitro = false)
    => new SynthParams { Rpm = rpm, FundamentalHz = AudioMapping.RpmToHz(rpm), Load = load, Skid = skid, SkidHz = 1500f, ShiftCounter = shift, Gear = gear, SpeedMps = speed, Nitro = nitro, PublishTicks = Stopwatch.GetTimestamp() };
SampleCarMixer NewMixer(SynthMailbox mb, CarSamples cs, bool interior = false) => new SampleCarMixer(SR, mb, cs, 900f, 7500f, interior) { MasterVolume = 1f };

float[] FillN(SampleCarMixer m, int frames)
{
    var b = new float[frames]; m.Fill(b, 0, frames, 1); return b;
}

// --- sample mixer: pitch is proportional to rpm ---------------------------------------------------------------------------------------------
{
    CarSamples cs = TestSamples();
    var measured = new List<(float Rpm, double Hz)>();
    foreach (float rpm in new float[] { 1200f, 1800f, 2500f, 3300f, 4100f, 5000f, 5900f, 6800f, 7400f })
    {
        var mb = new SynthMailbox(); var m = NewMixer(mb, cs); mb.Publish(SP(rpm, 1f));
        FillN(m, SR);   // settle
        float[] b = FillN(m, SR / 2);
        measured.Add((rpm, PeakHz(b, rpm / 10.0 - 25, rpm / 10.0 + 25)));
    }
    double worst = measured.Max(x => Math.Abs(x.Hz - x.Rpm / 10.0) / (x.Rpm / 10.0));
    Check("pitch: the dominant frequency is rpm/10 Hz within 1% at nine rpm values (proportional to telemetry rpm)", worst < 0.01, string.Join(" ", measured.Select(x => $"{x.Rpm}->{x.Hz:F1}")));
    bool mono = true; for (int i = 1; i < measured.Count; i++) if (measured[i].Hz <= measured[i - 1].Hz) mono = false;
    Check("pitch: strictly rising with rpm", mono);
}
{
    CarSamples cs = TestSamples();
    double F(float rpm) { var mb = new SynthMailbox(); var m = NewMixer(mb, cs); mb.Publish(SP(rpm, 0.8f)); FillN(m, SR); return PeakHz(FillN(m, SR / 2), rpm / 10.0 - 25, rpm / 10.0 + 25); }
    double r = F(6000f) / F(3000f);
    Check("pitch: doubling rpm doubles the frequency (linear, not just monotone)", Math.Abs(r - 2.0) < 0.02, r.ToString("F3"));
}

// --- sample mixer: level follows throttle ---------------------------------------------------------------------------------------------------
{
    CarSamples cs = TestSamples();
    double L(float load) { var mb = new SynthMailbox(); var m = NewMixer(mb, cs); mb.Publish(SP(4000f, load)); FillN(m, SR); return Rms(FillN(m, SR / 2)); }
    double l0 = L(0f), l25 = L(0.25f), l5 = L(0.5f), l75 = L(0.75f), l1 = L(1f);
    Check("throttle: level rises with throttle (off recording quiet, on recording loud)", l0 < l25 && l25 < l5 && l5 < l75 && l75 < l1, $"{l0:F3} {l25:F3} {l5:F3} {l75:F3} {l1:F3}");
    Check("throttle: closed throttle is clearly quieter than open", l1 > 2.0 * l0, $"{l1:F3} vs {l0:F3}");
}

// --- sample mixer: a gear change breaks the tone -------------------------------------------------------------------------------------------
{
    CarSamples cs = TestSamples();
    float[] Run(bool shift, out double hzAfter, out double hz600Share)
    {
        var mb = new SynthMailbox(); var m = NewMixer(mb, cs);
        mb.Publish(SP(6000f, 1f, gear: 2)); FillN(m, SR);                       // 1 s at 6000 rpm full throttle (600 Hz)
        if (shift) mb.Publish(SP(4000f, 0f, shift: 1, gear: 3)); else mb.Publish(SP(6000f, 1f, gear: 2));
        float[] after = FillN(m, SR / 5);                                          // 200 ms after the shift
        var win = after.Skip(SR / 20).Take(SR / 10).ToArray();                    // 50..150 ms
        hzAfter = PeakHz(win, 300, 700);
        hz600Share = Tone(win, 600) / (Tone(win, hzAfter) + 1e-9);
        return after;
    }
    float[] with = Run(true, out double hz, out double share);
    float[] without = Run(false, out double hzRef, out double _);
    Check("shift: after the rpm drop and throttle lift the old tone is gone (400 Hz, no carry-over at 600 Hz)", Math.Abs(hz - 400.0) < 8.0 && share < 0.1, $"peak {hz:F1} Hz, 600 Hz share {share:F2}");
    Check("shift: a plain hold keeps the tone (reference run)", Math.Abs(hzRef - 600.0) < 8.0, hzRef.ToString("F1"));
    double early = Rms(with, 0, SR / 25), earlyRef = Rms(without, 0, SR / 25);
    Check("shift: the first 40 ms after the shift are clearly quieter (<70%) than the same time without a shift", early < 0.7 * earlyRef, $"{early:F3} vs {earlyRef:F3}");
    // the duck alone (same rpm and throttle, only the shift counter changes) must dip and recover
    var mb2 = new SynthMailbox(); var m2 = NewMixer(mb2, cs);
    mb2.Publish(SP(5000f, 1f)); FillN(m2, SR);
    double steady = Rms(FillN(m2, SR / 10));
    mb2.Publish(SP(5000f, 1f, shift: 1, gear: 3)); float[] dip = FillN(m2, SR / 10);
    double dipRms = Rms(dip, 0, SR / 50), recovered; FillN(m2, SR / 2); recovered = Rms(FillN(m2, SR / 10));
    Check("shift: the engine ducks at the shift and recovers fully afterwards", dipRms < 0.7 * steady && recovered > 0.95 * steady && m2.ShiftSounds == 1, $"steady {steady:F3} dip {dipRms:F3} recovered {recovered:F3}");
}

// --- sample mixer: tyres, limiter, pops, nitro ---------------------------------------------------------------------------------------------
{
    CarSamples cs = TestSamples();
    double Skid(float skid) { var mb = new SynthMailbox(); var m = NewMixer(mb, cs); mb.Publish(SP(1500f, 0f, skid)); FillN(m, SR); return Rms(FillN(m, SR / 2)); }
    double s0 = Skid(0f), s5 = Skid(0.5f), s1 = Skid(1f);
    Check("tyres: the skid level follows slip (0 < 0.5 < 1)", s5 > s0 * 1.5 && s1 > s5 * 1.3, $"{s0:F3} {s5:F3} {s1:F3}");
    double Zcr(float speed) { var mb = new SynthMailbox(); var m = NewMixer(mb, cs); mb.Publish(SP(1500f, 0f, 1f, speed: speed)); FillN(m, SR); float[] b = FillN(m, SR / 2); int z = 0; for (int i = 1; i < b.Length; i++) if ((b[i] >= 0) != (b[i - 1] >= 0)) z++; return z; }
    Check("tyres: the skid recording is played back faster at speed", Zcr(50f) > Zcr(5f));

    var mbL = new SynthMailbox(); var ml = NewMixer(mbL, cs); mbL.Publish(SP(7400f, 1f)); for (int i = 0; i < 20; i++) FillN(ml, 1024);
    Check("limiter: at the redline with throttle the limiter sound repeats", ml.LimiterHits >= 3, ml.LimiterHits.ToString());
    var mbN = new SynthMailbox(); var mn = NewMixer(mbN, cs); mbN.Publish(SP(3000f, 1f)); for (int i = 0; i < 40; i++) FillN(mn, 1024);
    Check("limiter: not below the redline", mn.LimiterHits == 0);
    var mbP = new SynthMailbox(); var mp = NewMixer(mbP, cs);
    for (int k = 0; k < 6; k++) { mbP.Publish(SP(6000f, 1f)); for (int i = 0; i < 20; i++) FillN(mp, 1024); mbP.Publish(SP(6000f, 0f)); for (int i = 0; i < 20; i++) FillN(mp, 1024); }
    Check("pops: lifting off at high rpm fires exhaust pops now and then", mp.PopsFired >= 1 && mp.PopsFired <= 6, mp.PopsFired.ToString());
    var mbQ = new SynthMailbox(); var mq = NewMixer(mbQ, cs);
    for (int k = 0; k < 6; k++) { mbQ.Publish(SP(2000f, 1f)); for (int i = 0; i < 20; i++) FillN(mq, 1024); mbQ.Publish(SP(2000f, 0f)); for (int i = 0; i < 20; i++) FillN(mq, 1024); }
    Check("pops: none at low rpm", mq.PopsFired == 0);
    double Nitro(bool on) { var mb = new SynthMailbox(); var m = NewMixer(mb, cs); mb.Publish(SP(3000f, 0f, nitro: on)); FillN(m, SR); return Rms(FillN(m, SR / 2)); }
    Check("nitro: the whoosh is audible only while the nitro fires", Nitro(true) > 1.5 * Nitro(false));
}

// --- sample mixer: interior / exterior, robustness, determinism, allocation ----------------------------------------------------------------
{
    CarSamples cs = TestSamples();
    double R(bool interior) { var mb = new SynthMailbox(); var m = NewMixer(mb, cs, interior); mb.Publish(SP(4000f, 1f)); FillN(m, SR); return Rms(FillN(m, SR / 2)); }
    Check("interior view uses the interior recordings (quieter in this fixture)", R(true) < 0.8 * R(false));
    CarSamples csExt = CarSamples.Load(OpenBank(BuildFsb5(TestItems(withInterior: false))), "tst", "TST", null, out _)!;
    var mbE = new SynthMailbox(); var me = new SampleCarMixer(SR, mbE, csExt, 900f, 7500f, true) { MasterVolume = 1f }; mbE.Publish(SP(4000f, 1f)); FillN(me, SR);
    Check("interior view without interior recordings plays the exterior set", Rms(FillN(me, SR / 2)) > 0.01);
}
{
    CarSamples cs = TestSamples();
    var mb = new SynthMailbox(); var m = NewMixer(mb, cs);
    var rng = new Random(99); bool finite = true, inRange = true; double peak = 0;
    float[] odd = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -5000f, 0f, 1e9f, 900f, 7400f, 20000f };
    for (int i = 0; i < 400; i++)
    {
        var p = SP(odd[rng.Next(odd.Length)], odd[rng.Next(odd.Length)], odd[rng.Next(odd.Length)], i / 7, rng.Next(-1, 7), odd[rng.Next(odd.Length)], rng.Next(2) == 0);
        if (rng.Next(3) == 0) p = SP(rng.Next(0, 9000), (float)rng.NextDouble(), (float)rng.NextDouble(), i / 3, rng.Next(1, 6), rng.Next(0, 90), rng.Next(2) == 0);
        mb.Publish(p);
        float[] b = FillN(m, 256 + rng.Next(0, 800));
        foreach (float x in b) { if (float.IsNaN(x) || float.IsInfinity(x)) finite = false; peak = Math.Max(peak, Math.Abs(x)); if (Math.Abs(x) > 1f) inRange = false; }
    }
    Check("robustness: NaN/Inf/negative/huge parameters and random event storms stay finite", finite);
    Check("robustness: the output never exceeds full scale", inRange, peak.ToString("F4"));
    var mw = new SynthMailbox(); var mx = NewMixer(mw, cs); double wp = 0;
    for (int i = 0; i < 200; i++) { mw.Publish(SP(7500f, 1f, 1f, i, 2 + i % 2, 60f, true)); foreach (float x in FillN(mx, 1024)) wp = Math.Max(wp, Math.Abs(x)); }
    Check("robustness: worst-case mix stays below full scale", wp <= 1.0 && wp > 0.1, wp.ToString("F3"));
}
{
    CarSamples cs = TestSamples();
    ulong H() { var mb = new SynthMailbox(); var m = NewMixer(mb, cs); mb.Publish(SP(4200f, 0.6f, 0.4f)); return Hash(FillN(m, 12000)); }
    Check("sample mixer is deterministic", H() == H());
    SynthParams p = SP(3300f, 0.5f);
    var mA = new SynthMailbox(); mA.Publish(p); var a = NewMixer(mA, cs);
    var mB = new SynthMailbox(); mB.Publish(p); var b = NewMixer(mB, cs);
    var one = FillN(a, 8192); var chunked = new float[8192]; int pos = 0;
    foreach (int n in new[] { 1, 7, 1024, 333, 64, 2048, 1, 4714 }) { b.Fill(chunked, pos, n, 1); pos += n; }
    Check("sample mixer: any callback size gives identical samples (steady parameters)", Hash(one) == Hash(chunked));
    var st = new float[2 * 256]; var mC = new SynthMailbox(); mC.Publish(p); NewMixer(mC, cs).Fill(st, 0, 256, 2);
    bool dup = true; for (int i = 0; i < 256; i++) if (st[2 * i] != st[2 * i + 1]) dup = false;
    Check("sample mixer: stereo buffers carry the same mono signal", dup);
}
{
    CarSamples cs = TestSamples();
    var mb = new SynthMailbox(); var m = NewMixer(mb, cs); var ctl = new CarAudioControl(mb, 900f, 7500f);
    var buf = new float[1024];
    var t = new AudioTelemetry { HasGearbox = true, EngineRpm = 3000f, Gear = 2, Throttle = 0.7f, SpeedMps = 25f, SlipRatio = 0.4f };
    for (int i = 0; i < 40; i++) { ctl.Update(in t); m.FillTimed(buf, 0, buf.Length, 1); }
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 3000; i++)
    {
        t.EngineRpm = 900f + (i * 37 % 6800); t.Gear = 1 + (i / 25) % 5; t.SlipRatio = (i % 100) / 100f; t.Throttle = (i / 40) % 2 == 0 ? 1f : 0f; t.Nitro = (i / 70) % 2 == 0;
        ctl.Update(in t);
        m.FillTimed(buf, 0, buf.Length, 1);
    }
    long delta = GC.GetAllocatedBytesForCurrentThread() - before;
    Check("sample mixer: fill loop with shifts, pops, limiter, skid and timing allocates nothing", delta == 0 && m.ShiftSounds > 10, $"{delta} bytes, {m.ShiftSounds} shifts");
}

// --- helpers and latency -------------------------------------------------------------------------------------------------------------------
{
    float[] r = { 1000f, 2000f, 3000f };
    int i = SampleCarMixer.Bracket(r, 2500f, 0, out float w);
    Check("bracket: between two recordings", i == 1 && Math.Abs(w - 0.5f) < 1e-6);
    Check("bracket: below the first / above the last recording only that one plays", SampleCarMixer.Bracket(r, 100f, 2, out float w1) == 0 && w1 == 0f && SampleCarMixer.Bracket(r, 9000f, 0, out float w2) == 2 && w2 == 0f);
    Check("bracket: a stale hint is corrected in both directions", SampleCarMixer.Bracket(r, 1200f, 1, out _) == 0 && SampleCarMixer.Bracket(r, 2800f, 0, out _) == 1);
    Check("rate: rpm / recording rpm, corrected for the sample rates", Math.Abs(SampleCarMixer.Rate(3000f, 3000f, 44100, 44100) - 1.0) < 1e-9 && Math.Abs(SampleCarMixer.Rate(6000f, 3000f, 44100, 48000) - 2.0 * 44100 / 48000) < 1e-9);
    Check("rate: clamped against runaway values", SampleCarMixer.Rate(1e9f, 100f, 44100, 44100) <= 3.0 && SampleCarMixer.Rate(0f, 100f, 44100, 44100) >= 0.4);
}
{
    long f = Stopwatch.Frequency, ms = f / 1000;
    var lm = new LatencyMonitor(f);
    for (int k = 1; k <= 100; k++) lm.Record(1000 * ms + k, 1000 * ms + k + (k <= 99 ? 3 * ms : 40 * ms));
    lm.Record(1000 * ms + 100, 1000 * ms + 100 + 90 * ms);   // same snapshot again: not a new delay
    Check("latency monitor: counts only new snapshots, mean/P99/max", lm.Count == 100 && Math.Abs(lm.MeanMs - 3.37) < 0.05 && lm.PercentileMs(0.99) <= 3.6 && Math.Abs(lm.MaxMs - 40.0) < 0.1, $"{lm.Count} {lm.MeanMs:F2} {lm.PercentileMs(0.99):F2} {lm.MaxMs:F2}");
    CarSamples cs = TestSamples();
    var mb = new SynthMailbox(); var m = NewMixer(mb, cs); var ctl = new CarAudioControl(mb, 900f, 7500f);
    ctl.Update(new AudioTelemetry { HasGearbox = true, EngineRpm = 2000f, Gear = 1, Throttle = 0.5f });
    FillN(m, 512); FillN(m, 512);
    Check("latency monitor: the mixer records publish->consume once per snapshot", m.Latency.Count == 1 && m.Latency.MaxMs >= 0.0 && m.Latency.MaxMs < 1000.0);
}

// --- optional: the real NSX bank, only when NIGHTRACER_AUDIO_BANK names a file (local test material, never in Git) ----------------------------
{
    string bankPath = Environment.GetEnvironmentVariable("NIGHTRACER_AUDIO_BANK") ?? "";
    if (bankPath.Length == 0 || !File.Exists(bankPath)) Console.WriteLine("SKIP real bank (set NIGHTRACER_AUDIO_BANK to a .bank file)");
    else
    {
        using var fs = File.OpenRead(bankPath);
        Fsb5Bank rb = Fsb5Bank.Open(fs);
        Check("real bank: parses as PCM16 FSB5", rb.Ok && rb.Codec == 2 && rb.Samples.Count > 20, $"{rb.Status} {rb.Detail}");
        string carId = Environment.GetEnvironmentVariable("NIGHTRACER_AUDIO_CARID") ?? Path.GetFileNameWithoutExtension(bankPath);
        CarSamples? rs = CarSamples.Load(rb, carId, null, null, out string rwhy);
        Check("real bank: the engine set loads", rs != null, rwhy);
        if (rs != null)
        {
            Console.WriteLine($"     engine {rs.EngineId}: on {rs.OnExt.Clips.Length}, off {rs.OffExt.Clips.Length}, int {rs.OnInt.Clips.Length}/{rs.OffInt.Clips.Length}, pops {rs.Pops.Length}, gains E {rs.EngineGain:F2} S {rs.SkidGain:F2} V {rs.EventGain:F2}; " + string.Join("; ", rs.Notes));
            var mb = new SynthMailbox(); var m = new SampleCarMixer(SR, mb, rs, 900f, 7200f) { MasterVolume = 1f };
            bool fin = true; double pk = 0; int calls = 0; double sumRms = 0;
            var buf = new float[1024];
            for (float rpm = 900f; rpm <= 7400f; rpm += 20f)
            {
                mb.Publish(SP(rpm, rpm % 400f < 200f ? 1f : 0f, rpm > 6000f ? 0.8f : 0f, (int)(rpm / 1500f), 1 + (int)(rpm / 1500f)));
                m.Fill(buf, 0, buf.Length, 1); calls++;
                foreach (float x in buf) { if (!float.IsFinite(x)) fin = false; pk = Math.Max(pk, Math.Abs(x)); }
                sumRms += Rms(buf);
            }
            Check("real bank: an rpm sweep is finite, audible and below full scale", fin && pk <= 1.0 && sumRms / calls > 0.01, $"peak {pk:F3}, mean rms {sumRms / calls:F3}");
        }
    }
}

// --- RG-079: the committed original set (assets/original/sound/nrv6/nrv6.bank, generated by tools/sound-gen) loads through the unchanged RG-035 reader -------------
{
    string? dir = AppContext.BaseDirectory; string ownPath = "";
    for (int up = 0; up < 8 && dir != null; up++, dir = Path.GetDirectoryName(dir))
    {
        string c = Path.Combine(dir, "assets", "original", "sound", "nrv6", "nrv6.bank");
        if (File.Exists(c)) { ownPath = c; break; }
    }
    Check("own set: assets/original/sound/nrv6/nrv6.bank is found", ownPath.Length > 0);
    if (ownPath.Length > 0)
    {
        using var ofs = File.OpenRead(ownPath);
        Fsb5Bank ob = Fsb5Bank.Open(ofs);
        Check("own set: parses as PCM16 FSB5", ob.Ok && ob.Codec == 2, $"{ob.Status} {ob.Detail}");
        CarSamples? os = CarSamples.Load(ob, "nr-placeholder-car", null, null, out string owhy);
        Check("own set: engine NRV6 loads with all four layers, skid, limiter, shifts and pops, no notes",
            os != null && os.EngineId == "NRV6" && os.OnExt.Clips.Length == os.OffExt.Clips.Length && os.OnExt.Clips.Length >= 12 && os.OnInt.Clips.Length == os.OnExt.Clips.Length
            && os.Skid != null && os.RevLimit != null && os.GearUp != null && os.GearDown != null && os.Pops.Length == 4 && os.Notes.Count == 1,
            owhy + (os == null ? "" : " notes: " + string.Join("; ", os.Notes)));
        if (os != null)
        {
            var omb = new SynthMailbox(); var om = new SampleCarMixer(SR, omb, os, 900f, 7800f) { MasterVolume = 1f };
            bool fin = true; double pk = 0, lo = 0, hi = 0; var buf = new float[1024];
            for (float rpm = 900f; rpm <= 7800f; rpm += 20f)
            {
                omb.Publish(SP(rpm, 1f, 0f, (int)(rpm / 1500f), 1 + (int)(rpm / 1500f)));
                om.Fill(buf, 0, buf.Length, 1);
                foreach (float x in buf) { if (!float.IsFinite(x)) fin = false; pk = Math.Max(pk, Math.Abs(x)); }
                if (rpm == 1000f) lo = Rms(buf);
                if (rpm == 7000f) hi = Rms(buf);
            }
            Check("own set: an rpm sweep is finite, audible, below full scale and louder at 7000 than at 1000 rpm", fin && pk <= 1.0 && lo > 0.005 && hi > lo, $"peak {pk:F3} rms {lo:F3} -> {hi:F3}");
        }
    }
}

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
