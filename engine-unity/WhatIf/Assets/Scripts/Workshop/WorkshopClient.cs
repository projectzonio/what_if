using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace WhatIf.Workshop.Client
{
    /// <summary>One WebSocket frame of /v0/events. Only the fields the HUD needs; JsonUtility ignores the rest (protocol v0, PROTOCOL-v0.md §4).</summary>
    [Serializable]
    public sealed class EventFrame
    {
        public string type = "";
        public string utc = "";
        public string source = "";
    }

    /// <summary>Result of one HTTP call: either a parsed body or a human readable error. <c>Status</c> 0 = no connection.</summary>
    public sealed class HttpResult<T> where T : class
    {
        public T Body;
        public long Status;
        public string Error;
        public bool Ok => Body != null && Error == null;
    }

    /// <summary>
    /// Server connection of the Workshop client: UnityWebRequest for HTTP (protocol v0, DTO fields at the JSON root, so JsonUtility reads them directly into the
    /// WhatIf.Workshop DTOs) and System.Net.WebSockets.ClientWebSocket for /v0/events. Every call is logged (Debug.Log "WORKSHOP http ...") as evidence.
    /// </summary>
    public sealed class WorkshopClient : MonoBehaviour
    {
        public string BaseUrl = "http://127.0.0.1:5280";
        public string WsUrl = "ws://127.0.0.1:5280/v0/events";
        public int HttpCalls { get; private set; }
        public bool WebSocketConnected { get; private set; }
        public string LastClockUtc { get; private set; } = "";
        public event Action<ZonioStateResponse, long> OnZonioState;
        public event Action<ZonioUnitsDeltaEventMessage> OnZonioUnitsDelta;
        public event Action<ZonioRequestStatusEventMessage> OnZonioRequestStatus;
        public event Action<ZonioUnitTelemetryEventMessage> OnZonioUnitTelemetry;
        public event Action OnWebSocketReconnected;

        struct WsRawMessage
        {
            public string Type;
            public string Json;
        }

        const int MaxWsQueueSize = 256;
        readonly ConcurrentQueue<EventFrame> _frames = new ConcurrentQueue<EventFrame>();
        readonly ConcurrentQueue<WsRawMessage> _zonioEvents = new ConcurrentQueue<WsRawMessage>();
        // telemetry has its own queue: it is frequent (WI-064: at most one message per unit per 250 ms) and every message carries the unit's FULL state,
        // so dropping the oldest when full loses nothing, whereas it must never push out a units delta or a request status.
        readonly ConcurrentQueue<string> _telemetryEvents = new ConcurrentQueue<string>();
        readonly object _zonioLock = new object();
        string _pendingZonioJson;
        long _pendingZonioRecvTicks;
        volatile bool _wsUp;
        volatile bool _wsReconnectPending;
        bool _hadWsConnection;
        CancellationTokenSource _cts;

        public void Configure(WorkshopOptions o) { BaseUrl = o.Server; WsUrl = o.WebSocketUrl; }

        public IEnumerator Get<T>(string path, Action<HttpResult<T>> done) where T : class
        {
            return Send<T>("GET", path, null, done);
        }

        public IEnumerator Post<T>(string path, string json, Action<HttpResult<T>> done) where T : class
        {
            return Send<T>("POST", path, json, done);
        }

        IEnumerator Send<T>(string method, string path, string body, Action<HttpResult<T>> done) where T : class
        {
            HttpCalls++;
            float t0 = Time.realtimeSinceStartup;
            using (var req = new UnityWebRequest(BaseUrl + path, method))
            {
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = 5;
                if (body != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    req.SetRequestHeader("Content-Type", "application/json");
                }
                yield return req.SendWebRequest();
                var r = new HttpResult<T> { Status = req.responseCode };
                string text = req.downloadHandler != null ? req.downloadHandler.text : "";
                if (req.result == UnityWebRequest.Result.ConnectionError)
                    r.Error = "bez spojení: " + req.error;
                else if (req.responseCode < 200 || req.responseCode >= 300)
                    r.Error = "HTTP " + req.responseCode + " " + Shorten(text);
                else
                {
                    try { r.Body = JsonUtility.FromJson<T>(text); if (r.Body == null) r.Error = "prázdná odpověď"; }
                    catch (Exception e) { r.Error = "neplatná odpověď: " + e.Message; }
                }
                Debug.Log("WORKSHOP http " + method + " " + path + (body != null ? " body=" + body : "") + " -> " + req.responseCode
                    + (r.Error != null ? " ERROR " + r.Error : " ok") + " " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms");
                done(r);
            }
        }

        static string Shorten(string s) { return s != null && s.Length > 200 ? s.Substring(0, 200) : s; }

        /// <summary>Starts the event listener (reconnects every 2 s until Stop). Safe to call once.</summary>
        public void StartEvents()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            string url = WsUrl;
            Task.Run(() => EventLoop(url, token));
        }

        async Task EventLoop(string url, CancellationToken token)
        {
            var buf = new byte[8192];
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using (var ws = new ClientWebSocket())
                    {
                        await ws.ConnectAsync(new Uri(url), token);
                        _wsUp = true;
                        if (_hadWsConnection) _wsReconnectPending = true;
                        _hadWsConnection = true;
                        var sb = new StringBuilder();
                        while (ws.State == WebSocketState.Open && !token.IsCancellationRequested)
                        {
                            var res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), token);
                            if (res.MessageType == WebSocketMessageType.Close) break;
                            sb.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
                            if (!res.EndOfMessage) continue;
                            string text = sb.ToString(); sb.Length = 0;
                            string type = Field(text, "type");
                            if (type == "zonio-state")
                            {
                                lock (_zonioLock)
                                {
                                    _pendingZonioJson = text;
                                    _pendingZonioRecvTicks = Stopwatch.GetTimestamp();
                                }
                            }
                            else if (type == "zonio-unit-telemetry")
                            {
                                while (_telemetryEvents.Count >= MaxWsQueueSize && _telemetryEvents.TryDequeue(out _)) { }
                                _telemetryEvents.Enqueue(text);
                            }
                            else if (type == "zonio-units-delta" || type == "zonio-request-status")
                            {
                                while (_zonioEvents.Count >= MaxWsQueueSize && _zonioEvents.TryDequeue(out _)) { }
                                _zonioEvents.Enqueue(new WsRawMessage { Type = type, Json = text });
                            }
                            else
                            {
                                _frames.Enqueue(new EventFrame { type = type, utc = Field(text, "utc"), source = Field(text, "source") });
                            }
                        }
                    }
                }
                catch (Exception) { /* server gone or not started: retry below */ }
                _wsUp = false;
                try { await Task.Delay(2000, token); } catch (Exception) { return; }
            }
        }

        // Tiny field reader: JsonUtility is main-thread only, and the WebSocket loop runs on a pool thread.
        static string Field(string json, string name)
        {
            string key = "\"" + name + "\"";
            int i = json.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return "";
            i = json.IndexOf(':', i + key.Length);
            if (i < 0) return "";
            i = json.IndexOf('"', i + 1);
            if (i < 0) return "";
            int j = json.IndexOf('"', i + 1);
            return j < 0 ? "" : json.Substring(i + 1, j - i - 1);
        }

        void Update()
        {
            WebSocketConnected = _wsUp;
            if (_wsReconnectPending)
            {
                _wsReconnectPending = false;
                OnWebSocketReconnected?.Invoke();
            }
            while (_frames.TryDequeue(out var f))
            {
                if (f.type == "clock") LastClockUtc = f.utc;
                else Debug.Log("WORKSHOP ws event " + f.type);
            }

            string zJson = null;
            long zTicks = 0;
            lock (_zonioLock)
            {
                if (_pendingZonioJson != null)
                {
                    zJson = _pendingZonioJson;
                    zTicks = _pendingZonioRecvTicks;
                    _pendingZonioJson = null;
                }
            }
            if (zJson != null)
            {
                try
                {
                    var msg = JsonUtility.FromJson<ZonioStateEventMessage>(zJson);
                    if (msg != null && msg.state != null) OnZonioState?.Invoke(msg.state, zTicks);
                }
                catch (Exception e) { Debug.LogWarning("WORKSHOP zonio-state parse: " + e.Message); }
            }

            while (_telemetryEvents.TryDequeue(out var tj))
            {
                try
                {
                    var tm = JsonUtility.FromJson<ZonioUnitTelemetryEventMessage>(tj);
                    if (tm != null && !string.IsNullOrEmpty(tm.unitId)) OnZonioUnitTelemetry?.Invoke(tm);
                }
                catch (Exception e) { Debug.LogWarning("WORKSHOP zonio-unit-telemetry parse: " + e.Message); }
            }

            while (_zonioEvents.TryDequeue(out var ev))
            {
                try
                {
                    if (ev.Type == "zonio-units-delta")
                    {
                        var delta = JsonUtility.FromJson<ZonioUnitsDeltaEventMessage>(ev.Json);
                        if (delta != null) OnZonioUnitsDelta?.Invoke(delta);
                    }
                    else if (ev.Type == "zonio-request-status")
                    {
                        var st = JsonUtility.FromJson<ZonioRequestStatusEventMessage>(ev.Json);
                        if (st != null && st.request != null) OnZonioRequestStatus?.Invoke(st);
                    }
                }
                catch (Exception e) { Debug.LogWarning("WORKSHOP " + ev.Type + " parse: " + e.Message); }
            }
        }

        void OnDestroy() { if (_cts != null) { _cts.Cancel(); _cts = null; } }
    }
}
