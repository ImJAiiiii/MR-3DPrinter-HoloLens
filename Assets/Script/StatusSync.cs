using UnityEngine;
using TMPro;
using UnityEngine.Networking;
using System.Collections;

public class StatusSync : MonoBehaviour
{
    [Header("Targets")]
    public StatusBadge badge;
    public TMP_Text statusTextOptional;
    public ModeBadge modeBadge;

    [Header("Printer (Global)")]
    [Tooltip("ปล่อยว่างเพื่อใช้ Default Printer จาก BackendSettings.asset")]
    public string printerIdOverride = "";

    [Range(0.2f, 5f)]
    public float pollSeconds = 1f;

    Coroutine loop;

    [System.Serializable]
    class PrinterStatusOut
    {
        public string printer_id;
        public string display_name;
        public bool is_online;
        public string state;
        public string status_text;
        public float progress;
        public float temp_nozzle;
        public float temp_bed;
        public string updated_at;
    }

    string PrinterId =>
        string.IsNullOrEmpty(printerIdOverride)
            ? GlobalBackend.I?.DefaultPrinterId ?? "prusa-core-one"
            : printerIdOverride;

    void OnEnable()
    {
        if (loop != null) StopCoroutine(loop);
        loop = StartCoroutine(PollLoop());
    }

    void OnDisable()
    {
        if (loop != null) StopCoroutine(loop);
    }

    IEnumerator PollLoop()
    {
        yield return FetchOnce();
        while (true)
        {
            yield return new WaitForSeconds(pollSeconds);
            yield return FetchOnce();
        }
    }

    IEnumerator FetchOnce()
    {
        var url = GlobalBackend.I.Url($"/printers/{PrinterId}/status");

        using (var req = UnityWebRequest.Get(url))
        {
            var headers = GlobalBackend.I.BuildAuthHeaders();
            foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);

            req.timeout = Mathf.CeilToInt(Mathf.Max(3f, pollSeconds * 2f));
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif

            if (!ok || string.IsNullOrEmpty(req.downloadHandler.text))
            {
                SetOfflineUI("Printer is offline");
                yield break;
            }

            PrinterStatusOut st = null;
            try { st = JsonUtility.FromJson<PrinterStatusOut>(req.downloadHandler.text); }
            catch
            {
                SetOfflineUI("Printer is offline");
                yield break;
            }

            // ถ้า offline → trigger sync job จาก octoprint
            if (st != null && !st.is_online)
            {
                var syncUrl = GlobalBackend.I.Url($"/printers/{PrinterId}/octoprint/job");
                using (var syncReq = UnityWebRequest.Get(syncUrl))
                {
                    var hdr = GlobalBackend.I.BuildAuthHeaders();
                    foreach (var kv in hdr) syncReq.SetRequestHeader(kv.Key, kv.Value);
                    syncReq.timeout = Mathf.CeilToInt(Mathf.Max(3f, pollSeconds * 2f));
                    yield return syncReq.SendWebRequest();
                }

                // อ่าน status ใหม่หลัง sync
                using (var req2 = UnityWebRequest.Get(url))
                {
                    var hdr = GlobalBackend.I.BuildAuthHeaders();
                    foreach (var kv in hdr) req2.SetRequestHeader(kv.Key, kv.Value);
                    req2.timeout = Mathf.CeilToInt(Mathf.Max(3f, pollSeconds * 2f));
                    yield return req2.SendWebRequest();

                    if (req2.result == UnityWebRequest.Result.Success && !string.IsNullOrEmpty(req2.downloadHandler.text))
                    {
                        try { st = JsonUtility.FromJson<PrinterStatusOut>(req2.downloadHandler.text); }
                        catch { }
                    }
                }
            }

            // อัปเดต UI
            if (st == null)
            {
                SetOfflineUI("Printer is offline");
                yield break;
            }

            if (badge) badge.SetOnline(st.is_online);
            var mode = NormalizeMode(st.state);
            if (modeBadge) modeBadge.SetMode(mode);

            if (statusTextOptional)
            {
                var text = st.is_online
                    ? (!string.IsNullOrEmpty(st.status_text) ? st.status_text : "Printer is ready")
                    : "Offline";
                statusTextOptional.text = text;
            }
        }
    }

    void SetOfflineUI(string msg)
    {
        if (badge) badge.SetOnline(false);
        if (statusTextOptional) statusTextOptional.text = msg;
        if (modeBadge) modeBadge.SetMode("Normal");
    }

    string NormalizeMode(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "Normal";
        var t = s.Trim().ToLowerInvariant();
        if (t == "printing" || t == "running") return "Printing";
        if (t == "queued") return "Queued";
        if (t == "paused" || t == "hold") return "Paused";
        if (t == "completed" || t == "finished" || t == "success" || t == "done") return "Completed";
        if (t == "cancelling" || t == "canceling" || t == "cancelled" || t == "canceled") return "Cancelling";
        if (t == "error" || t == "failed" || t == "aborted") return "Error";
        return "Normal";
    }
}
