using System;
using System.Collections;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using MixedReality.Toolkit.UX;

public class BackendHUD : MonoBehaviour
{
    [Header("Mode")]
    public bool autoPoll = true;

    [Header("Backend (autoPoll)")]
    [SerializeField] QueueClient client;
    [SerializeField] string printerId = "prusa-core-one";
    [Range(1f, 30f)] public float refreshSeconds = 3f;
    [SerializeField] int requestTimeoutSec = 10;

    [Header("UI - Temps (Actual/Target)")]
    [SerializeField] TMP_Text nozzleActualText;
    [SerializeField] TMP_Text nozzleTargetText;
    [SerializeField] TMP_Text bedActualText;
    [SerializeField] TMP_Text bedTargetText;

    [Header("UI - Others")]
    [SerializeField] TMP_Text fileNameText;
    [SerializeField] TMP_Text remainingText;
    [SerializeField] TMP_Text materialText;

    [Header("Speed (move here)")]
    public TMP_Text speedText;
    public PressableButton speedButton;
    public NumpadManager numpadManager;
    public int minPercent = 10;
    public int maxPercent = 200;
    private const string SPEED_PREFS_KEY = "last_feedrate_percent";
    private int currentSpeedPercent = 100;

    Coroutine _loop;

    [Serializable]
    public struct HUDData
    {
        public float? nozzleActualC;
        public float? nozzleTargetC;
        public float? bedActualC;
        public float? bedTargetC;
        public int? speedPercent;
        public string material;
        public TimeSpan? remaining;
        public string fileName;
    }

    public void SetHUD(HUDData d)
    {
        if (nozzleActualText) nozzleActualText.text = d.nozzleActualC.HasValue ? $"{Mathf.RoundToInt((float)d.nozzleActualC)}°C" : "-";
        if (nozzleTargetText) nozzleTargetText.text = d.nozzleTargetC.HasValue ? $"{Mathf.RoundToInt((float)d.nozzleTargetC)}°C" : "-";
        if (bedActualText) bedActualText.text = d.bedActualC.HasValue ? $"{Mathf.RoundToInt((float)d.bedActualC)}°C" : "-";
        if (bedTargetText) bedTargetText.text = d.bedTargetC.HasValue ? $"{Mathf.RoundToInt((float)d.bedTargetC)}°C" : "-";

        if (d.speedPercent.HasValue)
            currentSpeedPercent = Mathf.Clamp(d.speedPercent.Value, minPercent, maxPercent);
        UpdateSpeedText();

        if (materialText) materialText.text = string.IsNullOrWhiteSpace(d.material) ? "-" : d.material.Trim();
        if (fileNameText) fileNameText.text = string.IsNullOrWhiteSpace(d.fileName) ? "-" : d.fileName.Trim();
        if (remainingText) remainingText.text = d.remaining.HasValue ? FormatRemaining(d.remaining.Value) : "-";
    }

    void Awake()
    {
        if (!client) client = FindObjectOfType<QueueClient>();
    }

    void OnEnable()
    {
        if (PlayerPrefs.HasKey(SPEED_PREFS_KEY))
            currentSpeedPercent = Mathf.Clamp(PlayerPrefs.GetInt(SPEED_PREFS_KEY, 100), minPercent, maxPercent);
        UpdateSpeedText();

        if (autoPoll)
            _loop = StartCoroutine(PollLoop());

        if (speedButton) speedButton.OnClicked.AddListener(OnSpeedClick);
    }

    void OnDisable()
    {
        if (_loop != null) StopCoroutine(_loop);
        _loop = null;

        if (speedButton) speedButton.OnClicked.RemoveListener(OnSpeedClick);
    }

    IEnumerator PollLoop()
    {
        var wait = new WaitForSeconds(refreshSeconds);
        while (true)
        {
            yield return RefreshOnceFromBackend();
            yield return wait;
        }
    }

    public IEnumerator RefreshOnceFromBackend()
    {
        // 1) Temps (public)
        PrinterTemps temps = null; string tErr = null;
        yield return GetTempsPublic(printerId, d => temps = d, e => tErr = e);
        if (!string.IsNullOrEmpty(tErr))
            Debug.LogWarning("[BackendHUD] temps error: " + tErr);

        // 2) Job info
        OctoJobPayload job = null; string jErr = null;
        yield return GetOctoJob(printerId, d => job = d, e => jErr = e);
        if (!string.IsNullOrEmpty(jErr))
            Debug.LogWarning("[BackendHUD] job error: " + jErr);

        // ---- fallback temps จาก job.mapped ----
        float? nozzleAct = temps?.nozzle?.actual;
        float? nozzleTgt = temps?.nozzle?.target;
        float? bedAct = temps?.bed?.actual;
        float? bedTgt = temps?.bed?.target;

        if (!nozzleAct.HasValue && job?.mapped != null) nozzleAct = job.mapped.temp_nozzle;
        if (!bedAct.HasValue && job?.mapped != null) bedAct = job.mapped.temp_bed;

        // ---- หา filename ----
        string fn =
            job?.octoprint?.job?.file?.name ??
            job?.octoprint?.job?.file?.display ??
            job?.octoprint?.job?.file?.path;

        if (!string.IsNullOrWhiteSpace(fn) && fn.Contains("/"))
        {
            try { fn = System.IO.Path.GetFileName(fn); } catch { }
        }

        var data = new HUDData
        {
            nozzleActualC = nozzleAct,
            nozzleTargetC = nozzleTgt,
            bedActualC = bedAct,
            bedTargetC = bedTgt,
            material = GuessMaterial(fn),
            remaining = ToTimeSpan(job?.octoprint?.progress?.printTimeLeft),
            fileName = fn
        };
        SetHUD(data);
    }

    // ===== Speed =====
    public void OnSpeedClick()
    {
        if (!numpadManager)
        {
            Debug.LogError("[BackendHUD] numpadManager is NULL");
            return;
        }
        numpadManager.OpenNumpad("Speed");
        Invoke(nameof(RefreshSpeedFromPrefs), 0.25f);
    }

    private void RefreshSpeedFromPrefs()
    {
        if (PlayerPrefs.HasKey(SPEED_PREFS_KEY))
        {
            currentSpeedPercent = Mathf.Clamp(PlayerPrefs.GetInt(SPEED_PREFS_KEY, 100), minPercent, maxPercent);
            UpdateSpeedText();
        }
    }

    private void UpdateSpeedText()
    {
        if (speedText) speedText.text = $"{currentSpeedPercent}%";
    }

    // ===== Utils =====
    string FormatRemaining(TimeSpan ts)
    {
        if (ts.TotalHours >= 1.0) return $"{(int)ts.TotalHours}h {ts.Minutes}m left";
        if (ts.TotalMinutes >= 1.0) return $"{(int)Math.Max(1, Math.Round(ts.TotalMinutes))} min left";
        return "<1 min left";
    }

    TimeSpan? ToTimeSpan(int? seconds)
    {
        if (seconds.HasValue && seconds.Value > 0)
            return TimeSpan.FromSeconds(seconds.Value);
        return null;
    }

    string GuessMaterial(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return "-";
        var m = Regex.Match(fileName, @"\b(PLA|ABS|PETG|TPU|ASA|NYLON|PA|PC|PBT|HIPS)\b", RegexOptions.IgnoreCase);
        return m.Success ? m.Value.ToUpperInvariant() : "-";
    }

    // ✅ ใช้ GlobalBackend / QueueClient / fallback localhost
    string GetBase()
    {
        try
        {
            var gb = GlobalBackend.I;
            if (gb != null)
            {
                var baseFromGlobal = gb.Url("");
                if (!string.IsNullOrEmpty(baseFromGlobal))
                    return baseFromGlobal.TrimEnd('/');
            }
        }
        catch { }

        if (client)
        {
            var baseField = typeof(QueueClient).GetField("backendBase",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            string baseUrl = (string)baseField?.GetValue(client);
            if (!string.IsNullOrEmpty(baseUrl))
                return baseUrl.TrimEnd('/');
        }

        return "http://127.0.0.1:8001";
    }

    // ===== DTOs / Requests =====
    [Serializable] public class TempPair { public float actual; public float target; }
    [Serializable] public class PrinterTemps { public bool ok; public TempPair nozzle; public TempPair bed; }

    IEnumerator GetTempsPublic(string pid, Action<PrinterTemps> onOk, Action<string> onErr)
    {
        string url = $"{GetBase()}/printers/public/{pid}/octoprint/temps";
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = requestTimeoutSec;
            yield return req.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            if (ok)
            {
                try { onOk?.Invoke(JsonUtility.FromJson<PrinterTemps>(req.downloadHandler.text)); }
                catch (Exception ex) { onErr?.Invoke("Parse temps failed: " + ex.Message); }
            }
            else onErr?.Invoke($"[{req.responseCode}] {req.error}");
        }
    }

    [Serializable]
    public class OctoJobPayload
    {
        public bool ok;
        public OctoJob octoprint;
        public object temps;
        public Mapped mapped;
    }
    [Serializable] public class OctoJob { public JobInfo job; public Progress progress; public string state; }
    [Serializable]
    public class JobInfo { public JobFile file; public float estimatedPrintTime; }
    [Serializable]
    public class JobFile
    {
        public string name;
        public string display; // 👈 Added
        public string path;
        public string origin;
        public long size;
        public string date;
    }
    [Serializable] public class Progress { public float completion; public int printTime; public int printTimeLeft; }
    [Serializable]
    public class Mapped
    {
        public string printer_id; public string display_name; public bool is_online;
        public string state; public string status_text; public float progress;
        public float temp_nozzle; public float temp_bed; public string updated_at;
    }

    IEnumerator GetOctoJob(string pid, Action<OctoJobPayload> onOk, Action<string> onErr)
    {
        string url = $"{GetBase()}/printers/{pid}/octoprint/job?force=true";
        using (var req = UnityWebRequest.Get(url))
        {
            // ✅ Auth header
            var gb = GlobalBackend.I;
            if (gb != null)
            {
                var headers = gb.BuildAuthHeaders();
                foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);
            }

            req.timeout = requestTimeoutSec;
            yield return req.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            if (ok)
            {
                try { onOk?.Invoke(JsonUtility.FromJson<OctoJobPayload>(req.downloadHandler.text)); }
                catch (Exception ex) { onErr?.Invoke("Parse job failed: " + ex.Message); }
            }
            else onErr?.Invoke($"[{req.responseCode}] {req.error}");
        }
    }
}
