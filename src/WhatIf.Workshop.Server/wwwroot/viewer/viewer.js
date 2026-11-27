const SVG_NS = "http://www.w3.org/2000/svg";
const CHART_W = 900;
const CHART_H = 280;
const PAD = 16;

let points = [];
let lastSeq = 0;

function $(id) {
  return document.getElementById(id);
}

function renderState(s) {
  const connEl = $("connectionState");
  connEl.textContent = s.connectionState || "offline";
  connEl.className = `value badge ${s.connectionState || "offline"}`;

  $("syncMode").textContent = s.syncMode || "—";
  $("labActivityState").textContent = s.labActivityState || "idle";
  $("verdict").textContent = s.verdict || "INCONCLUSIVE";
  $("gapCount").textContent = String(s.gapCount ?? 0);
  $("runId").textContent = s.runId || "—";
  $("sampleQuality").textContent = s.sampleQuality || "stale";
  $("resyncRequired").textContent = String(Boolean(s.resyncRequired));

  $("pwmPct").textContent = `${Number(s.pwmPct ?? 0).toFixed(1)} %`;
  $("measuredLux").textContent = Number(s.measuredLux ?? 0).toFixed(1);
  $("canopyTempC").textContent = `${Number(s.canopyTempC ?? 0).toFixed(2)} °C`;
  $("simTimeSec").textContent = `${Number(s.simTimeSec ?? -1).toFixed(1)} s`;
  $("lastEventId").textContent = s.lastEventId || "—";

  const dash = $("dashboard-link");
  if (s.dashboardUrl) {
    dash.href = s.dashboardUrl;
  }
}

function renderChart() {
  const svg = $("series-chart");
  while (svg.firstChild) {
    svg.removeChild(svg.firstChild);
  }

  if (points.length === 0) {
    return;
  }

  const w = CHART_W - PAD * 2;
  const h = CHART_H - PAD * 2;
  const maxLux = Math.max(100, ...points.map((p) => Number(p.measuredLux || 0)));
  const maxTemp = Math.max(40, ...points.map((p) => Number(p.canopyTempC || 0)));

  const xFor = (i) => PAD + (points.length === 1 ? w / 2 : (i / (points.length - 1)) * w);
  const yNorm = (v, maxV) => PAD + h - Math.max(0, Math.min(1, v / maxV)) * h;

  for (let i = 0; i < points.length; i++) {
    if (points[i].quality === "gap") {
      const x = xFor(i);
      const line = document.createElementNS(SVG_NS, "line");
      line.setAttribute("x1", x.toFixed(1));
      line.setAttribute("x2", x.toFixed(1));
      line.setAttribute("y1", String(PAD));
      line.setAttribute("y2", String(PAD + h));
      line.setAttribute("stroke", "#ef4444");
      line.setAttribute("stroke-width", "2");
      line.setAttribute("stroke-dasharray", "4 4");
      svg.appendChild(line);
    }
  }

  drawSegmentedCurve(svg, points, (p) => Number(p.pwmPct || 0), 100, "#38bdf8", xFor, yNorm);
  drawSegmentedCurve(svg, points, (p) => Number(p.measuredLux || 0), maxLux, "#facc15", xFor, yNorm);
  drawSegmentedCurve(svg, points, (p) => Number(p.canopyTempC || 0), maxTemp, "#fb7185", xFor, yNorm);
}

function drawSegmentedCurve(svg, pts, getter, maxVal, color, xFor, yNorm) {
  let d = "";
  let penDown = false;
  for (let i = 0; i < pts.length; i++) {
    const p = pts[i];
    if (p.quality === "gap") {
      penDown = false;
      continue;
    }
    const x = xFor(i).toFixed(1);
    const y = yNorm(getter(p), maxVal).toFixed(1);
    d += penDown ? ` L ${x} ${y}` : ` M ${x} ${y}`;
    penDown = true;
  }
  if (!d) {
    return;
  }
  const path = document.createElementNS(SVG_NS, "path");
  path.setAttribute("d", d.trim());
  path.setAttribute("fill", "none");
  path.setAttribute("stroke", color);
  path.setAttribute("stroke-width", "2");
  svg.appendChild(path);
}

function renderRuns(data) {
  const tbody = $("runs-body");
  tbody.innerHTML = "";
  const runs = Array.isArray(data?.runs) ? data.runs : [];
  for (const r of runs) {
    const tr = document.createElement("tr");
    const cells = [
      r.runId || "",
      r.scenarioId || "",
      r.verdict || "",
      Number(r.durationSec ?? 0).toFixed(1),
      String(r.observations ?? 0),
    ];
    for (const text of cells) {
      const td = document.createElement("td");
      td.textContent = text;
      tr.appendChild(td);
    }
    tbody.appendChild(tr);
  }
}

async function fetchJson(url) {
  const resp = await fetch(url, { cache: "no-store" });
  if (resp.status === 404) {
    const body = await resp.json().catch(() => ({}));
    if (body?.error === "zonio-observer-disabled") {
      $("disabled-banner").classList.remove("hidden");
      return null;
    }
  }
  if (!resp.ok) {
    throw new Error(`HTTP ${resp.status} for ${url}`);
  }
  return resp.json();
}

async function refreshSeries() {
  const data = await fetchJson(`/v0/zonio/series?sinceSeq=${lastSeq}&maxPoints=600`);
  if (!data) {
    return;
  }
  if (data.resetSeries) {
    points = [];
    lastSeq = 0;
  }
  const incoming = Array.isArray(data.points) ? data.points : [];
  if (incoming.length > 0) {
    points = points.concat(incoming).slice(-600);
    lastSeq = points[points.length - 1].seq;
  }
  renderChart();
}

async function refreshAll() {
  const [state, runs] = await Promise.all([
    fetchJson("/v0/zonio/state"),
    fetchJson("/v0/zonio/runs"),
  ]);
  if (state) {
    renderState(state);
  }
  if (runs) {
    renderRuns(runs);
  }
  await refreshSeries();
}

function connectWs() {
  const proto = window.location.protocol === "https:" ? "wss:" : "ws:";
  const ws = new WebSocket(`${proto}//${window.location.host}/v0/events`);
  ws.addEventListener("message", (ev) => {
    try {
      const msg = JSON.parse(ev.data);
      if (msg?.type === "zonio-state" && msg.state) {
        renderState(msg.state);
        void refreshSeries();
      }
    } catch {
      // Ignore malformed frames.
    }
  });
  ws.addEventListener("close", () => {
    setTimeout(connectWs, 1500);
  });
}

async function main() {
  try {
    await refreshAll();
  } catch (err) {
    console.error(err);
  }
  connectWs();
  setInterval(() => {
    void refreshAll().catch(() => {});
  }, 2000);
}

void main();
