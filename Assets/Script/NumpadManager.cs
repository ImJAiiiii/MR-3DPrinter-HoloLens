using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.Networking;
using System.Collections;
using System.Text;
using System.Globalization;
using System;

public class NumpadManager : MonoBehaviour
{
    [Header("Panel & Labels")]
    public GameObject numpadPanel;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI inputText;

    [Header("Readout (for display after set)")]
    public TextMeshProUGUI nozzleText;
    public TextMeshProUGUI bedText;

    [Header("Target highlight")]
    public Graphic nozzleButtonGraphic;
    public Graphic bedButtonGraphic;
    public Graphic speedButtonGraphic;
    public Material defaultMaterial;
    public Material activeMaterial;

    [Header("Printer")]
    [Tooltip("ปล่อยว่างเพื่อใช้ Default Printer จาก BackendSettings.asset")]
    public string printerIdOverride = "";

    [Header("Optional UI")]
    public Button okButton;
    public TextMeshProUGUI feedbackText;

    [Header("Limits")]
    public int nozzleMin = 0;
    public int nozzleMax = 300;
    public int bedMin = 0;
    public int bedMax = 130;

    [Header("Limits - Speed")]
    public int speedMin = 10;
    public int speedMax = 200;

    [Header("Request")]
    public int requestTimeoutSec = 12;

    private string currentTarget;
    private string currentInput = "";
    private bool isTyping = false;
    private Coroutine cursorCoroutine;

    void Start()
    {
        if (numpadPanel) numpadPanel.SetActive(false);
        if (nozzleButtonGraphic) nozzleButtonGraphic.material = defaultMaterial;
        if (bedButtonGraphic) bedButtonGraphic.material = defaultMaterial;
        if (feedbackText) feedbackText.text = "";

        StartCoroutine(RefreshTemps());
    }

    string PrinterId =>
        string.IsNullOrEmpty(printerIdOverride)
            ? GlobalBackend.I?.DefaultPrinterId ?? "prusa-core-one"
            : printerIdOverride;

    // ---------------- UI CONTROL ----------------
    public void OpenNumpad(string target)
    {
        currentTarget = target;
        if (titleText)
        {
            titleText.text = target switch
            {
                "Nozzle" => "Nozzle Temperature",
                "Bed" => "Bed Temperature",
                "Speed" => "Print Speed (%)",
                _ => "Input"
            };
        }

        currentInput = "";
        StartTyping();

        if (nozzleButtonGraphic) nozzleButtonGraphic.material = defaultMaterial;
        if (bedButtonGraphic) bedButtonGraphic.material = defaultMaterial;
        if (speedButtonGraphic) speedButtonGraphic.material = defaultMaterial;

        if (target == "Nozzle" && nozzleButtonGraphic) nozzleButtonGraphic.material = activeMaterial;
        else if (target == "Bed" && bedButtonGraphic) bedButtonGraphic.material = activeMaterial;
        else if (target == "Speed" && speedButtonGraphic) speedButtonGraphic.material = activeMaterial;

        if (feedbackText) feedbackText.text = "";
        if (numpadPanel) numpadPanel.SetActive(true);
    }

    public void OnNumberClick(string number)
    {
        if (number == "." && currentInput.Contains(".")) return;
        currentInput += number;
        UpdateInputText();
    }

    public void OnBackspace()
    {
        if (currentInput.Length > 0)
        {
            currentInput = currentInput.Substring(0, currentInput.Length - 1);
            UpdateInputText();
        }
    }

    public void OnOkClick()
    {
        StopTyping();

        if (string.IsNullOrEmpty(currentInput))
        {
            SetFeedback("กรุณาใส่ค่า");
            return;
        }

        if (!float.TryParse(currentInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var valueF))
        {
            SetFeedback("รูปแบบตัวเลขไม่ถูกต้อง");
            return;
        }

        int value = Mathf.RoundToInt(valueF);

        if (currentTarget == "Nozzle")
        {
            if (value < nozzleMin || value > nozzleMax)
            {
                SetFeedback($"Nozzle ต้องอยู่ระหว่าง {nozzleMin}..{nozzleMax} °C");
                return;
            }
            StartCoroutine(PostTempOcto(value, null));
        }
        else if (currentTarget == "Bed")
        {
            if (value < bedMin || value > bedMax)
            {
                SetFeedback($"Bed ต้องอยู่ระหว่าง {bedMin}..{bedMax} °C");
                return;
            }
            StartCoroutine(PostTempOcto(null, value));
        }
        else if (currentTarget == "Speed")
        {
            if (value < speedMin || value > speedMax)
            {
                SetFeedback($"Speed ต้องอยู่ระหว่าง {speedMin}..{speedMax}%");
                return;
            }
            StartCoroutine(PostSpeed(value));
        }
    }

    public void OnCancelClick()
    {
        StopTyping();
        if (nozzleButtonGraphic) nozzleButtonGraphic.material = defaultMaterial;
        if (bedButtonGraphic) bedButtonGraphic.material = defaultMaterial;
        if (speedButtonGraphic) speedButtonGraphic.material = defaultMaterial;
        if (feedbackText) feedbackText.text = "";
        if (numpadPanel) numpadPanel.SetActive(false);
    }

    private void StartTyping()
    {
        isTyping = true;
        if (cursorCoroutine != null) StopCoroutine(cursorCoroutine);
        cursorCoroutine = StartCoroutine(CursorBlink());
    }

    private void StopTyping()
    {
        isTyping = false;
        if (cursorCoroutine != null) StopCoroutine(cursorCoroutine);
        cursorCoroutine = null;
        UpdateInputText();
    }

    private void UpdateInputText()
    {
        if (inputText) inputText.text = currentInput + (isTyping ? "|" : "");
    }

    private IEnumerator CursorBlink()
    {
        bool showCursor = true;
        while (isTyping)
        {
            if (inputText) inputText.text = currentInput + (showCursor ? "|" : "");
            showCursor = !showCursor;
            yield return new WaitForSeconds(0.5f);
        }
    }

    // ========= HTTP =========
    private IEnumerator PostTempOcto(int? nozzle, int? bed)
    {
        if (okButton) okButton.interactable = false;

        var url = GlobalBackend.I.Url($"/printers/{PrinterId}/octoprint/temperature");
        string json = nozzle.HasValue ? $"{{\"nozzle\": {nozzle.Value}}}"
                    : bed.HasValue ? $"{{\"bed\": {bed.Value}}}" : "{}";

        using (var req = new UnityWebRequest(url, "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");

            var headers = GlobalBackend.I.BuildAuthHeaders();
            foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);

            req.timeout = requestTimeoutSec;
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            string body = req.downloadHandler != null ? req.downloadHandler.text : "";

            if (!ok)
            {
                Debug.LogError($"[NumpadManager] set temperature {req.responseCode} {req.error} :: {body}");
                SetFeedback(string.IsNullOrEmpty(body) ? "ตั้งอุณหภูมิไม่สำเร็จ" : body);
            }
            else
            {
                if (nozzle.HasValue && nozzleText) nozzleText.text = nozzle.Value + "°C";
                if (bed.HasValue && bedText) bedText.text = bed.Value + "°C";

                SetFeedback("ตั้งอุณหภูมิสำเร็จ");
                ResetHighlights();
                if (numpadPanel) numpadPanel.SetActive(false);
                StartCoroutine(RefreshTemps());
            }
        }

        if (okButton) okButton.interactable = true;
    }

    private IEnumerator RefreshTemps()
    {
        var url = GlobalBackend.I.Url($"/printers/{PrinterId}/octoprint/temps");

        using (var req = UnityWebRequest.Get(url))
        {
            var headers = GlobalBackend.I.BuildAuthHeaders();
            foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);

            req.timeout = Mathf.Max(8, requestTimeoutSec / 2);
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            if (!ok) yield break;

            TempsOut temps = null;
            try { temps = JsonUtility.FromJson<TempsOut>(req.downloadHandler.text); } catch { }

            if (temps != null)
            {
                if (temps.target != null)
                {
                    if (nozzleText) nozzleText.text = Mathf.RoundToInt(temps.target.nozzle) + "°C";
                    if (bedText) bedText.text = Mathf.RoundToInt(temps.target.bed) + "°C";
                }
                else if (temps.actual != null)
                {
                    if (nozzleText) nozzleText.text = Mathf.RoundToInt(temps.actual.nozzle) + "°C";
                    if (bedText) bedText.text = Mathf.RoundToInt(temps.actual.bed) + "°C";
                }
            }
        }
    }

    private IEnumerator PostSpeed(int percent)
    {
        if (okButton) okButton.interactable = false;

        var url = GlobalBackend.I.Url("/cmd/feedrate");
        string json = $"{{\"percent\": {Mathf.Clamp(percent, speedMin, speedMax)} }}";

        using (var req = new UnityWebRequest(url, "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");

            var headers = GlobalBackend.I.BuildAuthHeaders();
            foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);

            req.timeout = requestTimeoutSec;
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            string body = req.downloadHandler != null ? req.downloadHandler.text : "";

            if (!ok)
            {
                Debug.LogError($"[NumpadManager] set speed {req.responseCode} {req.error} :: {body}");
                SetFeedback(string.IsNullOrEmpty(body) ? "ตั้ง Speed ไม่สำเร็จ" : body);
            }
            else
            {
                SetFeedback("ตั้ง Speed สำเร็จ");
                ResetHighlights();
                if (numpadPanel) numpadPanel.SetActive(false);

                PlayerPrefs.SetInt("last_feedrate_percent", percent);
                PlayerPrefs.Save();
            }
        }

        if (okButton) okButton.interactable = true;
    }

    // --------- DTO ---------
    [Serializable] class TempDto { public float nozzle; public float bed; }
    [Serializable] class TempsOut { public TempDto actual; public TempDto target; }

    // --------- Helpers ---------
    void SetFeedback(string msg) { if (feedbackText) feedbackText.text = msg ?? ""; }

    void ResetHighlights()
    {
        if (nozzleButtonGraphic) nozzleButtonGraphic.material = defaultMaterial;
        if (bedButtonGraphic) bedButtonGraphic.material = defaultMaterial;
        if (speedButtonGraphic) speedButtonGraphic.material = defaultMaterial;
    }
}
