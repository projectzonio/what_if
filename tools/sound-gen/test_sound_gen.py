"""Standard-library tests of the RG-079 generator.  Run: python -X utf8 -I tools/sound-gen/test_sound_gen.py   (exit 0 = all passed)."""
import hashlib, math, os, sys, unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import engine_synth as es
import spectra
from fsb5_write import write_fsb5, read_fsb5


def rms(x):
    return math.sqrt(sum(v * v for v in x) / len(x))


class Gen(unittest.TestCase):
    def test_roundtrip(self):
        items = [("A_eng_on_1000", 44100, 1, [0, 1, -1, 32767, -32767] * 10), ("S", 44100, 2, [5, -5] * 20)]
        back = read_fsb5(write_fsb5(items))
        self.assertEqual([(n, r, c, list(p)) for n, r, c, p in items], back)

    def test_deterministic(self):
        a = es.render_engine(3000, 1.0)
        b = es.render_engine(3000, 1.0)
        self.assertEqual(hashlib.sha256(repr(a).encode()).hexdigest(), hashlib.sha256(repr(b).encode()).hexdigest())

    def test_loop_is_whole_cycles(self):
        for rpm in (900, 3300, 7800):
            cycles, n = es.loop_geometry(rpm)
            self.assertAlmostEqual(n / es.SR, cycles * 120.0 / rpm, delta=1.0 / es.SR)

    def test_pitch_follows_firing_frequency(self):
        for rpm in (1500, 3000, 6000):
            x = es.render_engine(rpm, 1.0)
            fire = rpm / 120.0 * es.EngineModel.cylinders
            hz = spectra.peak_hz(x, es.SR, 40, 1200)
            # strongest component is the firing frequency or a low multiple of it (pipe resonance may favour a harmonic)
            r = hz / fire
            self.assertLess(abs(r - round(r)), 0.12, "rpm %d: peak %.1f Hz vs firing %.1f Hz" % (rpm, hz, fire))

    def test_level_rises_with_rpm_and_load(self):
        r = [rms(es.render_engine(rpm, 1.0)) for rpm in (900, 2500, 5000, 7800)]
        self.assertTrue(all(b > a for a, b in zip(r, r[1:])), r)
        for rpm in (1500, 4000, 7000):
            self.assertGreater(rms(es.render_engine(rpm, 1.0)), 1.5 * rms(es.render_engine(rpm, 0.0)))

    def test_finite_and_bounded(self):
        for x in (es.render_engine(900, 0.0), es.render_engine(7800, 1.0, "int"), es.render_skid(), es.render_revlimit(), es.render_gear(True), es.render_pop(3)):
            self.assertTrue(all(math.isfinite(v) and abs(v) <= 1.5 for v in x))

    def test_loop_seam_is_smooth(self):
        x = es.render_engine(4000, 1.0)
        step = abs(x[0] - x[-1])
        typical = sum(abs(a - b) for a, b in zip(x[1:], x)) / (len(x) - 1)
        self.assertLess(step, 6 * typical + 1e-3)

    def test_committed_bank_matches_generator(self):
        path = os.path.join(os.path.dirname(os.path.dirname(HERE)), "assets", "original", "sound", "nrv6", "nrv6.bank")
        if not os.path.exists(path):
            self.skipTest("bank not generated")
        with open(path, "rb") as f:
            names = [n for n, _, _, _ in read_fsb5(f.read())]
        self.assertIn("NRV6_eng_on_900", names)
        self.assertIn("Common_vehicle_TV_skid_2", names)
        self.assertEqual(sum(n.startswith("common_exhaust_pop_") for n in names), 4)


if __name__ == "__main__":
    unittest.main(verbosity=1)
