import fs from 'node:fs';
import http from 'node:http';

const port = Number(process.env.MOCK_ZONIO_PORT || 4174);
const controlFile = process.env.MOCK_CONTROL_FILE || 'artifacts/wi032/mock-control.json';
const statsFile = process.env.MOCK_STATS_FILE || 'artifacts/wi032/mock-stats.json';
const readOnlyMode = process.env.MOCK_READONLY === '1';

let getCount = 0;
let writeCount = 0;
let lastPhase = '';
let sentRun1 = false;
let sentRun2Start = false;
let sentRun2Evicted = false;
let streamSeq = 12;
let simTime = 12.0;

let nextInstSeq = 1;
let nextMacByte = 1;
const controlActions = [];
let instances = [];
let pendingGateDevices = [];
let homeLinks = [];

function resetRunUnits(runId) {
  nextInstSeq = 1;
  nextMacByte = 1;
  pendingGateDevices = [];
  homeLinks = [];
  if (readOnlyMode) {
    instances = [];
    return;
  }
  instances = [
    {
      instanceId: runId === 'run_001' ? 'i_sim_1' : 'i_sim_2',
      family: 'weather',
      provision: false,
      exited: false,
      mac: '',
      baseTopic: `zonio/sim/weather/${runId}`,
      homeUnitId: 'home_u1'
    }
  ];
}

resetRunUnits('run_001');

const familiesCatalog = [
  { id: 'grow_led', label: 'Grow LED v4', mode: 'gate', requiresGateProvisioning: true },
  { id: 'weather', label: 'Weather Sensor', mode: 'seeded', requiresGateProvisioning: false },
  { id: 'configgate', label: 'ConfigGate', mode: 'provisioning', requiresGateProvisioning: false }
];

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
    fs.writeFileSync(statsFile, JSON.stringify({ getCount, writeCount, controlActions }, null, 2));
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

function readJsonBody(req) {
  return new Promise((resolve) => {
    let raw = '';
    req.on('data', (chunk) => { raw += chunk; });
    req.on('end', () => {
      try {
        resolve(raw ? JSON.parse(raw) : {});
      } catch {
        resolve({});
      }
    });
  });
}

function handleControl(body, res) {
  const action = String(body.action || '');
  controlActions.push(action);

  if (action === 'fw.mount') {
    const family = String(body.family || 'weather');
    const provision = Boolean(body.provision);
    const instanceId = `i_u_${nextInstSeq++}`;
    const mac = provision ? `AA:BB:CC:DD:EE:${String(nextMacByte++).padStart(2, '0')}` : '';
    const inst = {
      instanceId,
      family,
      provision,
      exited: false,
      mac,
      baseTopic: '',
      homeUnitId: ''
    };
    instances.push(inst);
    if (provision && family !== 'configgate') {
      pendingGateDevices.push({
        mac,
        instanceId,
        schema: true,
        configStatus: 'pending'
      });
    }
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true, instanceId, mac }));
    return;
  }

  if (action === 'gate.selfconfig') {
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true }));
    return;
  }

  if (action === 'gate.configcmd') {
    const mac = String(body.mac || '');
    const baseTopic = body.config?.mqtt?.base_topic ? String(body.config.mqtt.base_topic) : '';
    for (const d of pendingGateDevices) {
      if (d.mac.toUpperCase() === mac.toUpperCase()) {
        d.configStatus = 'success';
      }
    }
    for (const inst of instances) {
      if (inst.mac.toUpperCase() === mac.toUpperCase()) {
        inst.baseTopic = baseTopic;
      }
    }
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true, status: 'success' }));
    return;
  }

  if (action === 'fw.stop') {
    const targetId = String(body.instanceId || body.instance || '');
    for (const inst of instances) {
      if (inst.instanceId === targetId) {
        inst.exited = true;
      }
    }
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true, instanceId: targetId }));
    return;
  }

  if (action === 'home.bind') {
    const targetId = String(body.instanceId || '');
    const homeUnitId = String(body.unitId || 'home_u1');
    for (const inst of instances) {
      if (inst.instanceId === targetId) {
        inst.homeUnitId = homeUnitId;
      }
    }
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true }));
    return;
  }

  if (action === 'home.links.sync') {
    homeLinks.push({ id: `hl_${homeLinks.length + 1}`, syncedAt: new Date().toISOString() });
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true }));
    return;
  }

  if (action === 'link.create') {
    const linkId = String(body.linkId || `lnk_${homeLinks.length + 1}`);
    homeLinks.push({
      linkId,
      sourceInstanceId: String(body.sourceInstanceId || ''),
      targetInstanceId: String(body.targetInstanceId || ''),
      trigger: String(body.trigger || ''),
      targetSuffix: String(body.targetSuffix || ''),
      matchPlain: String(body.matchPlain || ''),
      outputPlain: String(body.outputPlain || ''),
      createdAt: new Date().toISOString()
    });
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true, linkId }));
    return;
  }

  if (action === 'link.remove') {
    const linkId = String(body.linkId || '');
    homeLinks = homeLinks.filter((l) => l.linkId !== linkId && l.id !== linkId);
    writeStats();
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true, linkId }));
    return;
  }

  writeStats();
  res.writeHead(400, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify({ error: 'unknown-action', action }));
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url || '/', `http://127.0.0.1:${port}`);
  const phase = readPhase();
  if (phase !== lastPhase) {
    const prevRun = currentState(lastPhase || 'run1').runId;
    const nextRun = currentState(phase).runId;
    lastPhase = phase;
    if (prevRun !== nextRun) {
      resetRunUnits(nextRun);
    }
  }
  const st = currentState(phase);

  if (req.method !== 'GET' && req.method !== 'HEAD') {
    writeCount++;
    if (readOnlyMode) {
      writeStats();
      res.writeHead(405, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ error: 'read-only-mock' }));
      return;
    }
    if (req.method === 'POST' && url.pathname === '/ai/v1/control') {
      const body = await readJsonBody(req);
      handleControl(body, res);
      return;
    }
    writeStats();
    res.writeHead(404, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ error: 'not-found' }));
    return;
  }

  getCount++;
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
  } else if (!readOnlyMode && (url.pathname === '/api/families' || url.pathname === '/ai/v1/families')) {
    body = familiesCatalog;
  } else if (!readOnlyMode && url.pathname === '/ai/v1/gate/pending') {
    body = { devices: pendingGateDevices };
  } else if (url.pathname === '/ai/v1/snapshot') {
    const etag = `etag-${st.runId}-${phase}-${Math.floor(simTime)}-${instances.length}-${pendingGateDevices.length}`;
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
      if (!readOnlyMode) {
        snap.instances = instances;
        snap.gate = { pending: pendingGateDevices };
        snap.home = {
          units: [{ unitId: 'home_u1', name: 'Workshop Bench', links: homeLinks }],
          links: homeLinks
        };
      }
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
  console.log(`mock-zonio-upstream listening on http://127.0.0.1:${port} (readOnly=${readOnlyMode})`);
});
