import { spawn } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';
import { getBrokerConfig, brokerUrl } from 'file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/env.mjs';
import { SHARED_AES_KEY, DIR_SRV_TO_FW, buildNonce, decodeForDisplay } from 'file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/mqtt-codec.mjs';

const require = createRequire(import.meta.url);
const mqtt = require('D:/workspace/zonio_app/vanilla_v1.11/node_modules/mqtt');
const cryptoLayer = require('D:/workspace/zonio_app/vanilla_v1.11/src/server/blocks/01b-crypto-layer.js');

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const REPO = path.resolve(__dirname, '../..');

function parseArgs(argv) {
  const opts = { out: null, runId: null };
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--out' && i + 1 < argv.length) opts.out = argv[++i];
    else if (argv[i] === '--run-id' && i + 1 < argv.length) opts.runId = argv[++i];
  }
  return opts;
}

const args = parseArgs(process.argv.slice(2));
const runId = args.runId || `run-${new Date().toISOString().replace(/[:.]/g, '-')}-${process.pid}`;
const RUN_DIR = path.join(REPO, 'artifacts/tmp/zonio-mqtt-probe', runId);
const STATE_DIR = path.join(RUN_DIR, 'server-state');
fs.mkdirSync(STATE_DIR, { recursive: true });
const outPath = args.out ? path.resolve(process.cwd(), args.out) : path.join(RUN_DIR, 'probe-result.json');
fs.mkdirSync(path.dirname(outPath), { recursive: true });

const VIZ_PORT = 4176;
const SRV_PORT = 5281;
const VIZ_URL = `http://127.0.0.1:${VIZ_PORT}`;
const SRV_URL = `http://127.0.0.1:${SRV_PORT}`;

function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }

async function waitHttp(url, timeoutMs = 15000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    try {
      const res = await fetch(url);
      if (res.ok) return true;
    } catch {}
    await sleep(250);
  }
  throw new Error(`Timeout waiting for ${url}`);
}

function encryptSrvToFw(plaintext, counter, deviceId, withHmac = true) {
  const key = SHARED_AES_KEY;
  const nonce = buildNonce(DIR_SRV_TO_FW, counter, deviceId);
  const cipher = crypto.createCipheriv('aes-128-ctr', key, nonce);
  const ct = Buffer.concat([cipher.update(Buffer.from(plaintext, 'utf8')), cipher.final()]);
  const hdr = Buffer.alloc(4);
  hdr.writeUInt32BE(counter >>> 0, 0);
  const body = Buffer.concat([hdr, ct]);
  if (!withHmac) return body;
  const tag = crypto.createHmac('sha256', key).update(body).digest().subarray(0, 16);
  return Buffer.concat([body, tag]);
}

async function jsonPost(url, body) {
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify(body),
  });
  return { status: res.status, data: await res.json() };
}

async function jsonGet(url) {
  const res = await fetch(url);
  return { status: res.status, data: await res.json() };
}

const rawCreds = getBrokerConfig();
const creds = { ...rawCreds, host: '127.0.0.1', port: 1883 };
const bUrl = brokerUrl(creds);

// 1. Test anonymous MQTT connection
let anonResult = 'timeout';
await new Promise((resolve) => {
  const timer = setTimeout(() => { try { c.end(true); } catch {} resolve(); }, 3500);
  const c = mqtt.connect(bUrl, { clientId: `wi083-anon-${Date.now()}`, connectTimeout: 3000, reconnectPeriod: 0 });
  c.on('connect', () => { clearTimeout(timer); anonResult = 'connected'; c.end(true, () => resolve()); });
  c.on('error', (err) => { clearTimeout(timer); anonResult = `error: ${err.message}`; c.end(true, () => resolve()); });
});

// 2. Start viz/server.mjs and WhatIf.Workshop.Server
const vizProc = spawn('node', ['D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs'], {
  cwd: 'D:/workspace/zonio_app/simulace/fw_twin_cpp/viz',
  env: { ...process.env, PORT: String(VIZ_PORT), MQTT_BROKER_URL: creds.host, MQTT_BROKER_PORT: String(creds.port) },
  stdio: ['ignore', 'pipe', 'pipe'],
});
const vizLogs = [];
vizProc.stdout.on('data', d => vizLogs.push(d.toString('utf8')));
vizProc.stderr.on('data', d => vizLogs.push(d.toString('utf8')));

let srvProc = null;
let mqttClient = null;
const observedMqtt = [];

try {
  await waitHttp(`${VIZ_URL}/ai/v1/health`);

  srvProc = spawn('dotnet', [
    path.join(REPO, 'artifacts/bin/WhatIf.Workshop.Server/release/WhatIf.Workshop.Server.dll'),
    '--port', String(SRV_PORT),
    '--state-dir', STATE_DIR,
    '--data-dir', path.join(REPO, 'data/workshop'),
    '--modules-file', path.join(REPO, 'data/workshop/modules.reality1.v0.json'),
    '--zonio-upstream-url', VIZ_URL,
    '--zonio-upstream-prefix', '/ai/v1',
    '--log-dir', RUN_DIR,
    '--log-level', 'info',
  ], { cwd: REPO, stdio: ['ignore', 'pipe', 'pipe'] });
  await waitHttp(`${SRV_URL}/v0/health`);

  // Connect authenticated independent MQTT client
  mqttClient = mqtt.connect(bUrl, {
    username: creds.user || undefined,
    password: creds.pass || undefined,
    clientId: `wi083-indep-${Date.now()}`,
    connectTimeout: 5000,
    reconnectPeriod: 0,
  });
  await new Promise((resolve, reject) => {
    mqttClient.on('connect', () => {
      mqttClient.subscribe('zonio/sim/#', { qos: 1 }, (err) => err ? reject(err) : resolve());
    });
    mqttClient.on('error', reject);
  });
  mqttClient.on('message', (topic, payload, packet) => {
    observedMqtt.push({
      ts: new Date().toISOString(),
      topic,
      len: payload.length,
      retain: !!packet.retain,
      hexPrefix: payload.subarray(0, 24).toString('hex'),
      rawUtf8Printable: /^[\x20-\x7e\r\n\t]+$/.test(payload.toString('utf8')) ? payload.toString('utf8').slice(0, 120) : null,
      payloadBuf: Buffer.from(payload),
    });
  });

  // 3. Spawn light #1, light #2, blind #1 via Workshop server (fresh idempotency keys per runId)
  const buildingId = 'building.skyscraper.v0';
  const markSpawn = observedMqtt.length;
  const sp1 = await jsonPost(`${SRV_URL}/v0/zonio/units`, { family: 'light', provision: false, idempotencyKey: `${runId}-light-1`, placement: { buildingId, floorIndex: 0, slotId: 'f0-s0' } });
  const sp2 = await jsonPost(`${SRV_URL}/v0/zonio/units`, { family: 'light', provision: false, idempotencyKey: `${runId}-light-2`, placement: { buildingId, floorIndex: 0, slotId: 'f0-s1' } });
  const sp3 = await jsonPost(`${SRV_URL}/v0/zonio/units`, { family: 'blind', provision: false, idempotencyKey: `${runId}-blind-1`, placement: { buildingId, floorIndex: 0, slotId: 'f0-s2' } });

  // Wait for initial blind/1/status or blind/1/position (non-retained) from the freshly spawned twin (up to 15s)
  let blindReady = false;
  const blindDeadline = Date.now() + 15000;
  while (Date.now() < blindDeadline) {
    const seen = observedMqtt.slice(markSpawn).some(
      m => !m.retain && (m.topic === 'zonio/sim/fw_twin/blind/1/status' || m.topic === 'zonio/sim/fw_twin/blind/1/position')
    );
    if (seen) { blindReady = true; break; }
    await sleep(250);
  }
  await sleep(1000);

  const unitsAfterSpawn = await jsonGet(`${SRV_URL}/v0/zonio/units`);
  const vizSnap = await jsonGet(`${VIZ_URL}/ai/v1/snapshot`);
  const sessSnap = await jsonGet(`${VIZ_URL}/api/sessions/default/snapshot`);

  // Extract chipIds & instance metadata from viz snapshot (server.mjs:442: 0xB00000 + globalNum)
  const vizInstances = (sessSnap.data?.instances || vizSnap.data?.instances || []).map(i => {
    const num = parseInt(String(i.instanceId || '').replace(/^i/, ''), 10) || 0;
    const deviceId = i.deviceId || (num > 0 ? (0xB00000 + (num % 0x0FFFFF)) : 0);
    return { ...i, deviceId };
  });

  if (vizInstances.length < 3 || vizInstances.some(i => !i.deviceId)) {
    throw new Error(`INVALID RUN: expected 3 mounted vizInstances with non-zero deviceId, got ${JSON.stringify(vizInstances.map(i => ({ id: i.instanceId, family: i.family, deviceId: i.deviceId })))}`);
  }

  // 4. Test Zonio web 01b-crypto-layer.js with empty controllers.db cache (as when spawned via fw.mount)
  cryptoLayer.configureCryptoLayer({
    AES_KEY: SHARED_AES_KEY.toString('hex'),
    UNIT_KEY_MASTER: null,
    GATE: null,
    ENCRYPTION_ENABLED: true,
    FW_HMAC_MODE: 'full',
    APP_MODE: 'SIM',
    logger: { info: () => {}, warn: () => {}, error: () => {}, debug: () => {} },
    controllersDb: { getControllers: async () => [] },
    serverTxCounters: { next: () => 1 },
  });
  const webCtxLight1 = cryptoLayer.resolveCryptoContext('zonio/sim/fw_twin/light/1/state');
  const webCtxBlind1 = cryptoLayer.resolveCryptoContext('zonio/sim/fw_twin/blind/1/position');
  const sampleLightStatePkt = observedMqtt.slice(markSpawn).find(m => m.topic === 'zonio/sim/fw_twin/light/1/state');
  let webDecryptLight1 = null;
  if (sampleLightStatePkt) {
    webDecryptLight1 = cryptoLayer.mqttDecrypt(sampleLightStatePkt.payloadBuf, 'zonio/sim/fw_twin/light/1/state');
  }

  // Map topic prefixes to instance deviceIds
  const chipByTopicPrefix = new Map();
  for (const inst of vizInstances) {
    if (inst.baseTopic && inst.deviceId) {
      chipByTopicPrefix.set(inst.baseTopic, inst.deviceId);
    }
  }
  const lightInsts = vizInstances.filter(i => i.family === 'light');
  const l1Inst = lightInsts[0];
  const l2Inst = lightInsts[1];
  const b1Inst = vizInstances.find(i => i.family === 'blind');
  const l1ChipId = l1Inst?.deviceId || 0;
  const l2ChipId = l2Inst?.deviceId || 0;
  const b1ChipId = b1Inst?.deviceId || 0;

  if (!l1ChipId || !l2ChipId || !b1ChipId) {
    throw new Error(`INVALID RUN: missing chipId (l1=${l1ChipId}, l2=${l2ChipId}, b1=${b1ChipId})`);
  }

  chipByTopicPrefix.set('zonio/sim/fw_twin/light/1', l1ChipId);
  chipByTopicPrefix.set('zonio/sim/fw_twin/light/2', l2ChipId);
  chipByTopicPrefix.set('zonio/sim/fw_twin/blind/1', b1ChipId);

  function decodeTopic(topic, buf) {
    for (const [prefix, devId] of chipByTopicPrefix.entries()) {
      if (topic.startsWith(prefix + '/')) {
        return { deviceId: devId, ...decodeForDisplay(buf, SHARED_AES_KEY, devId) };
      }
    }
    return { deviceId: 0, ...decodeForDisplay(buf, SHARED_AES_KEY, 0) };
  }

  async function pubMqtt(topic, buf) {
    return new Promise((resolve, reject) => {
      mqttClient.publish(topic, buf, { qos: 1 }, (err) => err ? reject(err) : resolve('PUBACK'));
    });
  }

  // 5. Independent MQTT client tests on light/1
  const markPlain = observedMqtt.length;
  const ackPlain = await pubMqtt('zonio/sim/fw_twin/light/1/cmd', Buffer.from('ON', 'utf8'));
  await sleep(2000);
  const afterPlain = observedMqtt.slice(markPlain).filter(m => m.topic === 'zonio/sim/fw_twin/light/1/state')
    .map(m => decodeTopic(m.topic, m.payloadBuf));

  const markV1 = observedMqtt.length;
  const ackV1 = await pubMqtt('zonio/sim/fw_twin/light/1/cmd', encryptSrvToFw('ON', 1001, 0, true));
  await sleep(2000);
  const afterV1 = observedMqtt.slice(markV1).filter(m => m.topic === 'zonio/sim/fw_twin/light/1/state')
    .map(m => decodeTopic(m.topic, m.payloadBuf));

  const markV2On = observedMqtt.length;
  const ackV2On = await pubMqtt('zonio/sim/fw_twin/light/1/cmd', encryptSrvToFw('ON', 1002, l1ChipId, true));
  await sleep(2500);
  const afterV2On = observedMqtt.slice(markV2On).filter(m => m.topic.startsWith('zonio/sim/fw_twin/light/'))
    .map(m => ({ topic: m.topic, ...decodeTopic(m.topic, m.payloadBuf) }));
  const unitsAfterV2On = await jsonGet(`${SRV_URL}/v0/zonio/units`);

  const markV2Off = observedMqtt.length;
  const ackV2Off = await pubMqtt('zonio/sim/fw_twin/light/1/cmd', encryptSrvToFw('OFF', 1003, l1ChipId, true));
  await sleep(2500);
  const afterV2Off = observedMqtt.slice(markV2Off).filter(m => m.topic.startsWith('zonio/sim/fw_twin/light/'))
    .map(m => ({ topic: m.topic, ...decodeTopic(m.topic, m.payloadBuf) }));
  const unitsAfterV2Off = await jsonGet(`${SRV_URL}/v0/zonio/units`);

  // 6. Independent MQTT client tests on blind/1 (>= 20s total observation window):
  //    a) cmd (AES+HMAC) with naive chipId (0xB00000 + globalNum): SET 50 -> wait 5s -> STOP -> wait 5s
  //    b) position/set (AES without HMAC per PROTOCOL.md): SET 25 -> wait 3s
  //    c) cmd (AES+HMAC) with ESP32 efuse-shifted deviceId ((chipId << 8) >>> 0, per Arduino.cpp:612 + v1.ino:9): SET 50 -> wait 4s -> STOP -> wait 4s
  const b1EfuseDeviceId = (b1ChipId << 8) >>> 0;
  function decodeBlindEfuse(topic, buf) {
    return { deviceId: b1EfuseDeviceId, deviceIdHex: `0x${b1EfuseDeviceId.toString(16).toUpperCase()}`, ...decodeForDisplay(buf, SHARED_AES_KEY, b1EfuseDeviceId) };
  }

  const sampleBlindStatus = observedMqtt.slice(markSpawn).find(m => !m.retain && m.topic === 'zonio/sim/fw_twin/blind/1/status');
  const blindStatusDecodeNaive = sampleBlindStatus ? decodeTopic(sampleBlindStatus.topic, sampleBlindStatus.payloadBuf) : null;
  const blindStatusDecodeEfuse = sampleBlindStatus ? decodeBlindEfuse(sampleBlindStatus.topic, sampleBlindStatus.payloadBuf) : null;

  const markBlindCmdSet = observedMqtt.length;
  const ackBlindCmdSet = await pubMqtt('zonio/sim/fw_twin/blind/1/cmd', encryptSrvToFw('SET 50', 2001, b1ChipId, true));
  await sleep(5000);
  const afterBlindCmdSet = observedMqtt.slice(markBlindCmdSet).filter(m => m.topic.startsWith('zonio/sim/fw_twin/blind/'))
    .map(m => ({ ts: m.ts, topic: m.topic, ...decodeTopic(m.topic, m.payloadBuf) }));

  const markBlindCmdStop = observedMqtt.length;
  const ackBlindCmdStop = await pubMqtt('zonio/sim/fw_twin/blind/1/cmd', encryptSrvToFw('STOP', 2002, b1ChipId, true));
  await sleep(5000);
  const afterBlindCmdStop = observedMqtt.slice(markBlindCmdStop).filter(m => m.topic.startsWith('zonio/sim/fw_twin/blind/'))
    .map(m => ({ ts: m.ts, topic: m.topic, ...decodeTopic(m.topic, m.payloadBuf) }));

  const markBlindPosSet = observedMqtt.length;
  const ackBlindPosSet = await pubMqtt('zonio/sim/fw_twin/blind/1/position/set', encryptSrvToFw('SET 25', 2003, b1ChipId, false));
  await sleep(3000);
  const afterBlindPosSet = observedMqtt.slice(markBlindPosSet).filter(m => m.topic.startsWith('zonio/sim/fw_twin/blind/'))
    .map(m => ({ ts: m.ts, topic: m.topic, ...decodeTopic(m.topic, m.payloadBuf) }));

  const markBlindEfuseSet = observedMqtt.length;
  const ackBlindEfuseSet = await pubMqtt('zonio/sim/fw_twin/blind/1/cmd', encryptSrvToFw('SET 50', 2004, b1EfuseDeviceId, true));
  await sleep(3000);
  const afterBlindEfuseSet = observedMqtt.slice(markBlindEfuseSet).filter(m => m.topic.startsWith('zonio/sim/fw_twin/blind/'))
    .map(m => ({ ts: m.ts, topic: m.topic, ...decodeBlindEfuse(m.topic, m.payloadBuf) }));

  // Trigger a longer move (SET 0 from 50, ~1s with travel_ms=2000) and interrupt mid-flight with STOP after 350ms
  const markBlindEfuseStop = observedMqtt.length;
  const ackBlindEfuseMoveForStop = await pubMqtt('zonio/sim/fw_twin/blind/1/cmd', encryptSrvToFw('SET 0', 2005, b1EfuseDeviceId, true));
  await sleep(350);
  const ackBlindEfuseStop = await pubMqtt('zonio/sim/fw_twin/blind/1/cmd', encryptSrvToFw('STOP', 2006, b1EfuseDeviceId, true));
  await sleep(3000);
  const afterBlindEfuseStop = observedMqtt.slice(markBlindEfuseStop).filter(m => m.topic.startsWith('zonio/sim/fw_twin/blind/'))
    .map(m => ({ ts: m.ts, topic: m.topic, ...decodeBlindEfuse(m.topic, m.payloadBuf) }));

  const unitsAfterBlind = await jsonGet(`${SRV_URL}/v0/zonio/units`);

  const report = {
    runId,
    blindReadyBeforeCmd: blindReady,
    broker: { host: creds.host, port: creds.port, authConfigured: !!(creds.user || creds.pass), anonConnectResult: anonResult },
    spawnResponses: [sp1, sp2, sp3],
    vizInstances: vizInstances.map(i => ({
      instanceId: i.instanceId, family: i.family, n: i.n, sessionId: i.sessionId,
      baseTopic: i.baseTopic, deviceId: i.deviceId, chipIdHex: i.deviceId ? `0x${i.deviceId.toString(16).toUpperCase()}` : null,
      cryptoProtocol: i.cryptoProtocol || (i.deviceId ? 'v2' : 'v1'),
    })),
    unitsAfterSpawn: (unitsAfterSpawn.data?.units || []).map(u => ({
      unitId: u.unitId, family: u.family, simInstanceId: u.simInstanceId, status: u.status,
      telemetryQuality: u.telemetryQuality, actuators: u.telemetry?.actuators,
    })),
    initialMqttPackets: observedMqtt.slice(markSpawn, markPlain).map(m => ({
      ts: m.ts, topic: m.topic, len: m.len, retain: m.retain, hexPrefix: m.hexPrefix,
      rawUtf8Printable: m.rawUtf8Printable, decodedWithChipId: decodeTopic(m.topic, m.payloadBuf),
    })),
    zonioWebResolver: {
      light1Context: { ok: webCtxLight1.ok, protocol: webCtxLight1.protocol, deviceId: webCtxLight1.deviceId, keyScheme: webCtxLight1.keyScheme, hasController: !!webCtxLight1.controller },
      blind1Context: { ok: webCtxBlind1.ok, protocol: webCtxBlind1.protocol, deviceId: webCtxBlind1.deviceId, keyScheme: webCtxBlind1.keyScheme, hasController: !!webCtxBlind1.controller },
      decryptLight1StateWithWebCtx: webDecryptLight1,
    },
    independentMqttTests: {
      plaintextOn: { brokerAck: ackPlain, light1StatePublishes: afterPlain },
      cryptoV1On: { brokerAck: ackV1, light1StatePublishes: afterV1 },
      cryptoV2On: {
        brokerAck: ackV2On,
        mqttPublishes: afterV2On,
        workshopUnits: (unitsAfterV2On.data?.units || []).filter(u => u.family === 'light').map(u => ({ unitId: u.unitId, simInstanceId: u.simInstanceId, actuators: u.telemetry?.actuators })),
      },
      cryptoV2Off: {
        brokerAck: ackV2Off,
        mqttPublishes: afterV2Off,
        workshopUnits: (unitsAfterV2Off.data?.units || []).filter(u => u.family === 'light').map(u => ({ unitId: u.unitId, simInstanceId: u.simInstanceId, actuators: u.telemetry?.actuators })),
      },
      blindStatusDecodeNaive,
      blindStatusDecodeEfuse,
      blindCmdSet50: { brokerAck: ackBlindCmdSet, waitMs: 5000, mqttPublishes: afterBlindCmdSet },
      blindCmdStop: { brokerAck: ackBlindCmdStop, waitMs: 5000, mqttPublishes: afterBlindCmdStop },
      blindPositionSet25NoHmac: { brokerAck: ackBlindPosSet, waitMs: 3000, mqttPublishes: afterBlindPosSet },
      blindEfuseCmdSet50: { brokerAck: ackBlindEfuseSet, waitMs: 3000, deviceIdHex: `0x${b1EfuseDeviceId.toString(16).toUpperCase()}`, mqttPublishes: afterBlindEfuseSet },
      blindEfuseCmdStop: { brokerAckMove: ackBlindEfuseMoveForStop, brokerAckStop: ackBlindEfuseStop, waitMs: 3350, deviceIdHex: `0x${b1EfuseDeviceId.toString(16).toUpperCase()}`, mqttPublishes: afterBlindEfuseStop },
      workshopBlindAfterAll: (unitsAfterBlind.data?.units || []).filter(u => u.family === 'blind').map(u => ({ unitId: u.unitId, simInstanceId: u.simInstanceId, actuators: u.telemetry?.actuators })),
    },
  };

  fs.writeFileSync(outPath, JSON.stringify(report, null, 2), 'utf8');
  console.log('PROBE_DONE', outPath);
} finally {
  if (mqttClient) mqttClient.end(true);
  if (srvProc && srvProc.exitCode === null && !srvProc.killed) srvProc.kill('SIGTERM');
  if (vizProc && vizProc.exitCode === null && !vizProc.killed) vizProc.kill('SIGTERM');
}
