using NightRacer.Nitro;

// Dependency-free tests for NightRacer.Nitro (RG-034): exit code 0 = all passed, 1 = a check failed. No Unity, no physics.
var failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : "")}");
    if (!ok) failures++;
}

bool Near(float a, float b, float eps = 1e-3f) => MathF.Abs(a - b) <= eps;

NitroParams P() => new NitroParams { Capacity = 100f, DrainPerS = 25f, RegenPerS = 10f, RegenDelayS = 1.0f, MinLevelToStart = 20f };

const float Dt = 0.02f;

void Run(NitroMeter m, bool held, float seconds)
{
    int n = (int)MathF.Round(seconds / Dt);
    for (int i = 0; i < n; i++) m.Tick(held, Dt);
}

// --- 1. parameters -----------------------------------------------------------------------------------------------------------
{
    Check("defaults validate", new NitroParams().Validate(out _));
    foreach (var (name, mut) in new (string, Action<NitroParams>)[]
    {
        ("capacity 0", p => p.Capacity = 0f), ("capacity NaN", p => p.Capacity = float.NaN), ("drain 0", p => p.DrainPerS = 0f),
        ("regen negative", p => p.RegenPerS = -1f), ("delay negative", p => p.RegenDelayS = -1f), ("min above capacity", p => p.MinLevelToStart = 101f),
    })
    {
        var p = P(); mut(p);
        Check("invalid parameters rejected: " + name, !p.Validate(out string r) && r.Length > 0);
    }

    bool threw = false;
    try { new NitroMeter(new NitroParams { Capacity = -1f }); } catch (ArgumentException) { threw = true; }
    Check("constructor throws on invalid parameters", threw);
    var src = P();
    var meter = new NitroMeter(src);
    src.DrainPerS = 1000f;
    float before = meter.Level;
    meter.Tick(true, Dt);
    Check("meter keeps its own copy of the parameters", Near(before - meter.Level, 25f * Dt));
}

// --- 2. drain, request, start ------------------------------------------------------------------------------------------------
{
    var m = new NitroMeter(P());
    Check("starts full, ready, no request", Near(m.Level, 100f) && m.State == NitroState.Ready && m.Request == 0f && Near(m.Fraction, 1f));
    m.Tick(false, Dt);
    Check("not held: no request", m.Request == 0f && m.State == NitroState.Ready);
    m.Tick(true, Dt);
    Check("press starts a boost: request 1, state Active, first tick drained", m.Request == 1f && m.State == NitroState.Active && Near(m.Level, 100f - 25f * Dt));
    Run(m, true, 1.0f - Dt);
    Check("drain: 1 s of boost costs DrainPerS", Near(m.Level, 75f, 0.02f), m.Level.ToString());
    Run(m, true, 3.0f);
    Check("meter runs empty after capacity / drain seconds: level 0, request 0", m.Level == 0f && m.Request == 0f && m.State == NitroState.Cooldown, $"{m.Level} {m.Request} {m.State}");
}

// --- 3. empty meter and holding the key --------------------------------------------------------------------------------------
{
    var m = new NitroMeter(P());
    Run(m, true, 5.0f);   // empty at 4 s, then keep holding
    float levelAtEnd = m.Level;
    Check("holding the key after the meter ran empty does not restart the boost", m.Request == 0f && m.State != NitroState.Active);
    Run(m, true, 5.0f);
    Check("still no auto-restart at the minimum level while the key stays down; the meter regenerates", m.Request == 0f && m.Level > levelAtEnd && m.Level >= 20f, $"{m.Level}");
    m.Tick(false, Dt);
    m.Tick(true, Dt);
    Check("release and press again starts it once the level is above the minimum", m.Request == 1f && m.State == NitroState.Active);
}

// --- 4. cooldown (regen delay) and regen -------------------------------------------------------------------------------------
{
    var m = new NitroMeter(P());
    Run(m, true, 1.0f);   // level ~75
    m.Tick(false, Dt);    // release: delay starts
    float l0 = m.Level;
    Check("release: state Cooldown, request 0", m.State == NitroState.Cooldown && m.Request == 0f);
    Run(m, false, 0.9f);
    Check("no regeneration during the delay", Near(m.Level, l0) && m.State == NitroState.Cooldown, $"{m.Level} vs {l0}");
    m.Tick(true, Dt);
    Check("a press during the cooldown is ignored", m.Request == 0f && m.State != NitroState.Active);
    m.Tick(false, Dt);
    Run(m, false, 0.3f);
    Check("after the delay the meter regenerates at RegenPerS", m.Level > l0 + 0.5f && m.State == NitroState.Ready);
    float l1 = m.Level;
    Run(m, false, 1.0f);
    Check("regen rate: 1 s adds RegenPerS", Near(m.Level - l1, 10f, 0.25f), $"{m.Level - l1}");
    Run(m, false, 30f);
    Check("regeneration stops at Capacity", m.Level == 100f);
}

// --- 5. minimum level --------------------------------------------------------------------------------------------------------
{
    var m = new NitroMeter(P());
    Run(m, true, 3.2f);   // 100 - 80 = 20: still boosting
    Check("a running boost continues at the start minimum", m.State == NitroState.Active && Near(m.Level, 20f, 0.6f), $"{m.Level} {m.State}");
    Run(m, true, 0.8f);   // empty
    Run(m, false, 1.2f);  // delay over, regenerating from 0
    Check("below the minimum: Recharging", m.State == NitroState.Recharging && m.Level < 20f, $"{m.Level} {m.State}");
    m.Tick(false, Dt);
    m.Tick(true, Dt);
    Check("a press below the minimum does nothing", m.Request == 0f && m.State == NitroState.Recharging);
    m.Tick(false, Dt);
    Run(m, false, 2.0f);
    Check("reaching the minimum makes it Ready", m.State == NitroState.Ready && m.Level >= 20f, $"{m.Level} {m.State}");
    m.Tick(false, Dt);
    m.Tick(true, Dt);
    Check("then a press starts it", m.State == NitroState.Active);

    var z = new NitroMeter(new NitroParams { Capacity = 100f, DrainPerS = 100f, RegenPerS = 100f, RegenDelayS = 0f, MinLevelToStart = 50f });
    z.Tick(true, 0.5f);
    z.Tick(false, Dt);
    Check("zero delay: regeneration starts at once after a release", z.Level > 50f && z.State != NitroState.Cooldown, $"{z.Level} {z.State}");
}

// --- 6. robustness -----------------------------------------------------------------------------------------------------------
{
    var m = new NitroMeter(P());
    m.Tick(true, Dt);
    float l = m.Level;
    m.Tick(true, 0f);
    m.Tick(true, -1f);
    m.Tick(true, float.NaN);
    m.Tick(true, float.PositiveInfinity);
    Check("dt <= 0, NaN or infinity changes nothing (level kept, request kept)", m.Level == l && m.Request == 1f && float.IsFinite(m.Level));
    var big = new NitroMeter(P());
    big.Tick(true, 100f);
    Check("a huge dt cannot push the level below 0", big.Level == 0f && big.Request == 0f);
    m.Reset();
    Check("Reset restores a full, ready meter", m.Level == 100f && m.State == NitroState.Ready && m.Request == 0f);
}

// --- 7. determinism ----------------------------------------------------------------------------------------------------------
{
    int[] Sequence()
    {
        var m = new NitroMeter(P());
        var bits = new List<int>();
        for (int i = 0; i < 3000; i++)
        {
            m.Tick(((i / 37) % 3) != 0, Dt);
            bits.Add(BitConverter.SingleToInt32Bits(m.Level));
            bits.Add((int)m.State);
            bits.Add(BitConverter.SingleToInt32Bits(m.Request));
        }

        return bits.ToArray();
    }

    Check("determinism: two runs give bit-identical level, state and request", Sequence().AsSpan().SequenceEqual(Sequence()));
}

// --- 8. zero allocation per tick ---------------------------------------------------------------------------------------------
{
    var m = new NitroMeter(P());
    for (int i = 0; i < 2000; i++) m.Tick((i / 50) % 2 == 0, Dt);
    long before = GC.GetAllocatedBytesForCurrentThread();
    float acc = 0f;
    for (int i = 0; i < 200000; i++)
    {
        m.Tick((i / 77) % 3 != 0, Dt);
        acc += m.Request + m.Level + m.Fraction + (int)m.State;
    }

    long after = GC.GetAllocatedBytesForCurrentThread();
    Check($"zero bytes allocated over 200000 ticks (measured {after - before}, checksum {acc > 0})", after - before == 0);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;
