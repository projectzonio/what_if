import { execFileSync, spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  DEFAULT_AA_THRESHOLDS,
  acquireFileLock,
  buildManifest,
  checkTcpPort,
  compareRuns,
  ensureDriveD,
  evaluateNegativeControl,
  fileStatsWithHash,
  formatSummaryMarkdown,
  readJson,
  readJsonl,
  writeJson,
} from './lib.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const WHAT_IF_ROOT = path.resolve(__dirname, '..', '..');
const ARTIFACTS_ROOT = path.join(WHAT_IF_ROOT, 'artifacts', 'zonio-lab');

const ZONIO_TWIN_ROOT = 'D:/workspace/zonio_app/simulace/fw_twin_cpp';
const ZONIO_SOAK_SCRIPT = path.join(ZONIO_TWIN_ROOT, 'viz', 'run-grow-led-soak.mjs');
const ZONIO_TEMP_RUNS_DIR = path.join(ZONIO_TWIN_ROOT, 'temp', 'grow-led-v4-soak', 'runs');
const DEFAULT_BASELINE_GROW_LED_EXE = path.join(ZONIO_TWIN_ROOT, 'build', 'fw_twin_grow_led_v4.exe');
const DEFAULT_BASELINE_WEATHER_EXE = path.join(ZONIO_TWIN_ROOT, 'build', 'fw_twin_weather.exe');
const DEFAULT_CANDIDATE_GROW_LED_EXE = path.join(ZONIO_TWIN_ROOT, 'build', 'fw_twin_grow_led_v4_candidate.exe');
const DEFAULT_CANDIDATE_WEATHER_EXE = path.join(ZONIO_TWIN_ROOT, 'build', 'fw_twin_weather_candidate.exe');
const DEFAULT_CONTRACT = path.join(ZONIO_TWIN_ROOT, 'viz', 'scenarios', 'soak', 'grow-led-v4-feasible.json');
const DEFAULT_NEGATIVE_CONTRACT = path.join(__dirname, 'contracts', 'negative-control-sensor-loss.json');

function makeExperimentId(prefix = 'ab') {
  const iso = new Date().toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
  return `${prefix}_${iso}`;
}

function getWhatIfGitHead() {
  try {
    return execFileSync('git', ['-C', WHAT_IF_ROOT, 'rev-parse', 'HEAD'], { encoding: 'utf8' }).trim();
  } catch {
    return null;
  }
}

function listRunDirs(runsDir = ZONIO_TEMP_RUNS_DIR) {
  if (!fs.existsSync(runsDir)) return new Set();
  return new Set(fs.readdirSync(runsDir, { withFileTypes: true })
    .filter((d) => d.isDirectory())
    .map((d) => d.name));
}

function runSoakProcess({
  contractPath,
  durationSec,
  profile,
  bridgePort,
  allowPartialPass,
  growLedExe,
  weatherExe,
  outDir,
  seed,
  mqttHost,
  mqttPort,
  logFile,
}) {
  return new Promise((resolve, reject) => {
    const args = [ZONIO_SOAK_SCRIPT, '--contract', contractPath, '--duration-sec', String(durationSec)];
    if (profile) args.push('--profile', profile);
    if (bridgePort === null) args.push('--no-bridge');
    else if (bridgePort !== undefined) args.push('--bridge-port', String(bridgePort));
    if (allowPartialPass) args.push('--allow-partial-pass');
    if (growLedExe) args.push('--grow-led-exe', growLedExe);
    if (weatherExe) args.push('--weather-exe', weatherExe);
    if (outDir) args.push('--out-dir', outDir);
    if (seed !== undefined && seed !== null) args.push('--seed', String(seed));

    fs.mkdirSync(path.dirname(logFile), { recursive: true });
    const logStream = fs.createWriteStream(logFile, { flags: 'w', encoding: 'utf8' });
    const childEnv = {
      ...process.env,
      MQTT_BROKER_URL: mqttHost,
      MQTT_BROKER_PORT: String(mqttPort),
    };
    const child = spawn(process.execPath, args, {
      cwd: ZONIO_TWIN_ROOT,
      stdio: ['ignore', 'pipe', 'pipe'],
      env: childEnv,
    });

    let stdoutBuf = '';
    let verdictGraceTimer = null;
    const hardTimeoutMs = (durationSec + 90) * 1000;
    const hardTimer = setTimeout(() => {
      logStream.write(`\n[zonio-lab] hard timeout after ${hardTimeoutMs}ms, killing child\n`);
      child.kill();
    }, hardTimeoutMs);

    child.stdout.on('data', (chunk) => {
      const text = chunk.toString('utf8');
      stdoutBuf += text;
      logStream.write(text);
      if (!verdictGraceTimer && /VERDICT=/.test(stdoutBuf)) {
        verdictGraceTimer = setTimeout(() => {
          logStream.write('\n[zonio-lab] child did not exit 10s after VERDICT, killing child\n');
          child.kill();
        }, 10000);
      }
    });
    child.stderr.on('data', (chunk) => {
      logStream.write(chunk.toString('utf8'));
    });
    child.on('error', (err) => {
      clearTimeout(hardTimer);
      if (verdictGraceTimer) clearTimeout(verdictGraceTimer);
      logStream.end();
      reject(err);
    });
    child.on('close', (code) => {
      clearTimeout(hardTimer);
      if (verdictGraceTimer) clearTimeout(verdictGraceTimer);
      logStream.end();
      resolve({ exitCode: code ?? 1, stdout: stdoutBuf });
    });
  });
}

function resolveCreatedRunId(beforeDirs, stdoutText, runsDir = ZONIO_TEMP_RUNS_DIR) {
  const reportMatch = stdoutText.match(/report=([^\r\n]+report\.json)/);
  if (reportMatch) {
    const reportPath = reportMatch[1].trim();
    const runDir = path.dirname(reportPath);
    return path.basename(runDir);
  }
  const afterDirs = listRunDirs(runsDir);
  const created = [...afterDirs].filter((d) => !beforeDirs.has(d));
  if (created.length === 1) return created[0];
  if (created.length > 1) {
    created.sort();
    return created[created.length - 1];
  }
  throw new Error(`Could not determine created runId from stdout or ${runsDir}`);
}

async function executeSingleRun({
  experimentId,
  role,
  contractPath,
  durationSec,
  profile,
  bridgePort,
  allowPartialPass,
  growLedExe = null,
  weatherExe = null,
  outDir = null,
  seed = null,
  mqttHost,
  mqttPort,
}) {
  const resolvedOutDir = outDir ? ensureDriveD(outDir, 'outDir') : null;
  const runsDir = resolvedOutDir ? path.join(resolvedOutDir, 'runs') : ZONIO_TEMP_RUNS_DIR;
  const resolvedGrowLedExe = path.resolve(growLedExe || DEFAULT_BASELINE_GROW_LED_EXE);
  const resolvedWeatherExe = path.resolve(weatherExe || DEFAULT_BASELINE_WEATHER_EXE);

  const beforeDirs = listRunDirs(runsDir);
  const tempLog = path.join(ARTIFACTS_ROOT, 'experiments', experimentId, `${role}.runner.log`);
  const res = await runSoakProcess({
    contractPath,
    durationSec,
    profile,
    bridgePort,
    allowPartialPass,
    growLedExe: growLedExe ? resolvedGrowLedExe : null,
    weatherExe: weatherExe ? resolvedWeatherExe : null,
    outDir: resolvedOutDir,
    seed,
    mqttHost,
    mqttPort,
    logFile: tempLog,
  });

  const runId = resolveCreatedRunId(beforeDirs, res.stdout, runsDir);
  const zonioRunDir = path.join(runsDir, runId);
  const reportPath = path.join(zonioRunDir, 'report.json');
  const eventsPath = path.join(zonioRunDir, 'events.jsonl');
  const metricsPath = path.join(zonioRunDir, 'metrics.jsonl');

  const contractObj = readJson(contractPath);
  const worldRel = contractObj?.plant?.worldConfig;
  const worldConfigPath = worldRel ? path.resolve(ZONIO_TWIN_ROOT, worldRel) : null;
  const worldConfigObj = worldConfigPath && fs.existsSync(worldConfigPath) ? readJson(worldConfigPath) : null;

  const fwBinaries = {
    grow_led: fileStatsWithHash(resolvedGrowLedExe),
    weather: fileStatsWithHash(resolvedWeatherExe),
  };

  const manifest = buildManifest({
    experimentId,
    role,
    runId,
    whatIfGitHead: getWhatIfGitHead(),
    contractPath,
    contractObj,
    worldConfigPath,
    worldConfigObj,
    profileId: profile,
    durationSec,
    seed,
    fwBinaries,
    isolation: {
      bridgePort: bridgePort ?? null,
      mqttHost: process.env.MQTT_BROKER_URL || '127.0.0.1',
      mqttPort: Number(process.env.MQTT_BROKER_PORT || 1883),
      wireNamespace: `zonio/sim/v4/${runId.slice(-16)}`,
    },
    zonioRunDir,
    reportPath,
  });

  const manifestPath = path.join(ARTIFACTS_ROOT, 'runs', runId, 'manifest.json');
  writeJson(manifestPath, manifest);

  const report = readJson(reportPath);
  return {
    exitCode: res.exitCode,
    runId,
    zonioRunDir,
    reportPath,
    eventsPath,
    metricsPath,
    manifestPath,
    fwBinaries,
    report,
  };
}

function parseFlags(argv) {
  const opts = {};
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--no-bridge') opts.noBridge = true;
    else if (arg === '--allow-partial-pass') opts.allowPartialPass = true;
    else if (arg.startsWith('--')) {
      const key = arg.slice(2).replace(/-([a-z])/g, (_, c) => c.toUpperCase());
      opts[key] = argv[++i];
    } else {
      throw new Error(`Unexpected positional argument: ${arg}`);
    }
  }
  return opts;
}

async function preflightChecks(outDir = null) {
  ensureDriveD(ARTIFACTS_ROOT, 'artifacts/zonio-lab');
  ensureDriveD(outDir || ZONIO_TEMP_RUNS_DIR, outDir ? 'outDir' : 'zonioRunRoot');
  const mqttHost = process.env.MQTT_BROKER_URL || '127.0.0.1';
  const mqttPort = Number(process.env.MQTT_BROKER_PORT || 1883);
  const broker = await checkTcpPort(mqttHost, mqttPort);
  if (!broker.ok) {
    throw new Error(`MQTT broker unreachable at ${mqttHost}:${mqttPort} (${broker.reason})`);
  }
}

async function runPairExperiment({ mode, opts }) {
  const outDir = opts.outDir ? ensureDriveD(opts.outDir, 'outDir') : null;
  await preflightChecks(outDir);
  const contractPath = path.resolve(opts.contract || DEFAULT_CONTRACT);
  const contractObj = readJson(contractPath);
  const durationSec = Number(opts.durationSec || 30);
  const experimentId = opts.experimentId || makeExperimentId(mode);
  const allowPartialPass = Boolean(opts.allowPartialPass || durationSec < contractObj.durationSec);
  const bridgePortA = opts.noBridge ? null : Number(opts.bridgePortA || 4174);
  const bridgePortB = opts.noBridge ? null : Number(opts.bridgePortB || 4175);
  const seed = opts.seed ?? null;

  const baselineGrowLedExe = path.resolve(opts.baselineGrowLedExe || DEFAULT_BASELINE_GROW_LED_EXE);
  const baselineWeatherExe = path.resolve(opts.baselineWeatherExe || DEFAULT_BASELINE_WEATHER_EXE);
  const candidateGrowLedExe = path.resolve(
    opts.candidateGrowLedExe || (mode === 'ab' ? DEFAULT_CANDIDATE_GROW_LED_EXE : DEFAULT_BASELINE_GROW_LED_EXE),
  );
  const candidateWeatherExe = path.resolve(
    opts.candidateWeatherExe || (mode === 'ab' ? DEFAULT_CANDIDATE_WEATHER_EXE : DEFAULT_BASELINE_WEATHER_EXE),
  );

  const mqttHost = opts.mqttHost || process.env.MQTT_BROKER_URL || '127.0.0.1';
  const mqttPort = Number(opts.mqttPort || process.env.MQTT_BROKER_PORT || 1883);
  const lockFile = path.join(ARTIFACTS_ROOT, 'broker.lock');
  const releaseLock = acquireFileLock(lockFile);
  try {
    console.log(`[zonio-lab] Starting ${mode.toUpperCase()} baseline duration=${durationSec}s bridgePort=${bridgePortA} mqtt=${mqttHost}:${mqttPort}`);
    const runA = await executeSingleRun({
      experimentId,
      role: 'baseline',
      contractPath,
      durationSec,
      profile: opts.profile || null,
      bridgePort: bridgePortA,
      allowPartialPass,
      growLedExe: baselineGrowLedExe,
      weatherExe: baselineWeatherExe,
      outDir,
      seed,
      mqttHost,
      mqttPort,
    });

    console.log(`[zonio-lab] Starting ${mode.toUpperCase()} candidate duration=${durationSec}s bridgePort=${bridgePortB} mqtt=${mqttHost}:${mqttPort}`);
    const runB = await executeSingleRun({
      experimentId,
      role: 'candidate',
      contractPath,
      durationSec,
      profile: opts.profile || null,
      bridgePort: bridgePortB,
      allowPartialPass,
      growLedExe: candidateGrowLedExe,
      weatherExe: candidateWeatherExe,
      outDir,
      seed,
      mqttHost,
      mqttPort,
    });

    const summary = compareRuns({
      experimentId,
      mode,
      baselineReport: runA.report,
      candidateReport: runB.report,
      baselineMetricsRows: readJsonl(runA.metricsPath),
      candidateMetricsRows: readJsonl(runB.metricsPath),
      baselineEventsRows: readJsonl(runA.eventsPath),
      candidateEventsRows: readJsonl(runB.eventsPath),
      baselineEventsPath: runA.eventsPath,
      candidateEventsPath: runB.eventsPath,
      baselineBinaries: runA.fwBinaries,
      candidateBinaries: runB.fwBinaries,
      seed: seed ?? contractObj?.seed ?? null,
      allowPartialPass,
      thresholds: DEFAULT_AA_THRESHOLDS,
    });

    const expDir = path.join(ARTIFACTS_ROOT, 'experiments', experimentId);
    const summaryPath = path.join(expDir, 'summary.json');
    const summaryMdPath = path.join(expDir, 'summary.md');
    writeJson(summaryPath, summary);
    const md = formatSummaryMarkdown(summary);
    fs.writeFileSync(summaryMdPath, `${md}\n`, 'utf8');

    console.log(md);
    console.log(`[zonio-lab] Summary written to ${summaryPath}`);
    process.exitCode = summary.verdict === 'PASS' ? 0 : 1;
  } finally {
    releaseLock();
  }
}

async function cmdRunAa(opts) {
  return runPairExperiment({ mode: 'aa', opts });
}

async function cmdRunAb(opts) {
  return runPairExperiment({ mode: 'ab', opts });
}

async function cmdRunNegative(opts) {
  await preflightChecks();
  const contractPath = path.resolve(opts.contract || DEFAULT_NEGATIVE_CONTRACT);
  const contractObj = readJson(contractPath);
  const durationSec = Number(opts.durationSec || contractObj.durationSec || 35);
  const experimentId = opts.experimentId || makeExperimentId('neg');
  const bridgePort = opts.noBridge ? null : Number(opts.bridgePort || 4176);

  const mqttHost = opts.mqttHost || process.env.MQTT_BROKER_URL || '127.0.0.1';
  const mqttPort = Number(opts.mqttPort || process.env.MQTT_BROKER_PORT || 1883);
  const lockFile = path.join(ARTIFACTS_ROOT, 'broker.lock');
  const releaseLock = acquireFileLock(lockFile);
  try {
    console.log(`[zonio-lab] Starting negative control (test-the-test) duration=${durationSec}s bridgePort=${bridgePort} mqtt=${mqttHost}:${mqttPort}`);
    const run = await executeSingleRun({
      experimentId,
      role: 'negative_control',
      contractPath,
      durationSec,
      profile: opts.profile || null,
      bridgePort,
      allowPartialPass: false,
      mqttHost,
      mqttPort,
    });

    const result = evaluateNegativeControl({
      experimentId,
      report: run.report,
      eventsPath: run.eventsPath,
    });

    const outPath = path.join(ARTIFACTS_ROOT, 'experiments', experimentId, 'negative-control.json');
    writeJson(outPath, result);
    console.log(`[zonio-lab] Negative control: observedVerdict=${result.observedVerdict} testTheTestVerdict=${result.testTheTestVerdict} runId=${result.runId}`);
    console.log(`[zonio-lab] Output written to ${outPath}`);
    process.exitCode = result.testTheTestVerdict === 'PASS' ? 0 : 1;
  } finally {
    releaseLock();
  }
}

function resolveReportAndSiblings(inputPath) {
  const p = path.resolve(inputPath);
  const reportPath = fs.statSync(p).isDirectory() ? path.join(p, 'report.json') : p;
  const runDir = path.dirname(reportPath);
  const eventsPath = path.join(runDir, 'events.jsonl');
  const metricsPath = path.join(runDir, 'metrics.jsonl');
  return {
    reportPath,
    report: readJson(reportPath),
    eventsPath: fs.existsSync(eventsPath) ? eventsPath : null,
    metricsRows: readJsonl(metricsPath),
    eventsRows: readJsonl(eventsPath),
  };
}

function cmdCompare(opts) {
  ensureDriveD(ARTIFACTS_ROOT, 'artifacts/zonio-lab');
  if (!opts.baselineRun || !opts.candidateRun) {
    throw new Error('compare requires --baseline-run and --candidate-run');
  }
  const mode = opts.mode || 'ab';
  const experimentId = opts.experimentId || makeExperimentId(mode);
  const base = resolveReportAndSiblings(opts.baselineRun);
  const cand = resolveReportAndSiblings(opts.candidateRun);
  const thresholds = opts.thresholds ? readJson(path.resolve(opts.thresholds)) : DEFAULT_AA_THRESHOLDS;

  const summary = compareRuns({
    experimentId,
    mode,
    baselineReport: base.report,
    candidateReport: cand.report,
    baselineMetricsRows: base.metricsRows,
    candidateMetricsRows: cand.metricsRows,
    baselineEventsRows: base.eventsRows,
    candidateEventsRows: cand.eventsRows,
    baselineEventsPath: base.eventsPath,
    candidateEventsPath: cand.eventsPath,
    allowPartialPass: Boolean(opts.allowPartialPass),
    thresholds,
  });

  const expDir = path.join(ARTIFACTS_ROOT, 'experiments', experimentId);
  const summaryPath = path.join(expDir, 'summary.json');
  const summaryMdPath = path.join(expDir, 'summary.md');
  writeJson(summaryPath, summary);
  const md = formatSummaryMarkdown(summary);
  fs.writeFileSync(summaryMdPath, `${md}\n`, 'utf8');

  console.log(md);
  console.log(`[zonio-lab] Summary written to ${summaryPath}`);
  process.exitCode = summary.verdict === 'PASS' ? 0 : 1;
}

async function main() {
  const [subcmd, ...rest] = process.argv.slice(2);
  const opts = parseFlags(rest);
  if (subcmd === 'run-aa') await cmdRunAa(opts);
  else if (subcmd === 'run-ab') await cmdRunAb(opts);
  else if (subcmd === 'run-negative') await cmdRunNegative(opts);
  else if (subcmd === 'compare') cmdCompare(opts);
  else {
    console.error('Usage: node tools/zonio-lab/zonio-lab.mjs <run-aa|run-ab|run-negative|compare> [options]');
    process.exitCode = 1;
  }
}

main().catch((err) => {
  console.error(`[zonio-lab] ERROR: ${err.stack || err.message}`);
  process.exitCode = 1;
});
