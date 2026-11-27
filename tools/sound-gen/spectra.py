"""Pure-Python spectrum helpers (radix-2 FFT, Hann window, octave-band levels); used by the tests and by compare.py."""
import cmath, math

BANDS = [(63, 125), (125, 250), (250, 500), (500, 1000), (1000, 2000), (2000, 4000), (4000, 8000)]


def fft(a):
    n = len(a)
    if n == 1:
        return a
    ev, od = fft(a[0::2]), fft(a[1::2])
    t = [cmath.exp(-2j * math.pi * k / n) * od[k] for k in range(n // 2)]
    return [ev[k] + t[k] for k in range(n // 2)] + [ev[k] - t[k] for k in range(n // 2)]


def power_spectrum(x, rate, n=16384):
    """Mean power spectrum (Hann, 50 % overlap) -> (freqs, power)."""
    x = list(x)
    while len(x) < n:
        x = x + x
    w = [0.5 - 0.5 * math.cos(2 * math.pi * i / n) for i in range(n)]
    acc = [0.0] * (n // 2)
    cnt = 0
    for s in range(0, len(x) - n + 1, n // 2):
        f = fft([x[s + i] * w[i] for i in range(n)])
        for k in range(n // 2):
            acc[k] += abs(f[k]) ** 2
        cnt += 1
    return [k * rate / n for k in range(n // 2)], [a / max(1, cnt) for a in acc]


def band_db(x, rate):
    fr, p = power_spectrum(x, rate)
    out = []
    for lo, hi in BANDS:
        e = sum(v for f, v in zip(fr, p) if lo <= f < hi)
        out.append(10 * math.log10(e + 1e-12))
    return out


def peak_hz(x, rate, lo, hi):
    fr, p = power_spectrum(x, rate)
    best = max(((v, f) for f, v in zip(fr, p) if lo <= f <= hi))
    return best[1]
