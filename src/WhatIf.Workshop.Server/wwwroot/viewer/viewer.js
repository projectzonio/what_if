const SVG_NS = "http://www.w3.org/2000/svg";
const CHART_W = 900;
const CHART_H = 280;
const PAD = 16;

let points = [];
let lastSeq = 0;
let latestState = null;
let latestRuns = [];
let selectedRunKey = "live";
let windowSize = 600;
let windowOffsetFromEnd = 0;
let selectedPointSeq = null;

const visibleSeries = {
  pwmPct: true,
  measuredLux: true,
  canopyTempC: true,
};

function $(id) {
  return document.getElementById(id);
}

function isHttpsUrl(rawUrl) {
  if (!rawUrl || typeof rawUrl !== "string") {
    return false;
  }
  try {
    const parsed = new URL(rawUrl);
    return parsed.protocol === "https:";
  } catch {
    return false;
  }
}

function updateDashboardLink(rawUrl) {
  const dash = $("dashboard-link");
  const status = $("dashboard-status");
  if (isHttpsUrl(rawUrl)) {
    const parsed = new URL(rawUrl);
    dash.href = parsed.href;
    dash.classList.remove("disabled");
    dash.removeAttribute("aria-disabled");
    dash.textContent = "Open Zonio Dashboard";
    status.classList.add("hidden");
  } else {
    dash.removeAttribute("href");
    dash.classList.add("disabled");
    dash.setAttribute("aria-disabled", "true");
    dash.textContent = "Dashboard Blocked (HTTPS-only)";
    status.textContent = "HTTPS-only";
    status.classList.remove("hidden");
  }
}

function renderState(s) {
  latestState = s;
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

  updateDashboardLink(s.dashboardUrl);
}

function getWindowedPoints() {
  const total = points.length;
  const slider = $("window-offset");
  const info = $("window-info");

  if (total === 0) {
    slider.max = "0";
    slider.value = "0";
    info.textContent = "0 / 0";
    return [];
  }

  const size = Math.min(windowSize, total);
  const maxOffset = Math.max(0, total - size);
  if (windowOffsetFromEnd > maxOffset) {
    windowOffsetFromEnd = maxOffset;
  }

  slider.max = String(maxOffset);
  slider.value = String(maxOffset - windowOffsetFromEnd);

  const end = total - windowOffsetFromEnd;
  const start = Math.max(0, end - size);
  info.textContent = `${start + 1}..${end} / ${total}`;
  return points.slice(start, end);
}

function renderPointDetail(pt) {
  const panel = $("point-detail");
  if (!pt) {
    panel.innerHTML = `<span class="muted">Hover or click a point or gap marker on the chart to inspect sample details.</span>`;
    return;
  }

  const qualityClass = pt.quality === "gap" ? "err" : pt.quality === "fault" ? "warn" : "ok";
  panel.innerHTML = "";

  const fields = [
    ["seq", String(pt.seq)],
    ["simTimeSec", `${Number(pt.simTimeSec ?? -1).toFixed(2)} s`],
    ["tsWall", pt.tsWall || "—"],
    ["pwmPct", `${Number(pt.pwmPct ?? 0).toFixed(1)} %`],
    ["measuredLux", Number(pt.measuredLux ?? 0).toFixed(1)],
    ["canopyTempC", `${Number(pt.canopyTempC ?? 0).toFixed(2)} °C`],
    ["quality", pt.quality || "ok", qualityClass],
  ];

  for (const [label, val, cls] of fields) {
    const span = document.createElement("span");
    span.className = "detail-item";
    const strong = document.createElement("strong");
    strong.textContent = val;
    if (cls) {
      strong.className = cls;
    }
    span.appendChild(document.createTextNode(`${label}: `));
    span.appendChild(strong);
    panel.appendChild(span);
  }
}

function renderChart() {
  const svg = $("series-chart");
  while (svg.firstChild) {
    svg.removeChild(svg.firstChild);
  }

  const viewPoints = getWindowedPoints();
  if (viewPoints.length === 0) {
    return;
  }

  const w = CHART_W - PAD * 2;
  const h = CHART_H - PAD * 2;
  const maxLux = Math.max(100, ...viewPoints.map((p) => Number(p.measuredLux || 0)));
  const maxTemp = Math.max(40, ...viewPoints.map((p) => Number(p.canopyTempC || 0)));

  const xFor = (i) => PAD + (viewPoints.length === 1 ? w / 2 : (i / (viewPoints.length - 1)) * w);
  const yNorm = (v, maxV) => PAD + h - Math.max(0, Math.min(1, v / maxV)) * h;

  for (let i = 0; i < viewPoints.length; i++) {
    if (viewPoints[i].quality === "gap") {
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

  if (visibleSeries.pwmPct) {
    drawSegmentedCurve(svg, viewPoints, (p) => Number(p.pwmPct || 0), 100, "#38bdf8", xFor, yNorm);
  }
  if (visibleSeries.measuredLux) {
    drawSegmentedCurve(svg, viewPoints, (p) => Number(p.measuredLux || 0), maxLux, "#facc15", xFor, yNorm);
  }
  if (visibleSeries.canopyTempC) {
    drawSegmentedCurve(svg, viewPoints, (p) => Number(p.canopyTempC || 0), maxTemp, "#fb7185", xFor, yNorm);
  }

  const hitWidth = Math.max(4, w / Math.max(1, viewPoints.length));
  for (let i = 0; i < viewPoints.length; i++) {
    const pt = viewPoints[i];
    const x = xFor(i);

    if (selectedPointSeq === pt.seq) {
      const marker = document.createElementNS(SVG_NS, "line");
      marker.setAttribute("x1", x.toFixed(1));
      marker.setAttribute("x2", x.toFixed(1));
      marker.setAttribute("y1", String(PAD));
      marker.setAttribute("y2", String(PAD + h));
      marker.setAttribute("stroke", "#94a3b8");
      marker.setAttribute("stroke-width", "1");
      svg.appendChild(marker);
    }

    const hit = document.createElementNS(SVG_NS, "rect");
    hit.setAttribute("x", Math.max(0, x - hitWidth / 2).toFixed(1));
    hit.setAttribute("y", String(PAD));
    hit.setAttribute("width", hitWidth.toFixed(1));
    hit.setAttribute("height", String(h));
    hit.setAttribute("fill", "transparent");
    hit.style.cursor = "pointer";
    const selectPoint = () => {
      selectedPointSeq = pt.seq;
      renderPointDetail(pt);
      renderChart();
    };
    hit.addEventListener("mouseenter", selectPoint);
    hit.addEventListener("click", selectPoint);
    svg.appendChild(hit);
  }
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

function renderRunInspectionBanner() {
  const banner = $("run-inspect-banner");
  if (selectedRunKey === "live") {
    banner.classList.add("hidden");
    banner.textContent = "";
    return;
  }

  const run = latestRuns.find((r) => r.runId === selectedRunKey);
  if (!run) {
    banner.classList.add("hidden");
    return;
  }

  const isCurrent = latestState && latestState.runId === run.runId;
  const parts = [
    `Inspecting run: ${run.runId}`,
    `scenario=${run.scenarioId || "—"}`,
    `verdict=${run.verdict || "—"}`,
    `duration=${Number(run.durationSec ?? 0).toFixed(1)}s`,
    `observations=${run.observations ?? 0}`,
  ];
  if (run.evidencePath) {
    parts.push(`evidence=${run.evidencePath}`);
  }
  if (!isCurrent) {
    parts.push("(live series buffer holds current run only)");
  }
  banner.textContent = parts.join(" | ");
  banner.classList.remove("hidden");
}

function syncRunSelector(runs) {
  const select = $("run-select");
  const prev = selectedRunKey;
  select.innerHTML = "";

  const liveOpt = document.createElement("option");
  liveOpt.value = "live";
  liveOpt.textContent = latestState?.runId ? `Live (${latestState.runId})` : "Live (current)";
  select.appendChild(liveOpt);

  for (const r of runs) {
    if (!r.runId) {
      continue;
    }
    const opt = document.createElement("option");
    opt.value = r.runId;
    opt.textContent = `${r.runId} — ${r.verdict || "—"}`;
    select.appendChild(opt);
  }

  if (prev === "live" || runs.some((r) => r.runId === prev)) {
    select.value = prev;
  } else {
    selectedRunKey = "live";
    select.value = "live";
  }
  renderRunInspectionBanner();
}

function renderRuns(data) {
  const tbody = $("runs-body");
  tbody.innerHTML = "";
  const runs = Array.isArray(data?.runs) ? data.runs : [];
  latestRuns = runs;
  syncRunSelector(runs);

  for (const r of runs) {
    const tr = document.createElement("tr");
    tr.className = selectedRunKey === r.runId ? "run-row selected" : "run-row";
    tr.addEventListener("click", () => {
      selectedRunKey = r.runId || "live";
      $("run-select").value = selectedRunKey;
      renderRunInspectionBanner();
      renderRuns({ runs: latestRuns });
    });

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

function wireControls() {
  $("toggle-pwm").addEventListener("change", (e) => {
    visibleSeries.pwmPct = Boolean(e.target.checked);
    renderChart();
  });
  $("toggle-lux").addEventListener("change", (e) => {
    visibleSeries.measuredLux = Boolean(e.target.checked);
    renderChart();
  });
  $("toggle-temp").addEventListener("change", (e) => {
    visibleSeries.canopyTempC = Boolean(e.target.checked);
    renderChart();
  });

  for (const btn of document.querySelectorAll(".win-btn")) {
    btn.addEventListener("click", () => {
      windowSize = Number(btn.dataset.window || 600);
      windowOffsetFromEnd = 0;
      for (const b of document.querySelectorAll(".win-btn")) {
        b.classList.toggle("active", b === btn);
      }
      renderChart();
    });
  }

  $("window-offset").addEventListener("input", (e) => {
    const maxOffset = Number(e.target.max || 0);
    const val = Number(e.target.value || 0);
    windowOffsetFromEnd = Math.max(0, maxOffset - val);
    renderChart();
  });

  $("run-select").addEventListener("change", (e) => {
    selectedRunKey = e.target.value || "live";
    renderRunInspectionBanner();
    renderRuns({ runs: latestRuns });
  });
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
  wireControls();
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
