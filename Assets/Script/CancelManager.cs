using UnityEngine;
using TMPro;
using UnityEngine.UI;
using UnityEngine.Networking;
using System;
using System.Collections;
using System.Text.RegularExpressions;

public class CancelManager : MonoBehaviour
{
    public void ShowCancelPopup() { ShowCancelManual(null); }
    public void ShowCancelPopup(string name) { ShowCancelManual(name); }
    public void ShowCancelPopupAuto() { ShowWarningFromAlert(null); }

    public enum PopupOwner { None, Alert, Manual }

    [Header("PANELS")]
    public GameObject warningPanel;
    public GameObject cancelPanel;

    [Header("WARNING PANEL UI")]
    public TextMeshProUGUI warnTitleTMP;
    public TextMeshProUGUI warnMsgTMP;
    public TextMeshProUGUI warnPartNameTMP;
    public GameObject warnLeftButton;
    public GameObject warnRightButton;
    public TextMeshProUGUI warnLeftTextTMP;
    public TextMeshProUGUI warnRightTextTMP;

    [Header("CANCEL CONFIRM PANEL UI")]
    public TextMeshProUGUI cancelTitleTMP;
    public TextMeshProUGUI cancelPartNameTMP;
    public GameObject cancelLeftButton;
    public GameObject cancelRightButton;
    public TextMeshProUGUI cancelLeftTextTMP;
    public TextMeshProUGUI cancelRightTextTMP;

    [Header("Placement")]
    public bool showInFrontOfCamera = true;
    public float distanceFromCamera = 0.6f;
    public Vector3 worldOffset = Vector3.zero;
    public int canvasSortingOrder = 2000;
    public string uiLayerName = "UI";
    public GameObject mainPanel;

    [Header("References")]
    public ActionButtonUI actionUI;

    [Header("Printer (Global)")]
    [Tooltip("ปล่อยว่างเพื่อใช้ Default จาก BackendSettings.asset")]
    public string printerIdOverride = "";

    [Header("Copy (editable)")]
    [TextArea] public string warnTitle = "[Warning]";
    [TextArea] public string warnMessage = "Do you want to cancel this part?";
    [TextArea] public string warnLeftCopy = "Resume Print";
    [TextArea] public string warnRightCopy = "Yes, Cancel";
    [TextArea] public string cancelTitle = "Cancel printing this part?";
    [TextArea] public string cancelLeftCopy = "Go Back";
    [TextArea] public string cancelRightCopy = "Yes, Cancel";
    [TextArea] public string partPlaceholder = "[Part Name]";

    public PopupOwner Owner { get; private set; } = PopupOwner.None;
    private int? currentJobId = null;
    private string currentPartName = null;

    void Awake()
    {
        if (warningPanel && warningPanel.activeSelf) warningPanel.SetActive(false);
        if (cancelPanel && cancelPanel.activeSelf) cancelPanel.SetActive(false);

        ApplyWarningTexts(null);
        ApplyCancelTexts(null);
    }

    // ===========================================================
    // Public API
    // ===========================================================
    string PrinterId =>
        string.IsNullOrEmpty(printerIdOverride)
            ? GlobalBackend.I?.DefaultPrinterId ?? "prusa-core-one"
            : printerIdOverride;

    void AddAuth(UnityWebRequest req)
    {
        foreach (var kv in GlobalBackend.I.BuildAuthHeaders())
            req.SetRequestHeader(kv.Key, kv.Value);
    }

    public void ShowWarningFromAlert(string partNameOrNull)
    {
        if (cancelPanel && cancelPanel.activeSelf) return;

        Owner = PopupOwner.Alert;
        currentPartName = partNameOrNull;

        if (showInFrontOfCamera) PlacePanelInFrontOfCamera(warningPanel);
        else EnsureParentOnMainPanel(warningPanel);

        ShowOnly(true);
        ApplyWarningTexts(partNameOrNull);

        if (string.IsNullOrWhiteSpace(partNameOrNull))
            StartCoroutine(FetchCurrentJobAndUpdateNames());
    }

    public void ShowCancelManual(string partNameOrNull)
    {
        Owner = PopupOwner.Manual;
        currentPartName = partNameOrNull;

        if (showInFrontOfCamera) PlacePanelInFrontOfCamera(cancelPanel);
        else EnsureParentOnMainPanel(cancelPanel);

        ShowOnly(false);
        ApplyCancelTexts(partNameOrNull);

        if (string.IsNullOrWhiteSpace(partNameOrNull))
            StartCoroutine(FetchCurrentJobAndUpdateNames());
    }

    public void CloseWarningIfAlert()
    {
        if (Owner == PopupOwner.Alert) HideAll();
    }

    // ===========================================================
    // Button handlers
    // ===========================================================
    public void OnWarningLeftPressed()
    {
        if (actionUI != null) actionUI.ResumePrint();
        else StartCoroutine(ResumeJobFallback());
        HideAll();
    }

    public void OnWarningRightPressed()
    {
        ShowCancelManual(currentPartName);
    }

    public void OnCancelLeftPressed()
    {
        HideAll();
    }

    public void OnCancelRightPressed()
    {
        if (!currentJobId.HasValue || currentJobId.Value == 0)
            StartCoroutine(CancelWithEnsureFetch());
        else
            StartCoroutine(CancelJob(currentJobId.Value));
    }

    // ===========================================================
    // Backend actions (ใช้ GlobalBackend)
    // ===========================================================
    IEnumerator FetchCurrentJobAndUpdateNames()
    {
        string url = GlobalBackend.I.Url($"/printers/{PrinterId}/current-job");
        yield return FetchToExtract(url, true, true);

        // fallback → octoprint/job
        if (string.IsNullOrWhiteSpace(currentPartName))
        {
            string url2 = GlobalBackend.I.Url($"/printers/{PrinterId}/octoprint/job");
            using var req = UnityWebRequest.Get(url2);
            AddAuth(req);
            req.timeout = 8;
            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                var raw = req.downloadHandler.text ?? "";
                var m = Regex.Match(raw, "\"display\"\\s*:\\s*\"([^\"]+)\"|\"name\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success)
                {
                    currentPartName = string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[2].Value : m.Groups[1].Value;
                    UpdatePartLabels();
                }
            }
        }
    }

    IEnumerator FetchToExtract(string url, bool updatePartName, bool updateJobId)
    {
        using var req = UnityWebRequest.Get(url);
        AddAuth(req);
        req.timeout = 8;
        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success)
        {
            string raw = req.downloadHandler.text ?? "";
            var parsed = TryExtractJob(raw, out int jobId, out string fileName);

            if (parsed)
            {
                if (updateJobId && jobId != 0) currentJobId = jobId;
                if (updatePartName && !string.IsNullOrWhiteSpace(fileName)) currentPartName = fileName;
                UpdatePartLabels();
            }
        }
    }

    IEnumerator CancelJob(int jobId)
    {
        string url = GlobalBackend.I.Url($"/printers/{PrinterId}/queue/{jobId}/cancel");
        using var req = PostEmptyJson(url);
        AddAuth(req);
        req.timeout = 10;

        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success)
        {
            Debug.Log($"[CancelManager] Cancel OK job={jobId}");
            HideAll();
        }
        else
        {
            Debug.LogError($"[CancelManager] Cancel failed {req.responseCode} {req.error}");
        }
    }

    IEnumerator CancelPrinterNoId()
    {
        string url = GlobalBackend.I.Url($"/printers/{PrinterId}/cancel");
        using var req = PostEmptyJson(url);
        AddAuth(req);
        req.timeout = 10;
        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success)
            HideAll();
        else
            Debug.LogError($"[CancelManager] Cancel no-id failed {req.responseCode}");
    }

    IEnumerator CancelWithEnsureFetch()
    {
        yield return FetchCurrentJobAndUpdateNames();
        if (currentJobId.HasValue && currentJobId.Value != 0)
            yield return CancelJob(currentJobId.Value);
        else
            yield return CancelPrinterNoId();
    }

    IEnumerator ResumeJobFallback()
    {
        string url = GlobalBackend.I.Url($"/printers/{PrinterId}/resume");
        using var req = PostEmptyJson(url);
        AddAuth(req);
        req.timeout = 10;
        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success) HideAll();
        else Debug.LogError($"[CancelManager] Resume failed {req.responseCode}");
    }

    // ===========================================================
    // UI Helpers
    // ===========================================================
    void ShowOnly(bool warning)
    {
        if (warningPanel) warningPanel.SetActive(warning);
        if (cancelPanel) cancelPanel.SetActive(!warning);
    }

    void ApplyWarningTexts(string part)
    {
        if (warnTitleTMP) warnTitleTMP.text = warnTitle;
        if (warnMsgTMP) warnMsgTMP.text = warnMessage;
        if (warnPartNameTMP) warnPartNameTMP.text = string.IsNullOrWhiteSpace(part) ? partPlaceholder : part;
        if (warnLeftTextTMP) warnLeftTextTMP.text = warnLeftCopy;
        if (warnRightTextTMP) warnRightTextTMP.text = warnRightCopy;
    }

    void ApplyCancelTexts(string part)
    {
        if (cancelTitleTMP) cancelTitleTMP.text = cancelTitle;
        if (cancelPartNameTMP) cancelPartNameTMP.text = string.IsNullOrWhiteSpace(part) ? partPlaceholder : part;
        if (cancelLeftTextTMP) cancelLeftTextTMP.text = cancelLeftCopy;
        if (cancelRightTextTMP) cancelRightTextTMP.text = cancelRightCopy;
    }

    void UpdatePartLabels()
    {
        if (warnPartNameTMP && warningPanel && warningPanel.activeSelf)
            warnPartNameTMP.text = string.IsNullOrWhiteSpace(currentPartName) ? partPlaceholder : currentPartName;
        if (cancelPartNameTMP && cancelPanel && cancelPanel.activeSelf)
            cancelPartNameTMP.text = string.IsNullOrWhiteSpace(currentPartName) ? partPlaceholder : currentPartName;
    }

    public void HideAll()
    {
        Owner = PopupOwner.None;
        if (warningPanel) warningPanel.SetActive(false);
        if (cancelPanel) cancelPanel.SetActive(false);
    }

    static UnityWebRequest PostEmptyJson(string url)
    {
        var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
        req.uploadHandler = new UploadHandlerRaw(Array.Empty<byte>());
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        return req;
    }

    // ===========================================================
    // Placement / Utility (เหมือนเดิม)
    // ===========================================================
    void EnsureParentOnMainPanel(GameObject panel)
    {
        if (!panel) return;
        if (mainPanel && panel.transform.parent != mainPanel.transform)
            panel.transform.SetParent(mainPanel.transform, false);
    }

    void PlacePanelInFrontOfCamera(GameObject panel)
    {
        if (!panel) return;
        var cam = Camera.main;
        if (!cam) { EnsureParentOnMainPanel(panel); return; }

        var canvas = panel.GetComponentInChildren<Canvas>(true);
        if (!canvas) canvas = panel.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = cam;
        canvas.sortingOrder = canvasSortingOrder;
        canvas.overrideSorting = true;
        if (!panel.GetComponent<GraphicRaycaster>()) panel.AddComponent<GraphicRaycaster>();

        panel.transform.position = cam.transform.position + cam.transform.forward * distanceFromCamera + worldOffset;
        panel.transform.rotation = Quaternion.LookRotation(panel.transform.position - cam.transform.position);
    }

    // ===========================================================
    // Regex Parser
    // ===========================================================
    static readonly Regex RX_JOB_ID =
        new Regex("\"job_id\"\\s*:\\s*(\\d+)|\"id\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
    static readonly Regex RX_FILE_NAME =
        new Regex("\"file_name\"\\s*:\\s*\"([^\"]+)\"|\"name\"\\s*:\\s*\"([^\"]+)\"|\"display\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

    static bool TryExtractJob(string raw, out int jobId, out string fileName)
    {
        jobId = 0;
        fileName = null;
        if (string.IsNullOrEmpty(raw)) return false;
        try
        {
            var scope = Regex.Match(raw, "\"(job|current|active|processing)\"\\s*:\\s*\\{.*?\\}", RegexOptions.Singleline);
            var src = scope.Success ? scope.Value : raw;

            var mId = RX_JOB_ID.Match(src);
            if (mId.Success)
                int.TryParse(!string.IsNullOrEmpty(mId.Groups[1].Value) ? mId.Groups[1].Value : mId.Groups[2].Value, out jobId);

            var mName = RX_FILE_NAME.Match(src);
            if (mName.Success)
                fileName = !string.IsNullOrEmpty(mName.Groups[1].Value) ? mName.Groups[1].Value :
                           !string.IsNullOrEmpty(mName.Groups[2].Value) ? mName.Groups[2].Value :
                           mName.Groups[3].Value;

            return jobId != 0 || !string.IsNullOrWhiteSpace(fileName);
        }
        catch { return false; }
    }
}
