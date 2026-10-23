"""RG-079: first-party deterministic engine synthesizer (Python standard library only).

Physical idea, written from scratch (no code or data taken from another project, no recording, no ML, nothing fitted to any reference):
  firing pulses (one per cylinder, 4-stroke: every cylinder fires once per two revolutions) -> exhaust pipe (feedback comb delays, a fixed LENGTH in
  seconds, so the pipe resonance does not move with rpm, as in a real exhaust) -> muffler resonances (biquad peaks) -> tone lowpass,
  plus intake/exhaust turbulence noise that grows with load and rpm.
Every loop holds a whole number of engine cycles, so the pitch of a sample at R rpm is exactly its firing frequency and the loop closes cleanly.
The noise generator is a fixed xorshift32, so the same inputs give the same samples (same Python build: libm may differ by 1 ulp elsewhere).
"""
import math

SR = 44100


class Rng:
    """xorshift32, so results do not depend on the Python `random` implementation."""

    def __init__(self, seed):
        self.s = (seed * 2654435761 + 12345) & 0xFFFFFFFF or 1

    def next(self):
        s = self.s
        s ^= (s << 13) & 0xFFFFFFFF
        s ^= s >> 17
        s ^= (s << 5) & 0xFFFFFFFF
        self.s = s
        return s

    def uni(self):
        """-1 .. 1"""
        return (self.next() >> 8) / 8388608.0 - 1.0


# ---- small filters (state-light, per-sample) -------------------------------------------------------------------------------------------------

def biquad(x, b0, b1, b2, a1, a2):
    y = [0.0] * len(x)
    x1 = x2 = y1 = y2 = 0.0
    for i, v in enumerate(x):
        o = b0 * v + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1 = x1, v
        y2, y1 = y1, o
        y[i] = o
    return y


def _rbj(kind, f0, q, gain_db=0.0):
    w = 2 * math.pi * f0 / SR
    cw, sw = math.cos(w), math.sin(w)
    al = sw / (2 * q)
    a = 10 ** (gain_db / 40)
    if kind == "lp":
        b = ((1 - cw) / 2, 1 - cw, (1 - cw) / 2)
        a0, a1, a2 = 1 + al, -2 * cw, 1 - al
    elif kind == "hp":
        b = ((1 + cw) / 2, -(1 + cw), (1 + cw) / 2)
        a0, a1, a2 = 1 + al, -2 * cw, 1 - al
    elif kind == "bp":
        b = (al, 0.0, -al)
        a0, a1, a2 = 1 + al, -2 * cw, 1 - al
    elif kind == "peak":
        b = (1 + al * a, -2 * cw, 1 - al * a)
        a0, a1, a2 = 1 + al / a, -2 * cw, 1 - al / a
    else:
        raise ValueError(kind)
    return b[0] / a0, b[1] / a0, b[2] / a0, a1 / a0, a2 / a0


def filt(x, kind, f0, q=0.707, gain_db=0.0):
    return biquad(x, *_rbj(kind, f0, q, gain_db))


def circular(fn, x):
    """Runs a linear filter over the loop twice and keeps the second pass, so the loop closes without a state jump."""
    n = len(x)
    return fn(x + x)[n:]


def comb(x, delay, gain, damp):
    """y[n] = x[n] + gain * lowpass(y[n-delay]); the lowpass (one pole, `damp` 0..1) makes the echoes duller, like a lossy pipe."""
    y = [0.0] * len(x)
    lp = 0.0
    for i in range(len(x)):
        fb = y[i - delay] if i >= delay else 0.0
        lp += damp * (fb - lp)
        y[i] = x[i] + gain * lp
    return y


# ---- engine ----------------------------------------------------------------------------------------------------------------------------------

class EngineModel:
    """Parameters of the synthetic engine "NRV6" (a generic 3.0 l V6; published textbook values, not measured from any car)."""
    engine_id = "NRV6"
    cylinders = 6
    idle_rpm = 900.0
    redline_rpm = 7800.0
    # fixed per-cylinder character repeated every cycle: amplitude and firing-time jitter (fraction of the firing interval)
    cyl_amp = (1.00, 0.93, 1.06, 0.97, 1.03, 0.91)
    cyl_jit = (0.000, 0.035, -0.020, 0.028, -0.032, 0.012)
    pipe_ms = (6.2, 2.1)          # two exhaust path lengths (about 1.0 m and 0.35 m of hot gas at ~600 m/s round trip)
    muffler = ((260.0, 1.6, 7.0), (880.0, 1.2, 5.0))   # (Hz, Q, dB) peaks


def loop_geometry(rpm, seconds=1.0):
    """Whole engine cycles (2 revolutions) per loop: returns (cycles, frames)."""
    cycle_s = 120.0 / rpm
    cycles = max(1, int(round(seconds / cycle_s)))
    return cycles, int(round(cycles * cycle_s * SR))


def render_engine(rpm, load, view="ext", model=EngineModel, seed=1):
    """One seamless engine loop (floats, unnormalised) at `rpm`. load: 1 = throttle open ('on'), ~0 = closed ('off', engine braking)."""
    cycles, n = loop_geometry(rpm)
    rng = Rng(seed * 1000 + int(rpm))
    rpm_t = min(1.0, rpm / model.redline_rpm)
    pulse = [0.0] * n
    firings = cycles * model.cylinders
    # pulse shape: difference of two exponentials. Open throttle = sharp and strong, closed throttle = soft and weak (pumping losses)
    tau1 = (0.00055 if load > 0.5 else 0.0012) * (1.0 - 0.15 * rpm_t)
    tau2 = tau1 * 2.6
    amp_base = (1.0 if load > 0.5 else 0.16) * (0.60 + 0.80 * rpm_t) * (1.0 + 0.9 * rpm_t * rpm_t)
    plen = int(0.025 * SR)
    shape = [(math.exp(-k / (tau1 * SR)) - math.exp(-k / (tau2 * SR))) for k in range(plen)]
    for f in range(firings):
        c = f % model.cylinders
        t = (f + model.cyl_jit[c]) / firings * n
        a = amp_base * model.cyl_amp[c] * (1.0 + 0.04 * rng.uni())
        i0 = int(t)
        frac = t - i0
        for k in range(plen):
            j = (i0 + k) % n
            # linear split between the two nearest samples keeps the firing time sub-sample accurate
            pulse[j] += a * shape[k] * (1.0 - frac)
            pulse[(j + 1) % n] += a * shape[k] * frac
    # exhaust pipes
    d1, d2 = (max(2, int(round(ms * 1e-3 * SR))) for ms in model.pipe_ms)
    g1 = 0.62 if load > 0.5 else 0.45
    p1 = circular(lambda s: comb(s, d1, g1, 0.55), pulse)
    p2 = circular(lambda s: comb(s, d2, 0.40, 0.45), pulse)
    x = [a + 0.7 * b for a, b in zip(p1, p2)]
    # turbulence: low-passed noise, louder with load and rpm, pulsed at the firing rate
    noise = [rng.uni() for _ in range(n)]
    noise = filt(noise, "lp", 1400.0 + 2200.0 * rpm_t)
    turb = (0.012 + 0.05 * (1.0 if load > 0.5 else 0.25)) * (0.3 + 0.7 * rpm_t)
    for i in range(n):
        x[i] += turb * noise[i] * (1.0 + 4.0 * max(0.0, pulse[i]) / max(1e-9, amp_base))
    # muffler resonances and tone
    for hz, q, db in model.muffler:
        x = circular(lambda s, hz=hz, q=q, db=db: filt(s, "peak", hz, q, db), x)
    x = circular(lambda s: filt(s, "hp", 32.0), x)
    if view == "int":
        x = circular(lambda s: filt(s, "lp", 1100.0 + 600.0 * rpm_t, 0.9), x)
        x = circular(lambda s: filt(s, "peak", 95.0, 1.0, 6.0), x)
    else:
        x = circular(lambda s: filt(s, "lp", (4200.0 if load > 0.5 else 2600.0) + 1500.0 * rpm_t), x)
    return [math.tanh(0.45 * v) for v in x]


# ---- one-shots and loops that are not the engine -----------------------------------------------------------------------------------------------

def render_skid(seed=77, seconds=1.2):
    """Tyre scrub: band-limited noise around 1.5-3 kHz with a slow wobble (a loop: the wobble has whole periods)."""
    n = int(seconds * SR)
    rng = Rng(seed)
    x = [rng.uni() for _ in range(n)]
    x = circular(lambda s: filt(s, "bp", 2100.0, 0.8), x)
    x = circular(lambda s: filt(s, "peak", 3200.0, 1.5, 4.0), x)
    for i in range(n):
        x[i] *= 0.75 + 0.25 * math.sin(2 * math.pi * 6.0 * i / n * seconds) * math.sin(2 * math.pi * 1.0 * i / n * seconds)
    return x


def render_revlimit(rpm=7800.0, seconds=0.14, seed=5):
    """Fuel-cut stutter: a few hard cylinder bangs separated by silence (the mixer plays it as a one-shot when the limiter is hit)."""
    n = int(seconds * SR)
    out = [0.0] * n
    for b in range(4):
        part = render_engine(rpm * 0.9, 1.0, "ext", seed=seed + b)
        a = int(b * seconds * SR / 4)
        for k in range(int(0.02 * SR)):
            if a + k < n:
                out[a + k] += part[k] * (1.0 - k / (0.02 * SR))
    return out


def render_gear(up, seed=11):
    """Gear change: a short mechanical thunk (low sine drop + a filtered click). Up = higher click, down = a lower thump."""
    n = int(0.16 * SR)
    rng = Rng(seed)
    out = [0.0] * n
    f0 = 110.0 if up else 78.0
    for i in range(n):
        t = i / SR
        env = math.exp(-t / 0.035)
        out[i] = 0.9 * env * math.sin(2 * math.pi * (f0 * (1.0 - 0.35 * t / 0.16)) * t)
        if i < int(0.012 * SR):
            out[i] += 0.5 * rng.uni() * (1.0 - i / (0.012 * SR))
    return filt(out, "lp", 1800.0 if up else 1200.0)


def render_pop(k, seed=21):
    """Exhaust pop: a burst of low-passed noise with a fast decay; four variants of different length."""
    n = int((0.07 + 0.02 * k) * SR)
    rng = Rng(seed + k)
    x = [rng.uni() * math.exp(-(i / SR) / (0.012 + 0.003 * k)) for i in range(n)]
    x = filt(x, "lp", 1500.0 - 150.0 * k)
    return filt(x, "hp", 60.0)
