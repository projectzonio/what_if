import crypto from 'node:crypto';
import fs from 'node:fs';
import net from 'node:net';
import path from 'node:path';

export const MANIFEST_SCHEMA = 'whatif-zonio-ab-manifest.v1';
export const SUMMARY_SCHEMA = 'whatif-zonio-ab-summary.v1';
export const NEGATIVE_CONTROL_SCHEMA = 'whatif-zonio-negative-control.v1';

// Provisional thresholds from architecture/workshop/ZONIO-AB-EXPERIMENT-PROTOCOL.md §2.3
// ("návrh, nezměřeno" until measured on two A/A runs of the same binary).
export const DEFAULT_AA_THRESHOLDS = Object.freeze({
  provisional: true,
  note: 'návrh, nezměřeno (ZONIO-AB-EXPERIMENT-PROTOCOL.md §2.3)',
  maxAbsDeltaMeanTempC: 0.25,
  maxRelDeltaMeanPpfdPct: 3.0,
  maxAbsDeltaMeanPwmPct: 2.0,
  maxAbsDeltaPwmChangesPerHour: 4.0,
  requireEqualWarnCount: true,
  requireEqualErrorCount: true,
  maxLostSamples: 0,
});

export function ensureDriveD(targetPath, label) {
  const resolved = path.resolve(targetPath);
  if (process.platform === 'win32' && !resolved.toUpperCase().startsWith('D:\\')) {
    throw new Error(`PD-007 violation: ${label} must be on D:\\ (got ${resolved})`);
  }
  return resolved;
}

export function sha256File(filePath) {
  if (!filePath || !fs.existsSync(filePath)) return null;
  const hash = crypto.createHash('sha256');
  hash.update(fs.readFileSync(filePath));
  return hash.digest('hex');
}

export function fileStatsWithHash(filePath) {
  if (!filePath || !fs.existsSync(filePath)) return null;
  const stat = fs.statSync(filePath);
  return {
    path: path.resolve(filePath),
    sha256: sha256File(filePath),
    bytes: stat.size,
  };
}

export function readJson(filePath) {
  return JSON.parse(fs.readFileSync(filePath, 'utf8'));
}

export function writeJson(filePath, data) {
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  fs.writeFileSync(filePath, `${JSON.stringify(data, null, 2)}\n`, 'utf8');
}

export function readJsonl(filePath) {
  if (!filePath || !fs.existsSync(filePath)) return [];
  const raw = fs.readFileSync(filePath, 'utf8');
  const rows = [];
  for (const line of raw.split(/\r?\n/)) {
    const trimmed = line.trim();
    if (!trimmed) continue;
    rows.push(JSON.parse(trimmed));
  }
  return rows;
}

export function checkTcpPort(host, port, timeoutMs = 2000) {
  return new Promise((resolve) => {
    const socket = new net.Socket();
    let settled = false;
    const finish = (ok, reason = null) => {
      if (settled) return;
      settled = true;
      socket.destroy();
      resolve({ ok, reason });
    };
    socket.setTimeout(timeoutMs);
    socket.once('connect', () => finish(true));
    socket.once('timeout', () => finish(false, `timeout after ${timeoutMs}ms`));
    socket.once('error', (err) => finish(false, err.message));
    socket.connect(port, host);
  });
}

export function acquireFileLock(lockFile) {
  fs.mkdirSync(path.dirname(lockFile), { recursive: true });
  if (fs.existsSync(lockFile)) {
    const existing = fs.readFileSync(lockFile, 'utf8').trim();
    throw new Error(`Lock already held at ${lockFile}: ${existing}`);
  }
  const payload = JSON.stringify({ pid: process.pid, createdUtc: new Date().toISOString() });
  fs.writeFileSync(lockFile, `${payload}\n`, { encoding: 'utf8', flag: 'wx' });
  return () => {
    try {
      if (fs.existsSync(lockFile)) fs.unlinkSync(lockFile);
    } catch {
      // ignore cleanup error
    }
  };
}

export function extractRunMetrics(report, { metricsRows = null, eventsRows = null } = {}) {
  const m = report?.metrics || {};
  const safety = m.safety || {};
  const stability = m.stability || {};
  const yieldM = m.yield || {};
  const cost = m.cost || {};
  const durationSec = Number(report?.durationSec) || 0;

  let meanTempC = typeof stability.meanTempC === 'number' && Number.isFinite(stability.meanTempC)
    ? stability.meanTempC
    : null;
  let meanPwmPct = typeof yieldM.meanLightPct === 'number' && Number.isFinite(yieldM.meanLightPct)
    ? yieldM.meanLightPct
    : null;
  let meanPpfdUmolM2s = typeof yieldM.meanPpfdUmolM2s === 'number' && Number.isFinite(yieldM.meanPpfdUmolM2s)
    ? yieldM.meanPpfdUmolM2s
    : null;

  if (Array.isArray(metricsRows) && metricsRows.length > 0) {
    const tempVals = [];
    const pwmVals = [];
    const ppfdVals = [];
    for (const row of metricsRows) {
      const rm = row?.metrics || row;
      if (typeof rm?.tempC === 'number' && Number.isFinite(rm.tempC)) tempVals.push(rm.tempC);
      if (typeof rm?.pwmPct === 'number' && Number.isFinite(rm.pwmPct)) pwmVals.push(rm.pwmPct);
      if (typeof rm?.ppfdUmolM2s === 'number' && Number.isFinite(rm.ppfdUmolM2s)) ppfdVals.push(rm.ppfdUmolM2s);
    }
    if (meanTempC === null && tempVals.length > 0) {
      meanTempC = tempVals.reduce((a, b) => a + b, 0) / tempVals.length;
    }
    if (pwmVals.length > 0) {
      meanPwmPct = pwmVals.reduce((a, b) => a + b, 0) / pwmVals.length;
    }
    if (meanPpfdUmolM2s === null && ppfdVals.length > 0) {
      meanPpfdUmolM2s = ppfdVals.reduce((a, b) => a + b, 0) / ppfdVals.length;
    }
  }

  if (meanTempC === null && Array.isArray(eventsRows) && eventsRows.length > 0) {
    const tempVals = [];
    for (const ev of eventsRows) {
      const t = ev?.data?.airTempC;
      if (typeof t === 'number' && Number.isFinite(t)) tempVals.push(t);
    }
    if (tempVals.length > 0) {
      meanTempC = tempVals.reduce((a, b) => a + b, 0) / tempVals.length;
    }
  }

  const pwmChanges = Number(cost.pwmChanges ?? 0);
  const pwmChangesPerHour = durationSec > 0 ? pwmChanges / (durationSec / 3600) : 0;
  const lostSamples = Number(safety.tempSourceGaps ?? 0) + Number(cost.telemetryGaps ?? 0) + Number(cost.traceDropped ?? 0);

  return {
    observations: Number(report?.observations ?? 0),
    meanTempC,
    meanPpfdUmolM2s,
    meanPwmPct,
    pwmChangesPerHour,
    warnCount: Array.isArray(report?.nonBlockingFailureIds) ? report.nonBlockingFailureIds.length : 0,
    errorCount: Array.isArray(report?.blockingFailureIds) ? report.blockingFailureIds.length : 0,
    lostSamples,
    safetyPenalty: Array.isArray(m.rankVector) ? m.rankVector[0] : (safety.penalty ?? null),
    stabilityPenalty: Array.isArray(m.rankVector) ? m.rankVector[1] : (stability.penalty ?? null),
    yieldNegReward: Array.isArray(m.rankVector) ? m.rankVector[2] : (yieldM.reward != null ? -yieldM.reward : null),
    costPenalty: Array.isArray(m.rankVector) ? m.rankVector[3] : (cost.penalty ?? null),
  };
}

export function evaluateHardGates(report, { allowPartialPass = false } = {}) {
  const reasons = [];
  let inconclusive = false;

  if (!report || typeof report !== 'object') {
    return { ok: false, inconclusive: true, reasons: ['missing or invalid report'] };
  }
  if ((report.observations ?? 0) <= 0) {
    inconclusive = true;
    reasons.push('observations <= 0');
  }
  if (report.verdict === 'PARTIAL_PASS' && !allowPartialPass) {
    inconclusive = true;
    reasons.push('PARTIAL_PASS without --allow-partial-pass');
  }
  if (report.fatal !== null && report.fatal !== undefined) {
    reasons.push(`fatal=${report.fatal}`);
  }
  if (Array.isArray(report.safetyFailuresEver) && report.safetyFailuresEver.length > 0) {
    reasons.push(`safetyFailuresEver=${report.safetyFailuresEver.length}`);
  }
  if (Array.isArray(report.missingDue) && report.missingDue.length > 0) {
    reasons.push(`missingDue=${report.missingDue.join(',')}`);
  }
  const processExits = report?.metrics?.safety?.processExits ?? 0;
  if (processExits !== 0) {
    reasons.push(`processExits=${processExits}`);
  }
  if (report.verdict === 'FAIL') {
    reasons.push('report.verdict=FAIL');
  }

  return {
    ok: reasons.length === 0,
    inconclusive,
    reasons,
  };
}

function diffNullable(a, b) {
  if (typeof a !== 'number' || !Number.isFinite(a) || typeof b !== 'number' || !Number.isFinite(b)) {
    return null;
  }
  return b - a;
}

export function buildManifest({
  experimentId,
  role,
  runId,
  whatIfGitHead,
  contractPath,
  contractObj,
  worldConfigPath,
  worldConfigObj,
  profileId,
  durationSec,
  seed = null,
  fwBinaries,
  isolation,
  zonioRunDir,
  reportPath,
}) {
  ensureDriveD(zonioRunDir, 'zonioRunDir');
  const effectiveSeed = seed ?? contractObj?.seed ?? null;
  return {
    schema: MANIFEST_SCHEMA,
    experimentId,
    role,
    runId,
    createdUtc: new Date().toISOString(),
    whatIfGitHead: whatIfGitHead || null,
    seed: effectiveSeed,
    contract: {
      path: path.resolve(contractPath),
      sha256: sha256File(contractPath),
      scenarioId: contractObj?.scenarioId || null,
      profileId: profileId || contractObj?.defaultProfile || null,
      durationSec,
      seed: effectiveSeed,
    },
    worldConfig: worldConfigPath
      ? {
          path: path.resolve(worldConfigPath),
          sha256: sha256File(worldConfigPath),
          timeSeed: worldConfigObj?.time?.seed ?? null,
        }
      : null,
    fwBinaries: fwBinaries || null,
    isolation,
    zonioRunDir: path.resolve(zonioRunDir),
    reportPath: path.resolve(reportPath),
  };
}

export function compareRuns({
  experimentId,
  mode = 'ab',
  baselineReport,
  candidateReport,
  baselineMetricsRows = null,
  candidateMetricsRows = null,
  baselineEventsRows = null,
  candidateEventsRows = null,
  baselineEventsPath = null,
  candidateEventsPath = null,
  baselineBinaries = null,
  candidateBinaries = null,
  seed = null,
  allowPartialPass = false,
  thresholds = DEFAULT_AA_THRESHOLDS,
}) {
  const bGate = evaluateHardGates(baselineReport, { allowPartialPass });
  const cGate = evaluateHardGates(candidateReport, { allowPartialPass });

  const bMetrics = extractRunMetrics(baselineReport, {
    metricsRows: baselineMetricsRows,
    eventsRows: baselineEventsRows,
  });
  const cMetrics = extractRunMetrics(candidateReport, {
    metricsRows: candidateMetricsRows,
    eventsRows: candidateEventsRows,
  });

  const deltaTempC = diffNullable(bMetrics.meanTempC, cMetrics.meanTempC);
  const deltaPpfd = diffNullable(bMetrics.meanPpfdUmolM2s, cMetrics.meanPpfdUmolM2s);
  const deltaPwmPct = diffNullable(bMetrics.meanPwmPct, cMetrics.meanPwmPct);
  const deltaChatter = diffNullable(bMetrics.pwmChangesPerHour, cMetrics.pwmChangesPerHour);
  const deltaWarn = cMetrics.warnCount - bMetrics.warnCount;
  const deltaError = cMetrics.errorCount - bMetrics.errorCount;
  const maxLostSamples = Math.max(bMetrics.lostSamples, cMetrics.lostSamples);

  const relDeltaPpfdPct =
    deltaPpfd !== null && bMetrics.meanPpfdUmolM2s !== null && Math.abs(bMetrics.meanPpfdUmolM2s) > 1e-9
      ? (Math.abs(deltaPpfd) / Math.abs(bMetrics.meanPpfdUmolM2s)) * 100
      : null;

  const failureReasons = [];
  if (!bGate.ok) failureReasons.push(...bGate.reasons.map((r) => `baseline:${r}`));
  if (!cGate.ok) failureReasons.push(...cGate.reasons.map((r) => `candidate:${r}`));

  let verdict = 'PASS';
  if (bGate.inconclusive || cGate.inconclusive) {
    verdict = 'INCONCLUSIVE';
  } else if (!bGate.ok || !cGate.ok) {
    verdict = 'FAIL';
  } else if (mode === 'aa') {
    if (deltaTempC !== null && Math.abs(deltaTempC) > thresholds.maxAbsDeltaMeanTempC) {
      failureReasons.push(`|ΔmeanTempC|=${Math.abs(deltaTempC).toFixed(4)} > ${thresholds.maxAbsDeltaMeanTempC}`);
    }
    if (relDeltaPpfdPct !== null && relDeltaPpfdPct > thresholds.maxRelDeltaMeanPpfdPct) {
      failureReasons.push(`|ΔmeanPpfd%|=${relDeltaPpfdPct.toFixed(2)}% > ${thresholds.maxRelDeltaMeanPpfdPct}%`);
    }
    if (deltaPwmPct !== null && Math.abs(deltaPwmPct) > thresholds.maxAbsDeltaMeanPwmPct) {
      failureReasons.push(`|ΔmeanPwmPct|=${Math.abs(deltaPwmPct).toFixed(3)} > ${thresholds.maxAbsDeltaMeanPwmPct}`);
    }
    if (deltaChatter !== null && Math.abs(deltaChatter) > thresholds.maxAbsDeltaPwmChangesPerHour) {
      failureReasons.push(`|ΔpwmChangesPerHour|=${Math.abs(deltaChatter).toFixed(3)} > ${thresholds.maxAbsDeltaPwmChangesPerHour}`);
    }
    if (thresholds.requireEqualWarnCount && deltaWarn !== 0) {
      failureReasons.push(`warnCount mismatch (${bMetrics.warnCount} vs ${cMetrics.warnCount})`);
    }
    if (thresholds.requireEqualErrorCount && deltaError !== 0) {
      failureReasons.push(`errorCount mismatch (${bMetrics.errorCount} vs ${cMetrics.errorCount})`);
    }
    if (maxLostSamples > thresholds.maxLostSamples) {
      failureReasons.push(`lostSamples=${maxLostSamples} > ${thresholds.maxLostSamples}`);
    }
    if (failureReasons.length > 0) verdict = 'FAIL';
  } else {
    // A/B lexicographic comparison: safety -> stability -> -yield -> cost
    const bSafety = bMetrics.safetyPenalty ?? 0;
    const cSafety = cMetrics.safetyPenalty ?? 0;
    if (cSafety > bSafety) {
      failureReasons.push(`safety regression (${cSafety} > ${bSafety})`);
    }
    const bStability = bMetrics.stabilityPenalty ?? 0;
    const cStability = cMetrics.stabilityPenalty ?? 0;
    if (cStability > bStability && deltaTempC !== null && Math.abs(deltaTempC) > thresholds.maxAbsDeltaMeanTempC) {
      failureReasons.push(`stability regression (${cStability.toFixed(3)} > ${bStability.toFixed(3)})`);
    }
    if (failureReasons.length > 0) verdict = 'FAIL';
  }

  const bRunId = baselineReport?.runId || 'unknown_baseline';
  const cRunId = candidateReport?.runId || 'unknown_candidate';
  const bEventsPath = baselineEventsPath || baselineReport?.artifacts?.events || null;
  const cEventsPath = candidateEventsPath || candidateReport?.artifacts?.events || null;
  const effectiveSeed = seed ?? baselineReport?.seed ?? candidateReport?.seed ?? null;

  return {
    schema: SUMMARY_SCHEMA,
    experimentId,
    mode,
    verdict,
    seed: effectiveSeed,
    idempotencyKey: `${bRunId}__${cRunId}`,
    thresholds,
    failureReasons,
    baseline: {
      runId: bRunId,
      fwPath: baselineBinaries?.grow_led?.path || baselineReport?.git?.growLedV4ExePath || baselineReport?.growLedV4ExePath || null,
      fwSha256: baselineBinaries?.grow_led?.sha256 || baselineReport?.git?.growLedV4Binary?.sha256 || null,
      weatherPath: baselineBinaries?.weather?.path || baselineReport?.git?.weatherExePath || baselineReport?.weatherExePath || null,
      weatherSha256: baselineBinaries?.weather?.sha256 || baselineReport?.git?.weatherBinary?.sha256 || null,
      contractSha256: baselineReport?.git?.contract?.sha256 || null,
      verdict: baselineReport?.verdict || null,
      observations: bMetrics.observations,
      eventsJsonl: bEventsPath,
      eventsSha256: sha256File(bEventsPath),
      metrics: bMetrics,
    },
    candidate: {
      runId: cRunId,
      fwPath: candidateBinaries?.grow_led?.path || candidateReport?.git?.growLedV4ExePath || candidateReport?.growLedV4ExePath || null,
      fwSha256: candidateBinaries?.grow_led?.sha256 || candidateReport?.git?.growLedV4Binary?.sha256 || null,
      weatherPath: candidateBinaries?.weather?.path || candidateReport?.git?.weatherExePath || candidateReport?.weatherExePath || null,
      weatherSha256: candidateBinaries?.weather?.sha256 || candidateReport?.git?.weatherBinary?.sha256 || null,
      contractSha256: candidateReport?.git?.contract?.sha256 || null,
      verdict: candidateReport?.verdict || null,
      observations: cMetrics.observations,
      eventsJsonl: cEventsPath,
      eventsSha256: sha256File(cEventsPath),
      metrics: cMetrics,
    },
    deltas: {
      meanTempC: deltaTempC,
      meanPpfdUmolM2s: deltaPpfd,
      relMeanPpfdPct: relDeltaPpfdPct,
      meanPwmPct: deltaPwmPct,
      pwmChangesPerHour: deltaChatter,
      warnCount: deltaWarn,
      errorCount: deltaError,
      lostSamples: maxLostSamples,
    },
  };
}

export function evaluateNegativeControl({ experimentId, report, eventsPath = null }) {
  const observedVerdict = report?.verdict || 'UNKNOWN';
  const passedNegativeControl = observedVerdict === 'FAIL' || observedVerdict === 'INCONCLUSIVE';
  const resolvedEventsPath = eventsPath || report?.artifacts?.events || null;
  return {
    schema: NEGATIVE_CONTROL_SCHEMA,
    experimentId,
    testTheTestVerdict: passedNegativeControl ? 'PASS' : 'FAIL',
    expectedObservedVerdicts: ['FAIL', 'INCONCLUSIVE'],
    observedVerdict,
    runId: report?.runId || null,
    fwSha256: report?.git?.growLedV4Binary?.sha256 || null,
    contractSha256: report?.git?.contract?.sha256 || null,
    observations: Number(report?.observations ?? 0),
    fatal: report?.fatal || null,
    blockingFailureIds: report?.blockingFailureIds || [],
    safetyFailuresEverCount: Array.isArray(report?.safetyFailuresEver) ? report.safetyFailuresEver.length : 0,
    eventsJsonl: resolvedEventsPath,
    eventsSha256: sha256File(resolvedEventsPath),
  };
}

export function formatSummaryMarkdown(summary) {
  const fmt = (v, digits = 4) => (typeof v === 'number' && Number.isFinite(v) ? v.toFixed(digits) : 'n/a');
  const short8 = (s) => (typeof s === 'string' && s.length >= 8 ? s.slice(0, 8) : 'n/a');
  return [
    `Experiment: ${summary.experimentId} | Mode: ${summary.mode.toUpperCase()} | Verdikt: ${summary.verdict}${summary.seed != null ? ` | Seed: ${summary.seed}` : ''}`,
    `IdempotencyKey: ${summary.idempotencyKey}`,
    `Baseline: ${summary.baseline.runId} (fw_sha256: ${short8(summary.baseline.fwSha256)}, weather_sha256: ${short8(summary.baseline.weatherSha256)}, report: ${summary.baseline.verdict})`,
    `Candidate: ${summary.candidate.runId} (fw_sha256: ${short8(summary.candidate.fwSha256)}, weather_sha256: ${short8(summary.candidate.weatherSha256)}, report: ${summary.candidate.verdict})`,
    `Deltas (provisional thresholds=${summary.thresholds?.provisional}): ΔtempC=${fmt(summary.deltas.meanTempC)}°C, Δppfd=${fmt(summary.deltas.meanPpfdUmolM2s, 2)} (${fmt(summary.deltas.relMeanPpfdPct, 2)}%), ΔpwmPct=${fmt(summary.deltas.meanPwmPct, 2)}, Δchatter=${fmt(summary.deltas.pwmChangesPerHour, 2)}/h, warn=${summary.deltas.warnCount}, error=${summary.deltas.errorCount}, lost=${summary.deltas.lostSamples}`,
    `Trace baseline: ${summary.baseline.eventsJsonl || 'n/a'} (sha256: ${short8(summary.baseline.eventsSha256)})`,
    `Trace candidate: ${summary.candidate.eventsJsonl || 'n/a'} (sha256: ${short8(summary.candidate.eventsSha256)})`,
    summary.failureReasons?.length ? `Reasons: ${summary.failureReasons.join('; ')}` : 'Reasons: none',
  ].join('\n');
}
