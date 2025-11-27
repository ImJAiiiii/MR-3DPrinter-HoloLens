using MixedReality.Toolkit.UX;
using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class ActionButtonUI : MonoBehaviour
{
    [Header("Pause Button")]
    public PressableButton pauseButton;
    public Graphic pauseGraphic;             // RawImage / Image / TMP
    public Material pauseDefaultMaterial;
    public Material pauseActiveMaterial;

    [Header("Cancel Button")]
    public PressableButton cancelButton;
    public Graphic cancelGraphic;
    public Material cancelDefaultMaterial;
    public Material cancelActiveMaterial;

    [Header("Cancel Popup")]
    public CancelManager cancelManager;
    public TextMeshProUGUI currentPartName;

    [Header("Backend (Global)")]
    [Tooltip("ปล่อยว่างเพื่อใช้ endpoint จาก BackendSettings.asset (ค่าเริ่มต้น: /cmd/pause)")]
    public string pauseEndpointOverride = "";

    private bool isPauseActive = false;
    private bool pauseInFlight = false;

    void Start()
    {
        if (pauseButton) pauseButton.OnClicked.AddListener(OnPauseClick);
        if (cancelButton) cancelButton.OnClicked.AddListener(OnCancelClick);

        if (pauseGraphic) pauseGraphic.material = pauseDefaultMaterial;
        if (cancelGraphic) cancelGraphic.material = cancelDefaultMaterial;
    }

    // ===== Public controls (optional external binding) =====
    public void Toggle() { if (!pauseInFlight) StartCoroutine(SendPauseAction("toggle")); }
    public void Pause() { if (!pauseInFlight) StartCoroutine(SendPauseAction("pause")); }
    public void Resume() { if (!pauseInFlight) StartCoroutine(SendPauseAction("resume")); }

    // ===== Pause =====
    public void OnPauseClick()
    {
        if (pauseInFlight) return;
        StartCoroutine(SendPauseAction("toggle"));
    }

    public void ResumePrint()  // เรียกจาก CancelManager ได้
    {
        if (pauseInFlight) return;
        StartCoroutine(SendPauseAction("resume"));
    }

    private IEnumerator SendPauseAction(string action)
    {
        // safety: ต้องมี GlobalBackend ในซีน
        if (GlobalBackend.I == null || GlobalBackend.I.settings == null)
        {
            Debug.LogError("[ActionButtonUI] GlobalBackend / BackendSettings is missing in scene.");
            yield break;
        }

        pauseInFlight = true;
        if (pauseGraphic) pauseGraphic.material = pauseActiveMaterial;

        // --- สร้าง URL จาก GlobalBackend ---
        var endpoint = string.IsNullOrEmpty(pauseEndpointOverride)
            ? GlobalBackend.I.settings.pauseEndpoint
            : pauseEndpointOverride;
        var url = GlobalBackend.I.Url(endpoint);

        var json = "{\"action\":\"" + action + "\"}";
        string respText = null;

        using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");

            // --- ใส่เฮดเดอร์จาก GlobalBackend (X-Auth / Bearer / Admin ฯลฯ) ---
            var headers = GlobalBackend.I.BuildAuthHeaders();
            foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);

            req.timeout = 12;
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success);
#else
            bool ok = !req.isHttpError && !req.isNetworkError;
#endif
            respText = req.downloadHandler != null ? req.downloadHandler.text : null;

            if (!ok)
            {
                Debug.LogError($"[ActionButtonUI] pause/resume '{action}' failed {req.responseCode} {req.error} :: {respText}");
                if (pauseGraphic) pauseGraphic.material = isPauseActive ? pauseActiveMaterial : pauseDefaultMaterial;
                pauseInFlight = false;
                yield break;
            }
        }

        // ---- Parse หลายรูปแบบ ----
        bool? paused = TryParsePaused(respText);
        if (paused.HasValue)
        {
            isPauseActive = paused.Value;
        }
        else
        {
            var p = JsonUtility.FromJson<PauseResp>(SanitizeForJsonUtility(respText));
            if (p != null && !string.IsNullOrEmpty(p.action))
            {
                isPauseActive = (p.action == "pause");
            }
            else
            {
                string t = (respText ?? "").ToLowerInvariant();
                if (t.Contains("\"paused\":true") || t.Contains("\"state\":\"paused\""))
                    isPauseActive = true;
                else if (t.Contains("\"paused\":false") || t.Contains("\"state\":\"operational\"") || t.Contains("\"action\":\"resume\""))
                    isPauseActive = false;

                Debug.Log($"[ActionButtonUI] Response ambiguous, keep isPauseActive={isPauseActive}. Raw={respText}");
            }
        }

        if (pauseGraphic)
            pauseGraphic.material = isPauseActive ? pauseActiveMaterial : pauseDefaultMaterial;

        Debug.Log($"[ActionButtonUI] action='{action}' → paused={isPauseActive} :: {respText}");
        pauseInFlight = false;
    }

    // พาร์ส paused แบบยืดหยุ่น
    private bool? TryParsePaused(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        var t = raw.ToLowerInvariant();

        if (t.Contains("\"paused\":true")) return true;
        if (t.Contains("\"paused\":false")) return false;

        if (t.Contains("\"state\":\"paused\"")) return true;
        if (t.Contains("\"state\":\"operational\"")) return false;

        if (t.Contains("\"status\"") && t.Contains("\"paused\":true")) return true;
        if (t.Contains("\"status\"") && t.Contains("\"paused\":false")) return false;

        return null;
    }

    // บาง API ใส่คอมเมนต์/คอมม่าผิด ให้ช่วยตัดเศษที่ทำให้ JsonUtility พัง
    private string SanitizeForJsonUtility(string s)
    {
        if (string.IsNullOrEmpty(s)) return "{}";
        s = s.Trim();
        if (!s.StartsWith("{")) s = "{\"raw\":" + JsonEscape(s) + "}";
        return s;
    }

    private string JsonEscape(string s)
    {
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";
    }

    [System.Serializable] class PauseResp { public bool ok; public string action; public string state; public bool paused; }

    // ===== Cancel =====
    public void OnCancelClick()
    {
        if (cancelGraphic) cancelGraphic.material = cancelActiveMaterial;

        if (!cancelManager)
        {
            Debug.LogError("[ActionButtonUI] cancelManager is NULL");
            return;
        }

        var name = currentPartName ? currentPartName.text : null;
        if (!string.IsNullOrEmpty(name) && name != "—")
            cancelManager.ShowCancelPopup(name);
        else
            cancelManager.ShowCancelPopupAuto();
    }

    // เรียกจากปุ่ม "Go Back" ใน popup
    public void OnCancelPopupGoBack()
    {
        ResetCancelState();
    }

    // เรียกจากปุ่ม "Confirm / Yes, cancel" ใน popup
    public void OnCancelPopupConfirm()
    {
        ResetCancelState();
    }

    // คืนค่าวัสดุปุ่มยกเลิกเป็นค่า default
    public void ResetCancelState()
    {
        if (cancelGraphic) cancelGraphic.material = cancelDefaultMaterial;
    }
}
