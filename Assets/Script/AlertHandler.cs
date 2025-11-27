using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using MixedReality.Toolkit.UX;        // MRTK3 PressableButton
using Newtonsoft.Json.Linq;          // ใช้ parse JSON จาก backend

[DisallowMultipleComponent]
public class AlertHandler : MonoBehaviour
{
    public event Action<AlertData> OnAlertEvent;

    // ---------- PANELS ----------
    [Header("Warning Panel")]
    [SerializeField] GameObject warningPanel;
    [SerializeField] TextMeshProUGUI warnTitleText;
    [SerializeField] TextMeshProUGUI warnMessageText;
    [SerializeField] GameObject warnIcon;
    [SerializeField] GameObject criticalIcon;
    [SerializeField] GameObject infoIcon;
    [SerializeField] PressableButton warnResumeButton;
    [SerializeField] PressableButton warnCancelButton;

    [Header("Cancelled Panel")]
    [SerializeField] GameObject cancelledPanel;
    [SerializeField] TextMeshProUGUI cancelledPartNameText;
    [SerializeField] PressableButton cancelledBackButton;
    [SerializeField] PressableButton cancelledReprintButton;

    [Header("Completed Panel")]
    [SerializeField] GameObject completedPanel;
    [SerializeField] TextMeshProUGUI completedPartNameText;
    [SerializeField] PressableButton completedBackButton;
    [SerializeField] PressableButton completedReprintButton;

    // ---------- Backend (resolve from GlobalBackend, allow override) ----------
    [Header("Backend Override (leave empty to use GlobalBackend)")]
    [SerializeField] string backendBaseOverride = "";
    [SerializeField] string printerIdOverride = "";
    [SerializeField] string adminTokenOverride = "";

    [Header("Behavior")]
    [Tooltip("Auto-hide watchdog only for sticky warning; completed/cancelled stay until user closes.")]
    [SerializeField] float timeoutSec = 30f;

    // ---- state ----
    private bool warningVisible = false;
    private bool stickyWarning = false;
    private float lastPingTime = 0f;

    // main-thread queue
    private readonly Queue<Action> _main = new Queue<Action>();

    // ===== Resolve like AlertSocket =====
    private string ResolvedBackendBase =>
        string.IsNullOrWhiteSpace(backendBaseOverride)
            ? (GlobalBackend.I?.settings?.backendBase ?? "http://127.0.0.1:8001")
            : backendBaseOverride;

    private string ResolvedPrinterId =>
        string.IsNullOrWhiteSpace(printerIdOverride)
            ? (GlobalBackend.I?.DefaultPrinterId ?? "prusa-core-one")
            : printerIdOverride;

    private string ResolvedAdminToken =>
        string.IsNullOrWhiteSpace(adminTokenOverride)
            ? (GlobalBackend.I?.settings?.adminToken ?? "")
            : adminTokenOverride;

    void Awake()
    {
        // hide all at start
        if (warningPanel) warningPanel.SetActive(false);
        if (cancelledPanel) cancelledPanel.SetActive(false);
        if (completedPanel) completedPanel.SetActive(false);
    }

    void Start()
    {
        if (warnResumeButton) warnResumeButton.OnClicked.AddListener(OnPressResume);
        if (warnCancelButton) warnCancelButton.OnClicked.AddListener(OnPressCancel);

        if (cancelledBackButton) cancelledBackButton.OnClicked.AddListener(HideAllPanels);
        if (completedBackButton) completedBackButton.OnClicked.AddListener(HideAllPanels);

        Debug.Log($"[AlertHandler] backend={ResolvedBackendBase}, printerId={ResolvedPrinterId}");
    }

    void Update()
    {
        while (_main.Count > 0)
        {
            var a = _main.Dequeue();
            try { a?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
        }

        // watchdog เฉพาะ Warning sticky เท่านั้น
        if (stickyWarning && warningVisible && Time.time - lastPingTime > timeoutSec)
        {
            Debug.Log("[AlertHandler] warning sticky timeout → hide");
            HideWarning();
        }
    }

    // ===== ENTRY POINT จาก AlertSocket =====
    public void OnAlert(AlertData data)
    {
        _main.Enqueue(() => HandleOnMain(data));
    }

    private void HandleOnMain(AlertData data)
    {
        if (data == null) return;

        OnAlertEvent?.Invoke(data);

        var evt = (data.evt ?? "").ToLowerInvariant();
        switch (evt)
        {
            case "alert":
                stickyWarning = true;
                lastPingTime = Time.time;

                // Title: "Warning [Class]"
                string cls = string.IsNullOrEmpty(data.detected_class) ? "Unknown" : ToTitleCaseSafe(data.detected_class);
                string conf = data.confidence.HasValue ? $" ({data.confidence.Value:F2})" : "";
                string title = $"Warning [{cls}]";
                string msg = $"{data.title ?? ""} {data.message ?? ""}".Trim();
                if (string.IsNullOrEmpty(msg)) msg = $"{cls}{conf}";

                // ภายในพาเนลไม่ต้องการ control จริง → ซ่อนปุ่มในพาเนล
                ShowWarning(title, msg, "warning", requireAction: true);
                break;

            case "alert_close":
            case "issue_cleared":
                HideWarning();
                break;

            case "job_paused":
                // มักจะตามด้วย alert จึงไม่เด้งเอง
                break;

            case "job_canceled":
                HideWarning();
                // ใช้ชื่อจาก event ก่อน (fallback ถ้าไม่มี)
                ShowCancelled(data?.name);
                break;

            case "job_completed":
                HideWarning();
                // ใช้ชื่อจาก event ก่อน (fallback ถ้าไม่มี)
                ShowCompleted(data?.name);
                break;

            case "job_failed":
                HideWarning();
                ShowCancelled(data?.name); // ถ้าต้องการ Failed แยกพาเนล ค่อยเพิ่มได้
                break;

            default:
                break;
        }
    }

    // ====== ใช้เมื่อผูกกับ ActionButtonUI.OnClickPause ======
    public void OnExternalPauseToggle()
    {
        Debug.Log("[AlertHandler] external pause toggle → hide warning panel");
        HideWarning();               // ปิดเฉพาะ WarningPanel ตามที่คุณต้องการ
    }

    // ===== Warning Panel =====
    private void ShowWarning(string title, string message, string severity, bool requireAction)
    {
        HideAllPanels();

        if (!warningPanel)
        {
            Debug.LogWarning("[AlertHandler] Warning Panel not assigned");
            return;
        }

        warningVisible = true;

        warningPanel.SetActive(true);
        if (warnTitleText) warnTitleText.text = title ?? "";
        if (warnMessageText) warnMessageText.text = message ?? "";

        if (warnIcon) warnIcon.SetActive(severity == "warning");
        if (criticalIcon) criticalIcon.SetActive(severity == "critical" || severity == "error");
        if (infoIcon) infoIcon.SetActive(severity == "info");

        // ตอนนี้คุณควบคุม pause/resume ด้วย ActionButtonUI → ซ่อนปุ่มในพาเนลไว้
        if (warnResumeButton) warnResumeButton.gameObject.SetActive(requireAction);
        if (warnCancelButton) warnCancelButton.gameObject.SetActive(requireAction);
    }

    private void HideWarning()
    {
        if (warningPanel) warningPanel.SetActive(false);
        warningVisible = false;
        stickyWarning = false;
        lastPingTime = 0f;
    }

    private static string ToTitleCaseSafe(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return s;
        s = s.Replace("_", " ").Replace("-", " ").Trim();
        var parts = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            var p = parts[i];
            parts[i] = char.ToUpperInvariant(p[0]) + p.Substring(1).ToLowerInvariant();
        }
        return string.Join(" ", parts);
    }

    // ===== Cancelled / Completed Panels =====
    private void ShowCancelled(string fallbackName = null)
    {
        HideAllPanels();
        if (!cancelledPanel)
        {
            Debug.LogWarning("[AlertHandler] Cancelled Panel not assigned");
            return;
        }
        cancelledPanel.SetActive(true);

        // ใช้ชื่อจาก event ก่อน ถ้าไม่มีค่อยไปดึงจาก /octoprint/job
        if (!string.IsNullOrWhiteSpace(fallbackName) && cancelledPartNameText)
            cancelledPartNameText.text = fallbackName;
        else
            StartCoroutine(FetchCurrentPartNameAndSet(cancelledPartNameText));
    }

    private void ShowCompleted(string fallbackName = null)
    {
        HideAllPanels();
        if (!completedPanel)
        {
            Debug.LogWarning("[AlertHandler] Completed Panel not assigned");
            return;
        }
        completedPanel.SetActive(true);

        // ใช้ชื่อจาก event ก่อน ถ้าไม่มีค่อยไปดึงจาก /octoprint/job
        if (!string.IsNullOrWhiteSpace(fallbackName) && completedPartNameText)
            completedPartNameText.text = fallbackName;
        else
            StartCoroutine(FetchCurrentPartNameAndSet(completedPartNameText));
    }

    private void HideAllPanels()
    {
        if (warningPanel) warningPanel.SetActive(false);
        if (cancelledPanel) cancelledPanel.SetActive(false);
        if (completedPanel) completedPanel.SetActive(false);
        warningVisible = false;
        stickyWarning = false;
        lastPingTime = 0f;
    }

    // ===== Buttons (Warning) → POST ไป backend + ปิดพาเนลทันที =====
    private void OnPressResume()
    {
        Debug.Log("[AlertHandler] Resume pressed");
        HideWarning();

        var baseUrl = ResolvedBackendBase.TrimEnd('/');
        var pid = ResolvedPrinterId;
        var body = "{\"command\":\"pause\",\"action\":\"resume\"}";

        var tries = new (string url, bool useAdmin)[] {
            ($"{baseUrl}/printers/{pid}/octoprint/command", true),
        };
        StartCoroutine(PostJsonWithFallback(tries, body));
    }

    private void OnPressCancel()
    {
        Debug.Log("[AlertHandler] Cancel pressed");
        HideWarning();

        var baseUrl = ResolvedBackendBase.TrimEnd('/');
        var pid = ResolvedPrinterId;
        var body = "{\"command\":\"cancel\"}";

        var tries = new (string url, bool useAdmin)[] {
            ($"{baseUrl}/printers/{pid}/octoprint/command", true),
        };
        StartCoroutine(PostJsonWithFallback(tries, body));
    }

    // ---------- helpers (no ref/out with IEnumerator) ----------
    private System.Collections.IEnumerator PostJsonWithFallback((string url, bool useAdmin)[] tries, string json)
    {
        for (int i = 0; i < tries.Length; i++)
        {
            var (url, useAdmin) = tries[i];
            bool success = false; long code = -1;

            yield return PostJson(url, json, useAdmin, (ok, status) =>
            {
                success = ok; code = status;
            });

            if (success) yield break;

            Debug.LogWarning($"[AlertHandler] POST failed {code} → try next endpoint (#{i + 2}/{tries.Length})");
        }

        Debug.LogError("[AlertHandler] all resume/cancel endpoints failed");
    }

    private System.Collections.IEnumerator PostJson(string url, string json, bool useAdmin, Action<bool, long> onDone)
    {
        bool ok = false; long code = -1;

        using (var req = new UnityWebRequest(url, "POST"))
        {
            byte[] body = System.Text.Encoding.UTF8.GetBytes(json);
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");

            if (useAdmin)
            {
                var admin = ResolvedAdminToken;
                if (!string.IsNullOrEmpty(admin))
                    req.SetRequestHeader("X-Admin-Token", admin);
            }

            yield return req.SendWebRequest();
            code = req.responseCode;

            if (req.result == UnityWebRequest.Result.Success || code == 204)
            {
                ok = (code >= 200 && code < 300) || code == 0;
                Debug.Log($"[AlertHandler] POST {url} ok: {code} | {req.downloadHandler?.text}");
            }
            else
            {
                Debug.LogWarning($"[AlertHandler] POST {url} failed: {code} {req.error} | {req.downloadHandler?.text}");
            }

            onDone?.Invoke(ok, code);
        }
    }

    // ===== GET ชื่อชิ้นงานปัจจุบัน (ผ่าน backend proxy ไป OctoPrint) =====
    private System.Collections.IEnumerator FetchCurrentPartNameAndSet(TextMeshProUGUI target)
    {
        if (target == null) yield break;

        var baseUrl = ResolvedBackendBase.TrimEnd('/');
        var pid = ResolvedPrinterId;
        var url = $"{baseUrl}/printers/{pid}/octoprint/job?force=1";

        using (var req = UnityWebRequest.Get(url))
        {
            var admin = ResolvedAdminToken;
            if (!string.IsNullOrEmpty(admin))
                req.SetRequestHeader("X-Admin-Token", admin);

            yield return req.SendWebRequest();

            string partName = "";
            if (req.result == UnityWebRequest.Result.Success && !string.IsNullOrEmpty(req.downloadHandler.text))
            {
                try
                {
                    var obj = JObject.Parse(req.downloadHandler.text);

                    // --- รองรับหลายรูปแบบ ---
                    partName =
                        (string)(obj["job"]?["file"]?["display"]
                            ?? obj["job"]?["file"]?["display_name"]
                            ?? obj["job"]?["file"]?["name"]
                            ?? obj["job"]?["file"]?["filename"]
                            ?? obj["mapped"]?["filename"]
                            ?? obj["mapped"]?["name"]
                            ?? obj["name"]
                        ) ?? "";
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[AlertHandler] parse part name failed: {e.Message}");
                }
            }

            target.text = string.IsNullOrWhiteSpace(partName) ? "[Part Name]" : partName;
        }
    }

}
