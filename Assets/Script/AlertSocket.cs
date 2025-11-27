using NativeWebSocket;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

[DisallowMultipleComponent]
public class AlertSocket : MonoBehaviour
{
    [Header("Printer / Target")]
    [Tooltip("ปล่อยว่างเพื่อใช้ Default จาก BackendSettings.asset")]
    public string printerIdOverride = "*";

    [Header("Unity Handler")]
    public AlertHandler alertHandler;

    [Header("Connection")]
    public float pingIntervalSec = 20f;
    public float reconnectInitialDelay = 2f;
    public float reconnectMaxDelay = 30f;

    [Header("Dedupe")]
    [Tooltip("กันเด้งซ้ำภายในช่วงเวลานี้ (วินาที)")]
    public float dedupeWindowSec = 10f;

    private WebSocket ws;
    private float nextPingAt;
    private bool connecting;
    private bool closing;
    private float reconnectDelay;
    private readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();

    // recent keys -> expireAt
    private readonly Dictionary<string, float> recentKeys = new Dictionary<string, float>();

    string PrinterId =>
        string.IsNullOrEmpty(printerIdOverride)
            ? GlobalBackend.I?.DefaultPrinterId ?? "*"
            : printerIdOverride;

    private string BuildWsUrl()
    {
        var baseHttp = GlobalBackend.I?.settings?.backendBase ?? "http://127.0.0.1:8001";
        var url = baseHttp.TrimEnd('/');

        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = "wss://" + url.Substring("https://".Length);
        else if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            url = "ws://" + url.Substring("http://".Length);

        // append printer + token
        var token = GlobalBackend.I?.settings?.token;
        var q = $"printer_id={Uri.EscapeDataString((PrinterId ?? "*").ToLowerInvariant())}";
        if (!string.IsNullOrEmpty(token))
            q += $"&token={Uri.EscapeDataString(token)}";

        return $"{url}/notifications/ws/alerts?{q}";
    }

    private async void Start()
    {
        if (!alertHandler) alertHandler = FindObjectOfType<AlertHandler>();
        reconnectDelay = reconnectInitialDelay;
        await Connect();
    }

    private async Task Connect()
    {
        if (connecting) return;
        connecting = true;
        closing = false;

        if (ws != null)
        {
            try
            {
                if (ws.State == WebSocketState.Open || ws.State == WebSocketState.Connecting)
                    await ws.Close();
            }
            catch { }
            ws = null;
        }

        var wsUrl = BuildWsUrl();
        Debug.Log($"[AlertSocket] connecting {wsUrl}");
        ws = new WebSocket(wsUrl);

        ws.OnOpen += () =>
        {
            Debug.Log("[AlertSocket] connected");
            reconnectDelay = reconnectInitialDelay;
            nextPingAt = Time.time + pingIntervalSec;
        };

        ws.OnError += (err) =>
        {
            Debug.LogWarning($"[AlertSocket] error: {err}");
        };

        ws.OnClose += (code) =>
        {
            Debug.LogWarning($"[AlertSocket] closed: {code}");
            if (!closing) ScheduleReconnect();
        };

        ws.OnMessage += (bytes) =>
        {
            var json = Encoding.UTF8.GetString(bytes);
            Debug.Log($"[AlertSocket] on-message: {json}");
            HandleMessage(json);
        };

        try
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            ws.Connect();
#else
            await ws.Connect();
#endif
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[AlertSocket] connect failed: {e.Message}");
            ScheduleReconnect();
        }
        finally
        {
            connecting = false;
        }
    }

    private void ScheduleReconnect()
    {
        if (closing) return;
        CancelInvoke(nameof(TryReconnect));
        reconnectDelay = Mathf.Min(reconnectMaxDelay, Mathf.Max(reconnectDelay * 1.7f, reconnectInitialDelay));
        Debug.Log($"[AlertSocket] reconnect in {reconnectDelay:0.0}s");
        Invoke(nameof(TryReconnect), reconnectDelay);
    }

    private async void TryReconnect() => await Connect();

    private void HandleMessage(string json)
    {
        try
        {
            var o = JObject.Parse(json);

            // --- normalize / mapping ---
            string evt = (o.Value<string>("event") ?? o.Value<string>("evt") ?? "").Trim();
            string status = (o.Value<string>("status") ?? "").Trim().ToLowerInvariant();
            string pid = (o.Value<string>("printer_id") ?? "").Trim().ToLowerInvariant();
            string jobId = o["job_id"]?.ToString() ?? "";

            if (string.Equals(evt, "job_status", StringComparison.OrdinalIgnoreCase))
            {
                if (status == "completed") evt = "job_completed";
                else if (status == "cancelled" || status == "canceled") evt = "job_canceled";
                else if (status == "failed") evt = "job_failed";
            }

            // --- DEDUPE KEY ---
            string key = $"{evt}|{status}|{pid}|{jobId}";
            float now = Time.unscaledTime;
            if (IsDup(key, now))
            {
                Debug.Log($"[AlertSocket] drop-dup {key}");
                return;
            }

            // --- extract name from multiple possible locations ---
            string name =
                o.Value<string>("name")
                ?? o.Value<string>("job_name")
                ?? o.SelectToken("data.name")?.ToString()
                ?? o.SelectToken("data.job_name")?.ToString()
                ?? o.SelectToken("job.name")?.ToString()
                ?? o.SelectToken("job.file.display")?.ToString()
                ?? o.SelectToken("job.file.display_name")?.ToString()
                ?? o.SelectToken("job.file.name")?.ToString()
                ?? o.SelectToken("mapped.filename")?.ToString()
                ?? "";

            // --- build AlertData for AlertHandler.OnAlert() ---
            var data = new AlertData
            {
                evt = evt,
                title = o.Value<string>("title") ?? "",
                message = o.Value<string>("message") ?? "",
                severity = o.Value<string>("severity") ?? "",
                detected_class = o.Value<string>("detected_class") ?? "",
                image_url = o.Value<string>("image_url") ?? "",
                video_url = o.Value<string>("video_url") ?? "",
                confidence = TryGetFloat(o["confidence"]),
                ts = TryGetFloat(o["ts"]) ?? 0f,
                name = name
            };

            mainThread.Enqueue(() =>
            {
                if (alertHandler) alertHandler.OnAlert(data);
                else Debug.LogWarning("[AlertSocket] alertHandler is null");
            });
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[AlertSocket] bad json: {ex.Message}\n{json}");
        }
    }

    private float? TryGetFloat(JToken t)
    {
        if (t == null) return null;
        if (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) return (float)t.Value<double>();
        return null;
    }

    private bool IsDup(string key, float now)
    {
        // clean a few expired keys (cheap)
        if (recentKeys.Count > 32)
        {
            var toRemove = new List<string>();
            foreach (var kv in recentKeys)
                if (now >= kv.Value) toRemove.Add(kv.Key);
            foreach (var k in toRemove) recentKeys.Remove(k);
        }

        if (recentKeys.TryGetValue(key, out var until) && now < until)
            return true;

        recentKeys[key] = now + Mathf.Max(2f, dedupeWindowSec);
        return false;
    }

    private async void Update()
    {
        // flush main thread actions
        while (mainThread.TryDequeue(out var action))
        {
            try { action?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        WebSocket.DispatchMessageQueue();
#else
        if (ws != null)
        {
            try { ws.DispatchMessageQueue(); } catch { }
        }
#endif

        // heartbeat ping
        if (ws != null && ws.State == WebSocketState.Open && Time.time >= nextPingAt)
        {
            nextPingAt = Time.time + pingIntervalSec;
            try { await ws.SendText("ping"); } catch { }
        }
    }

    private async void OnDestroy()
    {
        closing = true;
        CancelInvoke(nameof(TryReconnect));
        if (ws != null && (ws.State == WebSocketState.Open || ws.State == WebSocketState.Connecting))
        {
            try { await ws.Close(); } catch { }
        }
        ws = null;
    }

    private async void OnApplicationQuit()
    {
        closing = true;
        CancelInvoke(nameof(TryReconnect));
        if (ws != null && (ws.State == WebSocketState.Open || ws.State == WebSocketState.Connecting))
        {
            try { await ws.Close(); } catch { }
        }
    }
}

// ====== ใช้ร่วมกับ AlertHandler.cs เวอร์ชัน popup ======
[Serializable]
public class AlertData
{
    public string evt;
    public string title;
    public string message;
    public string severity;
    public string detected_class;
    public string image_url;
    public string video_url;
    public float? confidence;
    public float ts;

    // ส่งให้ AlertHandler ใช้ขึ้นชื่อใน Completed/Cancelled
    public string name;
}
