import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  DEFAULT_AA_THRESHOLDS,
  MANIFEST_SCHEMA,
  SUMMARY_SCHEMA,
  buildManifest,
  compareRuns,
  ensureDriveD,
  evaluateHardGates,
  evaluateNegativeControl,
  formatSummaryMarkdown,
} from './lib.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const WHAT_IF_ROOT = path.resolve(__dirname, '..', '..');
const TMP_TEST_DIR = path.join(WHAT_IF_ROOT, 'artifacts', 'tmp', 'zonio-lab-unit-test');

function makeReport(overrides = {}) {
  return {
    schema: 'zonio-grow-led-v4-soak-report.v1',
    runId: 'run_test_a',
    verdict: 'PASS',
    durationSec: 1800,
    observations: 100,
    fatal: null,
    missingDue: [],
    blockingFailureIds: [],
    nonBlockingFailureIds: [],
    safetyFailuresEver: [],
    git: {
      growLedV4Binary: { sha256: 'aaaa1111bbbb2222' },
      weatherBinary: { sha256: 'cccc3333dddd4444' },
      contract: { sha256: 'eeee5555ffff6666' },
    },
    metrics: {
      samples: 100,
      safety: { tempSourceGaps: 0, processExits: 0, penalty: 0 },
      stability: { meanTempC: 28.0, penalty: 0.2 },
      yield: { meanPpfdUmolM2s: 500.0, meanLightPct: 90.0, reward: 500.0 },
      cost: { pwmChanges: 4, telemetryGaps: 0, traceDropped: 0, penalty: 4 },
      rankVector: [0, 0.2, -500.0, 4],
    },
    ...overrides,
  };
}

function runTests() {
  // 1. Hard gate: observations === 0 -> INCONCLUSIVE
  {
    const base = makeReport({ runId: 'run_a1' });
    const cand = makeReport({ runId: 'run_a2', observations: 0 });
    const res = compareRuns({ experimentId: 'exp_obs0', mode: 'aa', baselineReport: base, candidateReport: cand });
    assert.equal(res.schema, SUMMARY_SCHEMA);
    assert.equal(res.verdict, 'INCONCLUSIVE');
    assert.equal(res.idempotencyKey, 'run_a1__run_a2');
  }

  // 2. Hard gate: PARTIAL_PASS without --allow-partial-pass -> INCONCLUSIVE
  {
    const gate = evaluateHardGates(makeReport({ verdict: 'PARTIAL_PASS' }), { allowPartialPass: false });
    assert.equal(gate.ok, false);
    assert.equal(gate.inconclusive, true);
    const gateAllowed = evaluateHardGates(makeReport({ verdict: 'PARTIAL_PASS' }), { allowPartialPass: true });
    assert.equal(gateAllowed.ok, true);
  }

  // 3. Hard gate: safetyFailuresEver -> FAIL
  {
    const base = makeReport({ runId: 'run_b1' });
    const cand = makeReport({
      runId: 'run_b2',
      safetyFailuresEver: [{ id: 'temperature_hard_cap', category: 'safety', status: 'FAIL' }],
    });
    const res = compareRuns({ experimentId: 'exp_safety', mode: 'ab', baselineReport: base, candidateReport: cand });
    assert.equal(res.verdict, 'FAIL');
  }

  // 4. A/A threshold exceeded (|ΔmeanTempC| > 0.25) -> FAIL
  {
    const base = makeReport({ runId: 'run_aa1' });
    const cand = makeReport({
      runId: 'run_aa2',
      metrics: {
        ...base.metrics,
        stability: { meanTempC: 28.4, penalty: 0.5 },
      },
    });
    const res = compareRuns({ experimentId: 'exp_aa_drift', mode: 'aa', baselineReport: base, candidateReport: cand });
    assert.equal(res.verdict, 'FAIL');
    assert.equal(res.thresholds.provisional, true);
    assert.ok(Math.abs(res.deltas.meanTempC - 0.4) < 1e-9);
  }

  // 5. A/A within thresholds -> PASS & idempotencyKey deterministic
  {
    const base = makeReport({ runId: 'run_ok_1' });
    const cand = makeReport({ runId: 'run_ok_2' });
    const res1 = compareRuns({ experimentId: 'exp_ok', mode: 'aa', baselineReport: base, candidateReport: cand });
    const res2 = compareRuns({ experimentId: 'exp_ok', mode: 'aa', baselineReport: base, candidateReport: cand });
    assert.equal(res1.verdict, 'PASS');
    assert.equal(res1.idempotencyKey, res2.idempotencyKey);
    const md = formatSummaryMarkdown(res1);
    assert.ok(md.includes('Verdikt: PASS'));
    assert.ok(md.includes('run_ok_1__run_ok_2'));
  }

  // 6. Negative control evaluation (test-the-test)
  {
    const failNeg = evaluateNegativeControl({
      experimentId: 'neg_1',
      report: makeReport({ runId: 'run_neg_fail', verdict: 'FAIL', blockingFailureIds: ['useful_light'] }),
    });
    assert.equal(failNeg.testTheTestVerdict, 'PASS');

    const badPassNeg = evaluateNegativeControl({
      experimentId: 'neg_2',
      report: makeReport({ runId: 'run_neg_pass', verdict: 'PASS' }),
    });
    assert.equal(badPassNeg.testTheTestVerdict, 'FAIL');
  }

  // 7. Manifest provenance & PD-007 D:\ check
  {
    fs.mkdirSync(TMP_TEST_DIR, { recursive: true });
    const dummyContract = path.join(TMP_TEST_DIR, 'contract.json');
    fs.writeFileSync(dummyContract, '{"scenarioId":"s1","seed":"1"}', 'utf8');
    const manifest = buildManifest({
      experimentId: 'exp_m1',
      role: 'baseline',
      runId: 'run_m1',
      whatIfGitHead: 'deadbeef',
      contractPath: dummyContract,
      contractObj: { scenarioId: 's1', seed: '1' },
      worldConfigPath: null,
      worldConfigObj: null,
      profileId: 'p1',
      durationSec: 30,
      fwBinaries: null,
      isolation: { bridgePort: 4174, mqttHost: '127.0.0.1', mqttPort: 1883, wireNamespace: 'zonio/sim/v4/1' },
      zonioRunDir: path.join(TMP_TEST_DIR, 'runs', 'run_m1'),
      reportPath: path.join(TMP_TEST_DIR, 'runs', 'run_m1', 'report.json'),
    });
    assert.equal(manifest.schema, MANIFEST_SCHEMA);
    assert.equal(manifest.contract.sha256.length, 64);
    assert.equal(DEFAULT_AA_THRESHOLDS.provisional, true);
  }

  // 8. A/B with distinct fwBinaries SHA-256 and --seed provenance
  {
    const base = makeReport({
      runId: 'run_ab_base',
      seed: 'wi034-seed-1',
      git: {
        growLedV4Binary: { sha256: '11111111aaaa1111' },
        weatherBinary: { sha256: '22222222bbbb2222' },
        contract: { sha256: 'eeee5555ffff6666' },
        growLedV4ExePath: 'D:\\workspace\\zonio_app\\simulace\\fw_twin_cpp\\build\\fw_twin_grow_led_v4.exe',
        weatherExePath: 'D:\\workspace\\zonio_app\\simulace\\fw_twin_cpp\\build\\fw_twin_weather.exe',
      },
    });
    const cand = makeReport({
      runId: 'run_ab_cand',
      seed: 'wi034-seed-1',
      git: {
        growLedV4Binary: { sha256: '33333333cccc3333' },
        weatherBinary: { sha256: '44444444dddd4444' },
        contract: { sha256: 'eeee5555ffff6666' },
        growLedV4ExePath: 'D:\\workspace\\zonio_app\\simulace\\fw_twin_cpp\\build\\fw_twin_grow_led_v4_candidate.exe',
        weatherExePath: 'D:\\workspace\\zonio_app\\simulace\\fw_twin_cpp\\build\\fw_twin_weather_candidate.exe',
      },
    });
    const res = compareRuns({
      experimentId: 'exp_ab_bins',
      mode: 'ab',
      baselineReport: base,
      candidateReport: cand,
      seed: 'wi034-seed-1',
    });
    assert.equal(res.verdict, 'PASS');
    assert.equal(res.seed, 'wi034-seed-1');
    assert.notEqual(res.baseline.fwSha256, res.candidate.fwSha256);
    assert.notEqual(res.baseline.weatherSha256, res.candidate.weatherSha256);
    assert.ok(res.candidate.fwPath.endsWith('fw_twin_grow_led_v4_candidate.exe'));
    const md = formatSummaryMarkdown(res);
    assert.ok(md.includes('Seed: wi034-seed-1'));
  }

  // 9. --out-dir validation on D:\ vs C:\ (PD-007)
  {
    assert.ok(ensureDriveD('D:\\workspace\\what_if\\artifacts\\zonio-lab\\soak-runs', 'outDir').startsWith('D:\\'));
    assert.throws(() => ensureDriveD('C:\\temp\\zonio-soak', 'outDir'), /PD-007 violation/);
  }

  console.log('zonio-lab unit tests: ALL 9 PASSED');
}

runTests();
