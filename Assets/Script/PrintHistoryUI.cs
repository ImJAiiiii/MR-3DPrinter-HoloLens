// PrintHistoryUI.cs — robust preview resolver + idempotent enqueue (+limit newest) + Scroll Buttons
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using MixedReality.Toolkit.UX;

public class PrintHistoryUI : MonoBehaviour
{
    [Header("Backend (Global)")]
    [SerializeField] string listEndpointOverride = "/history/my";
    [SerializeField] string presignEndpointOverride = "/storage/presign?object_key=";

    [Header("Auth / Load Policy")]
    [SerializeField] bool waitForAuth = true;
    [SerializeField] float authWaitTimeout = 30f;

    [Header("Filters")]
    [SerializeField] bool includeProcessing = true;
    [SerializeField] int sinceDays = 180;

    [Header("Limit")]
    [SerializeField] int maxItems = 30;

    [Header("Grid")]
    [SerializeField] Transform gridParent;
    [SerializeField] GameObject cardPrefab;

    [Header("Preview Panel")]
    [SerializeField] GameObject previewRoot;
    [SerializeField] RawImage previewImage;
    [SerializeField] Texture placeholderTex;
    [SerializeField] TMP_Text txtName, txtOwner, txtDuration, txtStatus, txtLastPrint;
    [SerializeField] TMP_Text txtLayer, txtWalls, txtInfill;

    [Header("Actions (MRTK3)")]
    [SerializeField] PressableButton btnReprint;

    [Header("Queue target")]
    [SerializeField] string printerIdOverride = "";

    [Header("Toast (optional)")]
    [SerializeField] TMP_Text toastText;
    [SerializeField] float toastSeconds = 2f;

    // --- Scroll buttons ---
    [Header("Scroll Buttons")]
    [SerializeField] ScrollRect scroll;              // ScrollRect ของ Scroll View
    [SerializeField] PressableButton btnScrollUp;
    [SerializeField] PressableButton btnScrollDown;
    [SerializeField, Range(0.05f, 1f)] float stepByViewport = 0.8f; // กดครั้งเลื่อนกี่ส่วนของ viewport
    [SerializeField] float smoothTime = 0.12f;       // เวลา lerp ต่อครั้ง
    Coroutine _scrollCo;
    bool _holding; int _holdDir;

    // ===== DTOs =====
    [Serializable] class JobTemplate { public string name, layer, walls, infill; }
    [Serializable] class JobStats { public int time_min, timeMin; public string layer, walls, infill; }
    [Serializable]
    class JobFile
    {
        public string gcode_key, object_key, key;
        public string name, display_name;
        public string preview_key, preview_url, thumb;
        public string gcodeKey, objectKey;
        public string previewKey, previewUrl;
    }
    [Serializable]
    class JobOut
    {
        public int id;
        public string status;
        public int time_min;
        public string name;
        public string display_name;
        public string displayName;
        public string employee_name, employeeName;
        public string uploaded_at, finished_at;
        public string uploadedAt, finishedAt;
        public string gcode_key, gcode_path;
        public string preview_key, preview_url;
        public string gcodeKey, gcodePath;
        public string previewKey, previewUrl;
        public JobTemplate template;
        public JobStats stats;
        public JobFile file;
    }
    [Serializable] class JobOutArray { public JobOut[] items; }
    [Serializable] class JobsData { public JobOut[] data; public JobOut[] results; }
    [Serializable] class UrlWrap { public string url; }

    [Serializable]
    class EnqueueReq
    {
        public string name;
        public string gcode_key;
        public string source = "history";
        public string thumb;          // ปล่อย null ให้ Backend เติมจาก gcode_key เอง
        public int time_min;
    }

    class Part
    {
        public string id, displayName, owner, status;
        public int timeMin;
        public string finishedAt, uploadedAt;
        public string layer, walls, infill;
        public string gcodeKey;
        public string previewKeyOrUrl;
        public bool isDirectUrl;
    }

    readonly Dictionary<string, Part> _parts = new Dictionary<string, Part>(StringComparer.OrdinalIgnoreCase);
    string _currentSelectedId = null;
    Coroutine _toastCo, _loadCo, _authWatchCo;
    string _tokenAtLastLoad = null;

    // enqueue single-flight / debounce
    bool _queueBusy = false;
    float _lastQueueAt = 0f;
    const float QUEUE_DEBOUNCE = 0.8f;

    // short-lived idempotency cache
    static readonly Dictionary<string, float> _idemCache = new Dictionary<string, float>();

    string ListEndpoint => string.IsNullOrEmpty(listEndpointOverride) ? "/history/my" : listEndpointOverride;
    string PresignEndpoint => string.IsNullOrEmpty(presignEndpointOverride)
        ? (GlobalBackend.I?.settings?.presignEndpoint ?? "/storage/presign?object_key=")
        : presignEndpointOverride;
    string PrinterId => string.IsNullOrEmpty(printerIdOverride)
        ? (GlobalBackend.I?.DefaultPrinterId ?? "prusa-core-one")
        : printerIdOverride;

    void AddAuth(UnityWebRequest req)
    {
        if (GlobalBackend.I == null) return;
        foreach (var kv in GlobalBackend.I.BuildAuthHeaders())
            req.SetRequestHeader(kv.Key, kv.Value);
    }

    void OnEnable()
    {
        if (btnReprint) btnReprint.OnClicked.AddListener(OnReprintClicked);
        if (btnScrollUp) btnScrollUp.OnClicked.AddListener(OnScrollUp);
        if (btnScrollDown) btnScrollDown.OnClicked.AddListener(OnScrollDown);
        _authWatchCo = StartCoroutine(WatchAuthAndAutoLoad());
    }

    void OnDisable()
    {
        if (btnReprint) btnReprint.OnClicked.RemoveListener(OnReprintClicked);
        if (btnScrollUp) btnScrollUp.OnClicked.RemoveListener(OnScrollUp);
        if (btnScrollDown) btnScrollDown.OnClicked.RemoveListener(OnScrollDown);
        if (_authWatchCo != null) StopCoroutine(_authWatchCo);
    }

    void Start()
    {
        if (previewRoot) previewRoot.SetActive(false);
    }

    IEnumerator WatchAuthAndAutoLoad()
    {
        while (GlobalBackend.I == null) yield return null;
        float t = 0f;
        if (waitForAuth)
        {
            while (string.IsNullOrEmpty(GlobalBackend.I.settings?.token) && t < authWaitTimeout)
            { t += Time.unscaledDeltaTime; yield return null; }
        }

        if (!string.IsNullOrEmpty(GlobalBackend.I.settings?.token))
        { _tokenAtLastLoad = GlobalBackend.I.settings.token; ReloadNow(); }

        for (; ; )
        {
            var cur = GlobalBackend.I.settings?.token;
            if (!string.Equals(cur, _tokenAtLastLoad, StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(cur)) { _tokenAtLastLoad = cur; ReloadNow(); }
            }
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }

    public void ReloadNow()
    {
        if (string.IsNullOrEmpty(GlobalBackend.I?.settings?.token))
        { Debug.LogWarning("[History] ReloadNow skipped: token empty"); return; }
        if (_loadCo != null) StopCoroutine(_loadCo);
        _loadCo = StartCoroutine(LoadJobs());
    }

    IEnumerator LoadJobs()
    {
        string url = GlobalBackend.I.Url(ListEndpoint);
        foreach (Transform c in gridParent) Destroy(c.gameObject);
        _parts.Clear(); _currentSelectedId = null; ClearPreview();

        var qs = new List<string>();
        if (includeProcessing) qs.Add("include_processing=true");
        if (sinceDays > 0) qs.Add("since=" + UnityWebRequest.EscapeURL(DateTime.UtcNow.AddDays(-sinceDays).ToString("o")));
        if (maxItems > 0) qs.Add("limit=" + maxItems);
        if (qs.Count > 0) url += (url.Contains("?") ? "&" : "?") + string.Join("&", qs);

        using var req = UnityWebRequest.Get(url);
        AddAuth(req);
        req.timeout = 20;
        yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
        bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
        bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
        if (!ok)
        { Debug.LogError($"[History] FAIL [{req.responseCode}] {req.error} :: {req.downloadHandler?.text}"); yield break; }

        string txt = req.downloadHandler.text ?? "";
        JobOut[] jobs = ParseJobs(txt);
        if (jobs == null || jobs.Length == 0) { Debug.LogWarning("[History] no jobs"); yield break; }

        jobs = LimitAndSortNewest(jobs, maxItems);

        foreach (var j in jobs)
        {
            var p = MapJobToPart(j);
            _parts[p.id] = p;

            var go = Instantiate(cardPrefab, gridParent);
            var card = go.GetComponent<HistoryCard>() ?? go.AddComponent<HistoryCard>();
            go.name = p.id;

            var dur = p.timeMin > 0 ? FormatDuration(p.timeMin) : "";
            var last = FormatLastPrint(!string.IsNullOrEmpty(p.finishedAt) ? p.finishedAt : p.uploadedAt);
            card.Bind(p.id, p.displayName, p.owner, ToTitle(p.status), dur, last, p.previewKeyOrUrl, this);

            if (placeholderTex) card.SetThumbnail(placeholderTex);

            if (!string.IsNullOrEmpty(p.previewKeyOrUrl))
                StartCoroutine(LoadPreviewMaybeSigned(p.previewKeyOrUrl, p.isDirectUrl, tex => card.SetThumbnail(tex)));
        }

        foreach (var kv in _parts) { SelectPartById(kv.Key, null); break; }
    }

    JobOut[] ParseJobs(string txt)
    {
        try { var w = JsonUtility.FromJson<JobOutArray>(txt); if (w?.items?.Length > 0) return w.items; } catch { }
        try { var w = JsonUtility.FromJson<JobsData>(txt); if (w?.data?.Length > 0) return w.data; if (w?.results?.Length > 0) return w.results; } catch { }
        try { return JsonHelper.FromJson<JobOut>(txt); } catch { }
        return Array.Empty<JobOut>();
    }

    // ===== Mapping / helpers =====
    static bool IsImageKey(string key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        key = key.ToLowerInvariant();
        return key.EndsWith(".png") || key.EndsWith(".jpg") || key.EndsWith(".jpeg") || key.EndsWith(".webp");
    }

    static string FolderNameFromKey(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        key = key.TrimStart('/');
        int slash = key.LastIndexOf('/');
        if (slash <= 0) return null;
        string dir = key.Substring(0, slash);
        int slash2 = dir.LastIndexOf('/');
        if (slash2 < 0) return null;
        return dir.Substring(slash2 + 1);
    }

    static string DeriveGcodeFromPreview(string previewOrThumb, string nameFallback)
    {
        if (string.IsNullOrEmpty(previewOrThumb)) return null;
        string t = previewOrThumb.Trim();
        int q = t.IndexOf('?'); if (q >= 0) t = t.Substring(0, q);
        t = t.TrimStart('/');

        if (t.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            try { var uri = new Uri(t); t = uri.AbsolutePath.TrimStart('/'); }
            catch { }
        }

        string baseNoExt = t
            .Replace(".preview.png", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".preview.jpg", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".preview.jpeg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_preview.png", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_preview.jpg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_preview.jpeg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_thumb.png", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_thumb.jpg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_thumb.jpeg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_oriented.preview.png", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_oriented.preview.jpg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_oriented.preview.jpeg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_oriented_preview.png", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_oriented_preview.jpg", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_oriented_preview.jpeg", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".png", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".jpg", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".jpeg", "", StringComparison.OrdinalIgnoreCase);

        string variantA = baseNoExt.Replace('+', ' ');
        string variantB = baseNoExt.Replace(' ', '+');

        string[] stems = new[]
        {
            variantA, variantB,
            variantA.EndsWith("_oriented", StringComparison.OrdinalIgnoreCase) ? variantA : (variantA + "_oriented"),
            variantB.EndsWith("_oriented", StringComparison.OrdinalIgnoreCase) ? variantB : (variantB + "_oriented")
        };

        foreach (var s in stems)
        {
            string g = s + ".gcode";
            if (g.StartsWith("catalog/", StringComparison.OrdinalIgnoreCase) ||
                g.StartsWith("storage/", StringComparison.OrdinalIgnoreCase) ||
                g.StartsWith("staging/", StringComparison.OrdinalIgnoreCase))
                return g;
        }

        if (!string.IsNullOrEmpty(nameFallback))
            return $"catalog/Hontech/{nameFallback}.gcode";

        return null;
    }

    static IEnumerable<string> BuildPreviewCandidates(string maybeGcodeKey)
    {
        if (string.IsNullOrEmpty(maybeGcodeKey)) yield break;

        string key = maybeGcodeKey.TrimStart('/');
        int slash = key.LastIndexOf('/');
        string dir = (slash >= 0) ? key.Substring(0, slash) : "";
        string fname = (slash >= 0) ? key.Substring(slash + 1) : key;

        string root = fname;
        int dot = root.LastIndexOf('.');
        if (dot >= 0) root = root.Substring(0, dot);

        string r0 = root;
        string r1 = root.Replace("_oriented", "");
        string r2 = r1 + "_oriented";

        string[] bases = new[] { r0, r1, r2 };
        string[] exts = new[] { "png", "jpg", "jpeg" };
        string[] pats = new[]
        {
            "{b}.preview.{e}",
            "{b}_preview.{e}",
            "{b}_thumb.{e}",
            "{b}_oriented.preview.{e}",
            "{b}_oriented_preview.{e}",
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bases)
            foreach (var e in exts)
                foreach (var p in pats)
                {
                    string rel = p.Replace("{b}", b).Replace("{e}", e);
                    string full = string.IsNullOrEmpty(dir) ? rel : $"{dir}/{rel}";
                    if (seen.Add(full)) yield return full;
                }
    }

    static IEnumerable<string> BuildNameOnlyPreviewCandidates(string partName)
    {
        if (string.IsNullOrEmpty(partName)) yield break;

        string root0 = partName;
        string root1 = partName.Replace("_oriented", "");
        string root2 = root1 + "_oriented";

        string[] brands = new[] { "Hontech", "Delta" };
        string[] exts = new[] { "png", "jpg", "jpeg" };
        string[] pats = new[]
        {
            "{b}.preview.{e}",
            "{b}_preview.{e}",
            "{b}_oriented_preview.{e}",
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var brand in brands)
        {
            string dir = $"catalog/{brand}/{partName}";
            foreach (var b in new[] { root0, root1, root2 })
                foreach (var e in exts)
                    foreach (var p in pats)
                    {
                        string rel = p.Replace("{b}", b).Replace("{e}", e);
                        string full = $"{dir}/{rel}";
                        if (seen.Add(full)) yield return full;
                    }
        }
    }

    Part MapJobToPart(JobOut j)
    {
        int timeMin = j.time_min;
        if (timeMin <= 0 && j.stats != null)
            timeMin = Mathf.Max(j.stats.time_min, j.stats.timeMin);

        string gk = TryFirstNotEmpty(
            j.gcode_key, j.gcode_path, j.gcodeKey, j.gcodePath,
            j?.file?.gcode_key, j?.file?.object_key, j?.file?.key,
            j?.file?.gcodeKey, j?.file?.objectKey
        );

        string previewLike = TryFirstNotEmpty(
            j.preview_key, j.previewKey,
            j?.file?.preview_key, j?.file?.previewKey,
            j?.file?.thumb,
            j.preview_url, j.previewUrl,
            j?.file?.preview_url, j?.file?.previewUrl
        );
        if (string.IsNullOrEmpty(gk) && !string.IsNullOrEmpty(previewLike))
            gk = DeriveGcodeFromPreview(previewLike, j.name);

        if (!string.IsNullOrEmpty(gk))
        {
            gk = gk.Replace("catalog/HONTECH/", "catalog/Hontech/");
            gk = gk.Replace("catalog/DELTA/", "catalog/Delta/");
        }

        if (!string.IsNullOrEmpty(gk) && !gk.Contains("/"))
            gk = $"catalog/Hontech/{gk}";

        string name = TryFirstNotEmpty(
            j.display_name, j.displayName, j.name,
            j?.file?.display_name, j?.file?.name
        );
        if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(gk))
            name = FolderNameFromKey(gk) ?? name;
        if (string.IsNullOrEmpty(name)) name = j.id.ToString();

        string directUrl = TryFirstNotEmpty(
            j.preview_url, j.previewUrl,
            j?.file?.preview_url, j?.file?.previewUrl
        );
        string imageKey = TryFirstNotEmpty(
            j.preview_key, j.previewKey,
            j?.file?.preview_key, j?.file?.previewKey,
            j?.file?.thumb
        );

        string previewKeyOrUrl =
            !string.IsNullOrEmpty(directUrl) ? directUrl :
            !string.IsNullOrEmpty(imageKey) ? imageKey :
            (!string.IsNullOrEmpty(gk) ? gk : $"NAME:{name}");

        string emp = TryFirstNotEmpty(j.employee_name, j.employeeName);
        string up = TryFirstNotEmpty(j.uploaded_at, j.uploadedAt);
        string fin = TryFirstNotEmpty(j.finished_at, j.finishedAt);

        return new Part
        {
            id = j.id.ToString(),
            displayName = name,
            owner = string.IsNullOrEmpty(emp) ? "-" : emp,
            status = j.status ?? "completed",
            timeMin = timeMin,
            finishedAt = fin,
            uploadedAt = up,
            layer = TryFirstNotEmpty(j?.template?.layer, j?.stats?.layer),
            walls = TryFirstNotEmpty(j?.template?.walls, j?.stats?.walls),
            infill = TryFirstNotEmpty(j?.template?.infill, j?.stats?.infill),
            gcodeKey = gk,
            previewKeyOrUrl = previewKeyOrUrl,
            isDirectUrl = !string.IsNullOrEmpty(directUrl)
        };
    }

    public void SelectPartById(string id, string previewKeyOrUrl)
    {
        _currentSelectedId = id;

        foreach (var c in gridParent.GetComponentsInChildren<HistoryCard>(true))
            c.SetSelected(c.name == id);

        if (!_parts.TryGetValue(id, out var p))
        {
            if (previewRoot) previewRoot.SetActive(false);
            if (previewImage) previewImage.texture = placeholderTex;
            return;
        }

        if (previewRoot && !previewRoot.activeSelf) previewRoot.SetActive(true);

        if (txtName) txtName.text = p.displayName;
        if (txtOwner) txtOwner.text = p.owner;
        if (txtStatus) txtStatus.text = ToTitle(p.status);
        if (txtDuration) txtDuration.text = p.timeMin > 0 ? FormatDuration(p.timeMin) : "";
        if (txtLastPrint) txtLastPrint.text = FormatLastPrint(p.finishedAt ?? p.uploadedAt);
        if (txtLayer) txtLayer.text = string.IsNullOrEmpty(p.layer) ? "" : $"{p.layer} layer";
        if (txtWalls) txtWalls.text = string.IsNullOrEmpty(p.walls) ? "" : $"{p.walls} walls";
        if (txtInfill) txtInfill.text = string.IsNullOrEmpty(p.infill) ? "" : $"{p.infill} infill";

        if (previewImage) previewImage.texture = placeholderTex;

        string keyOrUrl = string.IsNullOrEmpty(previewKeyOrUrl) ? p.previewKeyOrUrl : previewKeyOrUrl;
        bool isUrl = p.isDirectUrl || (!string.IsNullOrEmpty(keyOrUrl) && keyOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(keyOrUrl))
        {
            StartCoroutine(LoadPreviewMaybeSigned(keyOrUrl, isUrl, tex =>
            {
                if (previewImage && tex) previewImage.texture = tex;
            }));
        }
    }

    void OnReprintClicked()
    {
        if (string.IsNullOrEmpty(_currentSelectedId) || !_parts.TryGetValue(_currentSelectedId, out var p))
        { ShowToast("กรุณาเลือกงานก่อน"); return; }

        if (_queueBusy || (Time.unscaledTime - _lastQueueAt) < QUEUE_DEBOUNCE) return;
        _queueBusy = true; _lastQueueAt = Time.unscaledTime;
        if (btnReprint) btnReprint.enabled = false;

        StartCoroutine(QueuePrintWithUnlock(p));
    }

    IEnumerator QueuePrintWithUnlock(Part p)
    {
        yield return StartCoroutine(QueuePrint(p));
        yield return new WaitForSecondsRealtime(0.3f);
        _queueBusy = false;
        if (btnReprint) btnReprint.enabled = true;
    }

    IEnumerator QueuePrint(Part p)
    {
        if (p == null || string.IsNullOrEmpty(p.gcodeKey))
        { ShowToast("ข้อมูลไม่ครบ (name/gcode_key)"); yield break; }

        string src = p.gcodeKey.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase) ? "upload"
                   : p.gcodeKey.StartsWith("history/", StringComparison.OrdinalIgnoreCase) ? "history"
                   : "storage";

        var payload = new EnqueueReq
        {
            name = p.displayName,
            gcode_key = p.gcodeKey,
            source = src,
            thumb = null,              // ✅ ให้ Backend สร้าง thumb เองจาก gcode_key → Queue/History มี preview ตรงกัน
            time_min = p.timeMin
        };
        string json = JsonUtility.ToJson(payload);

        string pid = PrinterId;
        string url = GlobalBackend.I.Url($"/printers/{pid}/queue");

        string idem = $"reprint:{pid}:{p.gcodeKey}";
        float now = Time.realtimeSinceStartup;
        var toDel = new List<string>();
        foreach (var kv in _idemCache) if (kv.Value < now) toDel.Add(kv.Key);
        foreach (var k in toDel) _idemCache.Remove(k);
        if (_idemCache.ContainsKey(idem)) { ShowToast("กำลังเข้าคิว…"); yield break; }

        using var req = new UnityWebRequest(url, "POST");
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        req.SetRequestHeader("Idempotency-Key", idem);
        AddAuth(req);

        _idemCache[idem] = now + 10f;
        req.timeout = 20;
        yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
        bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 300);
#else
        bool ok = (!req.isHttpError && !req.isNetworkError && req.responseCode < 300);
#endif
        if (ok) ShowToast($"Queued: {p.displayName}");
        else
        {
            Debug.LogError($"[History] QueuePrint failed [{req.responseCode}]: {req.error} :: {req.downloadHandler?.text}");
            ShowToast("คิวพิมพ์ไม่สำเร็จ");
            _idemCache.Remove(idem); // allow retry
        }
    }

    IEnumerator LoadPreviewMaybeSigned(string keyOrUrl, bool isDirectUrl, Action<Texture2D> onDone)
    {
        if (string.IsNullOrEmpty(keyOrUrl)) yield break;

        if (isDirectUrl || keyOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            using var t0 = UnityWebRequestTexture.GetTexture(keyOrUrl);
            t0.timeout = 30;
            yield return t0.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            if (t0.result == UnityWebRequest.Result.Success)
#else
            if (!t0.isHttpError && !t0.isNetworkError)
#endif
                onDone?.Invoke(DownloadHandlerTexture.GetContent(t0));
            yield break;
        }

        if (IsImageKey(keyOrUrl))
        {
            bool ok = false; Texture2D tex = null;
            yield return StartCoroutine(PresignThenLoad(keyOrUrl, (success, t) => { ok = success; tex = t; }));
            if (ok && tex) onDone?.Invoke(tex);
            yield break;
        }

        foreach (var cand in BuildPreviewCandidates(keyOrUrl))
        {
            bool ok = false; Texture2D tex = null;
            yield return StartCoroutine(PresignThenLoad(cand, (success, t) => { ok = success; tex = t; }));
            if (ok && tex) { onDone?.Invoke(tex); yield break; }
        }
    }

    IEnumerator PresignThenLoad(string objectKey, Action<bool, Texture2D> done)
    {
        if (string.IsNullOrEmpty(objectKey)) { done(false, null); yield break; }
        string key = objectKey.TrimStart('/');

        // 1) ลองผ่าน proxy ของ Backend ก่อน (HoloLens เข้าได้แน่)
        string rawUrl = GlobalBackend.I.Url("/api/files/raw?object_key=" + UnityWebRequest.EscapeURL(key));
        using (var t1 = UnityWebRequestTexture.GetTexture(rawUrl))
        {
            AddAuth(t1);
            t1.timeout = 20;
            yield return t1.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            if (t1.result == UnityWebRequest.Result.Success && t1.responseCode < 400)
#else
            if (!t1.isHttpError && !t1.isNetworkError)
#endif
            {
                done(true, DownloadHandlerTexture.GetContent(t1));
                yield break;
            }
        }

        // 2) fallback: presign แล้วค่อยโหลดตรง
        string presignPath = string.IsNullOrEmpty(presignEndpointOverride)
            ? (GlobalBackend.I?.settings?.presignEndpoint ?? "/api/storage/presign?object_key=")
            : presignEndpointOverride;

        string api = GlobalBackend.I.Url(presignPath + UnityWebRequest.EscapeURL(key));
        using (var pre = UnityWebRequest.Get(api))
        {
            AddAuth(pre);
            pre.timeout = 15;
            yield return pre.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            bool okPre = (pre.result == UnityWebRequest.Result.Success && pre.responseCode < 400);
#else
            bool okPre = (!pre.isHttpError && !pre.isNetworkError);
#endif
            if (!okPre) { done(false, null); yield break; }

            string body = pre.downloadHandler.text?.Trim();
            string finalUrl = null;
            try { finalUrl = JsonUtility.FromJson<UrlWrap>(body)?.url; } catch { }
            if (string.IsNullOrEmpty(finalUrl)) finalUrl = body?.Trim('"');
            if (string.IsNullOrEmpty(finalUrl)) { done(false, null); yield break; }

            using (var t2 = UnityWebRequestTexture.GetTexture(finalUrl))
            {
                t2.timeout = 20;
                yield return t2.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
                bool ok2 = (t2.result == UnityWebRequest.Result.Success && t2.responseCode < 400);
#else
                bool ok2 = (!t2.isHttpError && !t2.isNetworkError);
#endif
                if (ok2) done(true, DownloadHandlerTexture.GetContent(t2));
                else done(false, null);
            }
        }
    }

    // ===== Utils =====
    static string TryFirstNotEmpty(params string[] fs)
    {
        foreach (var f in fs) if (!string.IsNullOrEmpty(f)) return f;
        return null;
    }
    static string ToTitle(string s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);
    static string FormatDuration(int m) { int h = m / 60; m %= 60; return (h > 0 ? $"{h}h " : "") + (m > 0 ? $"{m}m" : "0m"); }
    static string FormatLastPrint(string t)
    {
        if (DateTime.TryParse(t, out var dt)) return $"Last print ({dt:dd/MM/yyyy HH:mm})";
        return t ?? "";
    }

    JobOut[] LimitAndSortNewest(JobOut[] src, int max)
    {
        if (src == null || src.Length == 0) return Array.Empty<JobOut>();

        DateTime ParseOrMin(string s)
        {
            if (!string.IsNullOrEmpty(s) && DateTime.TryParse(s, out var dt)) return dt;
            return DateTime.MinValue;
        }
        DateTime BestTime(JobOut j)
        {
            var fin = ParseOrMin(j.finished_at ?? j.finishedAt);
            if (fin != DateTime.MinValue) return fin;
            return ParseOrMin(j.uploaded_at ?? j.uploadedAt);
        }

        Array.Sort(src, (a, b) => BestTime(b).CompareTo(BestTime(a))); // desc
        if (max > 0 && src.Length > max)
        {
            var cut = new JobOut[max];
            Array.Copy(src, cut, max);
            return cut;
        }
        return src;
    }

    void ClearPreview()
    {
        if (previewRoot) previewRoot.SetActive(false);
        if (previewImage) previewImage.texture = placeholderTex;
        if (txtName) txtName.text = "-";
        if (txtOwner) txtOwner.text = "-";
        if (txtDuration) txtDuration.text = "";
        if (txtLayer) txtLayer.text = "";
        if (txtWalls) txtWalls.text = "";
        if (txtInfill) txtInfill.text = "";
        if (txtStatus) txtStatus.text = "";
        if (txtLastPrint) txtLastPrint.text = "";
    }

    void ShowToast(string msg)
    {
        if (!toastText) return;
        if (_toastCo != null) StopCoroutine(_toastCo);
        _toastCo = StartCoroutine(ToastRoutine(msg));
    }
    IEnumerator ToastRoutine(string msg)
    {
        toastText.text = msg; toastText.alpha = 1f;
        yield return new WaitForSecondsRealtime(toastSeconds);
        toastText.alpha = 0f;
    }

    // ===== Scroll Button logic =====
    void OnScrollUp() => Nudge(+1);
    void OnScrollDown() => Nudge(-1);

    void Nudge(int dir)
    {
        if (!scroll || !scroll.content || !scroll.viewport) return;

        float vh = ((RectTransform)scroll.viewport).rect.height;
        float ch = scroll.content.rect.height;
        if (ch <= vh + 1f) return; // ไม่มีอะไรให้เลื่อน

        float normStep = Mathf.Clamp01((vh * stepByViewport) / Mathf.Max(1f, ch - vh));
        // normalizedPosition.y = 1 (บนสุด) → 0 (ล่างสุด)
        float target = Mathf.Clamp01(scroll.normalizedPosition.y + (dir > 0 ? +normStep : -normStep));
        SmoothTo(target);
    }

    void SmoothTo(float targetY)
    {
        if (_scrollCo != null) StopCoroutine(_scrollCo);
        _scrollCo = StartCoroutine(SmoothScrollY(targetY));
    }

    IEnumerator SmoothScrollY(float targetY)
    {
        float t = 0f;
        float start = scroll.normalizedPosition.y;
        while (t < smoothTime)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / smoothTime);
            scroll.normalizedPosition = new Vector2(0f, Mathf.Lerp(start, targetY, k));
            yield return null;
        }
        scroll.normalizedPosition = new Vector2(0f, targetY);
    }

    void StartHold(int dir)
    {
        _holding = true; _holdDir = dir;
        StartCoroutine(HoldCo());
    }
    void StopHold() { _holding = false; }
    IEnumerator HoldCo()
    {
        while (_holding)
        {
            Nudge(_holdDir);
            yield return new WaitForSecondsRealtime(0.08f); // ความเร็วตอนกดค้าง
        }
    }

    // ===== Json helper =====
    static class JsonHelper
    {
        [Serializable] private class Wrapper<T> { public T[] array; }
        public static T[] FromJson<T>(string json)
        {
            if (string.IsNullOrEmpty(json)) return Array.Empty<T>();
            string wrapped = "{\"array\":" + json + "}";
            return JsonUtility.FromJson<Wrapper<T>>(wrapped)?.array ?? Array.Empty<T>();
        }
    }
}
