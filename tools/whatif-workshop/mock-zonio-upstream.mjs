import fs from 'node:fs';
import http from 'node:http';

const port = Number(process.env.MOCK_ZONIO_PORT || 4174);
const controlFile = process.env.MOCK_CONTROL_FILE || 'artifacts/wi032/mock-control.json';
const statsFile = process.env.MOCK_STATS_FILE || 'artifacts/wi032/mock-stats.json';

let getCount = 0;
let writeCount = 0;
let lastPhase = '';
let sentRun1 = false;
let sentRun2Start = false;
let sentRun2Evicted = false;
let streamSeq = 12;
let simTime = 12.0;

function readPhase() {
  try {
    const raw = fs.readFileSync(controlFile, 'utf8').replace(/^\uFEFF/, '');
    return JSON.parse(raw).phase || 'run1';
  } catch {
    return 'run1';
  }
}

function writeStats() {
  try {
    fs.writeFileSync(statsFile, JSON.stringify({ getCount, writeCount }, null, 2));
  } catch {
    // ignore
  }
}

function makeEvent(seq, simT, pwm, lux, temp) {
  return {
    eventId: `evt_${seq}`,
    tsWall: new Date().toISOString(),
    severity: 'info',
    kind: 'telemetry',
    summary: 'tick',
    data: {
      simTimeSec: simT,
      pwmPct: Number(pwm.toFixed(2)),
      measuredLux: Number(lux.toFixed(1)),
      canopyTempC: Number(temp.toFixed(2))
    }
  };
}

function currentState(phase) {
  const runId = phase === 'run1' ? 'run_001' : 'run_002';
  const pwm = phase === 'stream' ? 50 + 35 * Math.sin(simTime * 0.25) : 45.0;
  const lux = pwm * 14.5;
  const temp = 23.0 + (pwm / 100) * 6.5;
  return { runId, pwm, lux, temp };
}

const server = http.createServer((req, res) => {
  if (req.method !== 'GET' && req.method !== 'HEAD') {
    writeCount++;
    writeStats();
    res.writeHead(405, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ error: 'read-only-mock' }));
    return;
  }

  getCount++;
  const url = new URL(req.url || '/', `http://127.0.0.1:${port}`);
  const phase = readPhase();
  if (phase !== lastPhase) {
    lastPhase = phase;
  }
  const st = currentState(phase);
  let body = {};

  if (url.pathname === '/ai/v1/health') {
    body = {
      ok: true,
      mode: 'grow-led-soak',
      scenarioId: 'soak-v4',
      profileId: 'default',
      durationSec: 60.0,
      observations: streamSeq,
      run: { runId: st.runId, state: 'running' },
      problems: { total: 0, recent: [] }
    };
  } else if (url.pathname === '/ai/v1/snapshot') {
    const etag = `etag-${st.runId}-${phase}-${Math.floor(simTime)}`;
    if (url.searchParams.get('etag') === etag) {
      body = { changed: false, etag };
    } else {
      const snap = {
        scenarioId: 'soak-v4',
        verdict: 'RUNNING',
        run: { runId: st.runId, state: 'running' },
        latestSafety: { safetyMode: 'normal' },
        latestFirmware: {
          simTimeSec: simTime,
          pwmPct: Number(st.pwm.toFixed(2)),
          measuredLux: Number(st.lux.toFixed(1)),
          canopyTempC: Number(st.temp.toFixed(2)),
          ambientTempC: 21.5
        }
      };
      body = url.searchParams.has('etag')
        ? { changed: true, etag, snapshot: snap }
        : snap;
    }
  } else if (url.pathname === '/ai/v1/summary') {
    body = {
      runId: st.runId,
      total: streamSeq,
      counts: { bySeverity: { info: streamSeq, warn: 0, error: 0 } }
    };
  } else if (url.pathname === '/ai/v1/events') {
    let events = [];
    if (phase === 'run1' && !sentRun1) {
      sentRun1 = true;
      events = [
        makeEvent(1, 1.0, 40, 580, 24.0),
        makeEvent(2, 2.0, 45, 650, 24.4),
        makeEvent(3, 3.0, 48, 695, 24.7)
      ];
    } else if (phase === 'run2_start' && !sentRun2Start) {
      sentRun2Start = true;
      events = [
        makeEvent(1, 1.0, 35, 510, 23.5),
        makeEvent(2, 2.0, 40, 580, 23.8),
        makeEvent(3, 3.0, 42, 610, 24.0)
      ];
    } else if (phase === 'run2_evicted' && !sentRun2Evicted) {
      sentRun2Evicted = true;
      events = [
        makeEvent(10, 10.0, 62, 890, 26.2),
        makeEvent(11, 11.0, 64, 920, 26.4),
        makeEvent(12, 12.0, 65, 935, 26.5)
      ];
    } else if (phase === 'stream') {
      streamSeq++;
      simTime += 1.0;
      const cur = currentState('stream');
      events = [makeEvent(streamSeq, simTime, cur.pwm, cur.lux, cur.temp)];
    }
    body = { runId: st.runId, events };
  } else if (url.pathname === '/ai/v1/runs') {
    body = { current: st.runId, runs: ['run_001', 'run_002'] };
  } else {
    res.writeHead(404, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ error: 'not-found' }));
    writeStats();
    return;
  }

  writeStats();
  res.writeHead(200, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify(body));
});

process.on('SIGTERM', () => { writeStats(); process.exit(0); });
process.on('SIGINT', () => { writeStats(); process.exit(0); });

server.listen(port, '127.0.0.1', () => {
  writeStats();
  console.log(`mock-zonio-upstream listening on http://127.0.0.1:${port}`);
});
