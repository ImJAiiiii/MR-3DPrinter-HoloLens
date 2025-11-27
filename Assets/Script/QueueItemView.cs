using MixedReality.Toolkit.UX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class QueueItemView : MonoBehaviour
{
    [Header("UI")]
    public TMP_Text queueNoText;
    public TMP_Text nameText;
    public TMP_Text statusText;
    public TMP_Text userNameText;
    public TMP_Text etaText;
    public RawImage previewImage;
    public Texture2D placeholder;

    [Header("Actions")]
    public PressableButton cancelButton;

    [Header("Backend / Presign")]
    [Tooltip("ปล่อยว่างเพื่ออ่านจาก PlayerPrefs(\"backend.base\")")]
    public string backendBaseOverride = "";
    [Tooltip("endpoint สำหรับ presign object_key -> url")]
    public string presignEndpoint = "/api/storage/presign?object_key=";
    public bool usePresignForRelative = true;

    // ===== Public callbacks =====
    public Action<int, QueueItemView> OnCancel;

    // ===== Internals =====
    QueueClient.PrintJobOut _job;
    Coroutine _loadCo;
    string _currentThumbSpec;      // สิ่งที่ใช้หา preview รอบล่าสุด (key หรือ url)

    [Serializable] private class UrlWrap { public string url; }

    // 👉 cache รูปทั้งหมด ลดการโหลดซ้ำ
    static readonly Dictionary<string, Texture2D> _thumbCache =
        new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

    string BackendBase => string.IsNullOrWhiteSpace(backendBaseOverride)
        ? PlayerPrefs.GetString("backend.base", "http://127.0.0.1:8001").TrimEnd('/')
        : backendBaseOverride.TrimEnd('/');

    string Token => LoginUI.TokenGlobal;

    void Awake()
    {
        if (cancelButton) cancelButton.OnClicked.AddListener(OnCancelClicked);
    }

    void OnDestroy()
    {
        if (cancelButton) cancelButton.OnClicked.RemoveListener(OnCancelClicked);
    }

    void OnDisable()
    {
        if (_loadCo != null) { StopCoroutine(_loadCo); _loadCo = null; }
    }

    // ========================= Bind =========================
    public void Bind(QueueClient.PrintJobOut job, int queueNumber, string forcedStatus = null)
    {
        _job = job ?? new QueueClient.PrintJobOut();

        // 1) เลขคิว
        SetQueueNumber(queueNumber);

        // 2) ชื่อชิ้นงาน
        if (nameText) nameText.text = SafeString(GetStr(job, "name"), "-");

        // 3) ผู้สั่งพิมพ์
        string user = TryGetDisplayUser(job);
        if (userNameText) userNameText.text = string.IsNullOrWhiteSpace(user) ? "[User name]" : user;

        // 4) เวลา
        string status = GetString(job, "status")?.ToLowerInvariant() ?? "";
        int remainingMin = 0;

        if (status == "processing" || status == "printing")
        {
            remainingMin = FirstPositive(GetInt(job, "remaining_min"), GetInt(job, "time_min"));
        }
        else if (status == "queued")
        {
            remainingMin = FirstPositive(GetInt(job, "wait_before_min"), GetInt(job, "wait_total_min"));
        }
        else
        {
            remainingMin = FirstPositive(GetInt(job, "remaining_min"), GetInt(job, "time_min"));
        }
        if (etaText) etaText.text = FormatMinutes(remainingMin);

        // 5) สถานะ
        string statusRaw = !string.IsNullOrEmpty(forcedStatus) ? forcedStatus : GetStr(job, "status");
        string norm = (statusRaw ?? "").Trim().ToLowerInvariant();
        string uiStatus =
              (norm == "printing" || norm == "processing" || norm == "running") ? "Printing"
            : (norm == "queued" || norm == "") ? "Queued"
            : (norm == "paused") ? "Paused"
            : string.IsNullOrEmpty(statusRaw) ? "Unknown"
            : char.ToUpper(statusRaw[0]) + statusRaw.Substring(1);
        if (statusText) statusText.text = uiStatus;

        // 6) ปุ่ม Cancel
        bool canCancelByStatus = (norm == "queued" || norm == "paused" || string.IsNullOrEmpty(norm));
        bool meCanCancel = GetBool(job, "me_can_cancel", true);
        bool showCancel = canCancelByStatus && meCanCancel;
        if (cancelButton)
        {
            cancelButton.gameObject.SetActive(showCancel);
            cancelButton.enabled = showCancel;
        }

        // 7) Preview (สำคัญเรื่อง performance)
        string thumb = FirstNonEmpty(
            GetStr(job, "thumb"),
            GetStr(job, "thumb_url"),
            GetStr(job, "thumbnail"),
            GetStr(job, "thumbnail_url"),
            GetStr(job, "preview"),
            GetStr(job, "preview_url"),
            GetStr(job, "preview_key")
        );

        // ถ้าไม่มี thumb → เดาจาก gcode
        if (string.IsNullOrWhiteSpace(thumb) &&
            (norm == "printing" || norm == "processing" || norm == "running" || norm == "queued"))
        {
            var gkey = FirstNonEmpty(
                GetStr(job, "gcode_key"),
                GetStr(job, "object_key"),
                GetStr(job, "file_key"),
                GetStr(job, "gcode_path")
            );
            thumb = BuildPreviewKeyFromGcode(gkey);
        }

        // ถ้า thumb ไม่เปลี่ยน ไม่ต้องโหลดใหม่
        if (thumb == _currentThumbSpec && previewImage && previewImage.texture != null)
            return;

        _currentThumbSpec = thumb;

        if (_loadCo != null) { StopCoroutine(_loadCo); _loadCo = null; }

        if (string.IsNullOrWhiteSpace(thumb))
        {
            SetPreviewTexture(null);
            return;
        }

        // ถ้ามีใน cache แล้วใช้เลย
        if (_thumbCache.TryGetValue(_currentThumbSpec, out var cached))
        {
            SetPreviewTexture(cached);
            return;
        }

        // ยังไม่มีใน cache → แสดง placeholder + โหลดเบื้องหลัง
        SetPreviewTexture(null);
        _loadCo = StartCoroutine(LoadPreviewSmart(_currentThumbSpec));
    }

    // ========================= Actions =========================
    void OnCancelClicked()
    {
        if (_job != null && _job.id != 0)
            OnCancel?.Invoke(_job.id, this);
    }

    public void SetCancelBusy(bool busy)
    {
        if (cancelButton) cancelButton.enabled = !busy;
    }

    public void SetQueueNumber(int n)
    {
        if (queueNoText) queueNoText.text = n > 0 ? n.ToString("D3") : "---";
    }

    // ========================= Preview Loading =========================
    void SetPreviewTexture(Texture2D tex)
    {
        if (!previewImage) return;
        previewImage.texture = tex ? tex : placeholder;
    }

    IEnumerator LoadPreviewSmart(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) { SetPreviewTexture(null); yield break; }

        // ป้องกัน race: เก็บ key ตอนเริ่ม
        string cacheKey = spec;

        // เผื่อ coroutine วิ่งช้า แล้ว QueueItemView เปลี่ยนไปคิวอื่น
        string myThumbAtStart = _currentThumbSpec;

        // URL เต็ม
        if (spec.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            spec.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            bool looksPresigned = spec.IndexOf("X-Amz-", StringComparison.OrdinalIgnoreCase) >= 0
                                  || spec.IndexOf("Signature=", StringComparison.OrdinalIgnoreCase) >= 0
                                  || spec.IndexOf("X-Minio-", StringComparison.OrdinalIgnoreCase) >= 0;
            bool hasTokenQuery = spec.IndexOf("token=", StringComparison.OrdinalIgnoreCase) >= 0;

            bool sameBackend = false;
            try
            {
                var ub = new Uri(BackendBase);
                var us = new Uri(spec);
                sameBackend = string.Equals(ub.Host, us.Host, StringComparison.OrdinalIgnoreCase)
                              && ub.Scheme == us.Scheme
                              && (ub.Port == -1 || us.Port == -1 || ub.Port == us.Port);
            }
            catch { }

            bool needAuthHeader = !looksPresigned && !hasTokenQuery && sameBackend && !string.IsNullOrEmpty(Token);

            yield return LoadPreviewDirect(spec, cacheKey, attachAuthHeader: needAuthHeader);

            // ถ้าระหว่างโหลด คิวนี้ถูก bind ใหม่แล้ว ไม่ต้องเซ็ตอะไร
            if (myThumbAtStart != _currentThumbSpec) yield break;
            yield break;
        }

        // key → presign
        if (usePresignForRelative)
        {
            string api = BackendBase + presignEndpoint + UnityWebRequest.EscapeURL(spec);
            using (var pre = UnityWebRequest.Get(api))
            {
                if (!string.IsNullOrEmpty(Token))
                    pre.SetRequestHeader("Authorization", "Bearer " + Token);
                pre.timeout = 8;
                yield return pre.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
                bool okPre = (pre.result == UnityWebRequest.Result.Success && pre.responseCode < 400);
#else
                bool okPre = (!pre.isHttpError && !pre.isNetworkError);
#endif
                if (okPre)
                {
                    var wrap = JsonUtility.FromJson<UrlWrap>(pre.downloadHandler.text);
                    if (!string.IsNullOrEmpty(wrap?.url))
                    {
                        yield return LoadPreviewDirect(wrap.url, cacheKey, attachAuthHeader: false);
                        if (myThumbAtStart != _currentThumbSpec) yield break;
                        yield break;
                    }
                }
            }
        }

        // Fallback → /api/files/raw
        string direct = BackendBase + "/api/files/raw?object_key=" + UnityWebRequest.EscapeURL(spec);
        yield return LoadPreviewDirect(direct, cacheKey, attachAuthHeader: true);
        if (myThumbAtStart != _currentThumbSpec) yield break;
    }

    IEnumerator LoadPreviewDirect(string url, string cacheKey, bool attachAuthHeader)
    {
        if (string.IsNullOrEmpty(url)) { SetPreviewTexture(null); yield break; }

        // ถ้ามีใน cache อีกรอบ (เผื่อโหลดจากที่อื่นมาแล้ว) ก็ออกได้เลย
        if (_thumbCache.TryGetValue(cacheKey, out var cached))
        {
            SetPreviewTexture(cached);
            yield break;
        }

        using (var req = UnityWebRequestTexture.GetTexture(url, true))
        {
            req.timeout = 10;
            bool looksPresigned = url.IndexOf("X-Amz-", StringComparison.OrdinalIgnoreCase) >= 0
                                  || url.IndexOf("X-Minio-", StringComparison.OrdinalIgnoreCase) >= 0
                                  || url.IndexOf("Signature=", StringComparison.OrdinalIgnoreCase) >= 0;

            if (attachAuthHeader && !looksPresigned && !string.IsNullOrEmpty(Token))
                req.SetRequestHeader("Authorization", "Bearer " + Token);

            yield return req.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            if (!ok)
            {
                Debug.LogWarning($"[QueueItemView] preview load failed {req.responseCode} {req.error} url={url}");
                SetPreviewTexture(null);
            }
            else
            {
                var tex = DownloadHandlerTexture.GetContent(req);
                _thumbCache[cacheKey] = tex;   // ✅ เก็บ cache
                SetPreviewTexture(tex);
            }
        }
    }

    // ========================= Preview key helpers =========================
    static string BuildPreviewKeyFromGcode(string fileKey)
    {
        if (string.IsNullOrWhiteSpace(fileKey)) return null;

        int slash = fileKey.LastIndexOf('/');
        string dir = slash >= 0 ? fileKey.Substring(0, slash + 1) : "";
        string fname = slash >= 0 ? fileKey.Substring(slash + 1) : fileKey;
        int dot = fname.LastIndexOf('.');
        string stem = dot >= 0 ? fname.Substring(0, dot) : fname;

        // ฝั่ง BE/MinIO ใช้ *_preview.png
        return dir + stem + "_preview.png";
    }

    // ========================= Display name helpers =========================
    static string TryGetDisplayUser(object job)
    {
        string reqName = FirstNonEmpty(
            GetStr(job, "requested_by_name"),
            GetStr(job, "queued_by_name"),
            GetStr(job, "added_by_name")
        );
        if (!string.IsNullOrWhiteSpace(reqName)) return reqName;

        string reqId = FirstNonEmpty(
            GetStr(job, "requested_by_employee_id"),
            GetStr(job, "queued_by_id"),
            GetStr(job, "added_by_id")
        );
        string localId = PlayerPrefs.GetString("user.employee_id", null);
        string localName = PlayerPrefs.GetString("user.name", null);
        if (!string.IsNullOrWhiteSpace(reqId) && !string.IsNullOrWhiteSpace(localId) &&
            string.Equals(reqId.Trim(), localId.Trim(), StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(localName))
        {
            return localName;
        }

        string name = FirstNonEmpty(
            GetStr(job, "employee_name"),
            GetStr(job, "owner_name"),
            GetStr(job, "user_name"),
            GetStr(job, "employee_id")
        );
        if (!string.IsNullOrWhiteSpace(name) && name.Trim().Equals("octoprint", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(localName)) return localName;
        }
        return name;
    }

    // ========================= Reflection helpers =========================
    static string GetStr(object o, string name)
    {
        if (o == null) return null;
        var t = o.GetType();
        var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (f != null && f.FieldType == typeof(string)) return (string)f.GetValue(o);
        var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (p != null && p.PropertyType == typeof(string)) return (string)p.GetValue(o, null);
        return null;
    }
    static string GetString(object o, string name) => GetStr(o, name);

    static int GetInt(object o, string name, int fb = 0)
    {
        if (o == null) return fb;
        var t = o.GetType();
        var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (f != null) { try { return Convert.ToInt32(f.GetValue(o)); } catch { } }
        var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (p != null) { try { return Convert.ToInt32(p.GetValue(o, null)); } catch { } }
        return fb;
    }

    static bool GetBool(object o, string name, bool defaultValue = false)
    {
        if (o == null) return defaultValue;
        var t = o.GetType();
        var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (f != null) { try { return Convert.ToBoolean(f.GetValue(o)); } catch { return defaultValue; } }
        var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (p != null) { try { return Convert.ToBoolean(p.GetValue(o, null)); } catch { return defaultValue; } }
        return defaultValue;
    }

    // ========================= Utils =========================
    static string SafeString(string v, string fb) => string.IsNullOrWhiteSpace(v) ? fb : v;

    static string FirstNonEmpty(params string[] xs)
    {
        if (xs == null) return null;
        foreach (var s in xs) if (!string.IsNullOrWhiteSpace(s)) return s;
        return null;
    }

    static int FirstPositive(params int[] xs)
    {
        if (xs == null) return 0;
        foreach (var v in xs) if (v > 0) return v;
        return 0;
    }

    static string FormatMinutes(int m)
    {
        if (m <= 0) return "0h 0m";
        int h = m / 60; int mm = m % 60;
        return $"{h}h {mm}m";
    }
}
