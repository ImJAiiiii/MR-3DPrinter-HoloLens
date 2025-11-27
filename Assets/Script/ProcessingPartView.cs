using System;
using System.Collections;                 // ต้องมี
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class ProcessingPartView : MonoBehaviour
{
    [Header("UI")]
    public TMP_Text queueNoText;   // 001
    public TMP_Text nameText;      // 3DBenchy.gcode
    public TMP_Text userNameText;  // [User name]
    public TMP_Text etaText;       // 0h 6m
    public RawImage previewImage;  // รูป Preview
    public Texture2D placeholder;  // รูป default (ใส่ใน Inspector)

    [Header("Backend")]
    [Tooltip("ปล่อยว่างเพื่ออ่านจาก PlayerPrefs(\"backend.base\")")]
    public string backendBaseOverride = "";

    [Header("Presign (recommend)")]
    public string presignEndpoint = "/storage/presign?object_key=";
    public bool usePresignForRelative = true;

    [Serializable] private class UrlWrap { public string url; }

    string BackendBase => string.IsNullOrWhiteSpace(backendBaseOverride)
        ? PlayerPrefs.GetString("backend.base", "http://127.0.0.1:8001").TrimEnd('/')
        : backendBaseOverride.TrimEnd('/');

    string Token => LoginUI.TokenGlobal;

    // ====== API ที่ QueuePanelController ต้องการ ======
    public void Bind(QueueClient.PrintJobOut job, int queueNumber)
    {
        if (job == null) { Clear(); return; }

        // 1) เลขคิว
        if (queueNoText) queueNoText.text = queueNumber > 0 ? queueNumber.ToString("D3") : "---";

        // 2) ชื่อไฟล์/พาร์ต
        if (nameText) nameText.text = SafeString(job.name, "-");

        // 3) ชื่อผู้สั่งพิมพ์ (ลองหลายฟิลด์)
        string user = FirstNonEmpty(
            GetStringField(job, "employee_name"),
            GetStringField(job, "user_name"),
            GetStringField(job, "owner_name"),
            GetStringField(job, "employee_id")
        );
        if (userNameText) userNameText.text = string.IsNullOrEmpty(user) ? "[User name]" : user;

        // 4) เวลาเหลือ (นาที)
        int remainingMin = FirstPositive(
            GetIntField(job, "remaining_min"),
            GetIntField(job, "eta_min"),
            GetIntField(job, "time_min")
        );
        if (etaText) etaText.text = FormatMinutes(remainingMin);

        // 5) โหลดรูปพรีวิว
        string thumb = FirstNonEmpty(
            GetStringField(job, "thumb"),
            GetStringField(job, "thumb_url"),
            GetStringField(job, "thumbnail"),
            GetStringField(job, "thumbnail_url"),
            GetStringField(job, "preview"),
            GetStringField(job, "preview_url")
        );

        StopAllCoroutines();
        if (string.IsNullOrWhiteSpace(thumb)) SetPreviewTexture(null);
        else StartCoroutine(LoadPreviewSmart(thumb));
    }

    // ====== Helpers for UI ======
    public void SetPreviewTexture(Texture2D tex)
    {
        if (!previewImage) return;
        previewImage.texture = tex ? tex : placeholder;
    }

    public void Clear()
    {
        if (queueNoText) queueNoText.text = "---";
        if (nameText) nameText.text = "-";
        if (userNameText) userNameText.text = "[User name]";
        if (etaText) etaText.text = "0h 0m";
        SetPreviewTexture(null);
    }

    static string FormatMinutes(int minutes)
    {
        if (minutes <= 0) return "0h 0m";
        int h = minutes / 60;
        int m = minutes % 60;
        return $"{h}h {m}m";
    }

    static string SafeString(string v, string fallback) =>
        string.IsNullOrWhiteSpace(v) ? fallback : v;

    // ====== Preview loading (smart with presign) ======
    IEnumerator LoadPreviewSmart(string thumbSpec)
    {
        if (string.IsNullOrWhiteSpace(thumbSpec)) { SetPreviewTexture(null); yield break; }

        // absolute URL → โหลดตรง
        if (thumbSpec.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            thumbSpec.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            yield return LoadPreviewDirect(thumbSpec, attachAuthHeader: false);
            yield break;
        }

        // relative key (e.g., catalog/... or storage/...)
        if (usePresignForRelative)
        {
            string api = BackendBase + presignEndpoint + UnityWebRequest.EscapeURL(thumbSpec);
            using (var pre = UnityWebRequest.Get(api))
            {
                if (!string.IsNullOrEmpty(Token)) pre.SetRequestHeader("Authorization", "Bearer " + Token);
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
                        yield return LoadPreviewDirect(wrap.url, attachAuthHeader: false);
                        yield break;
                    }
                    Debug.LogWarning("[ProcessingPartView] presign returned empty url");
                }
                else
                {
                    Debug.LogWarning($"[ProcessingPartView] presign failed {pre.responseCode} {pre.error} :: {pre.downloadHandler.text}");
                }
            }
        }

        // Fallback: ยิงผ่าน backend path (ต้องมี /catalog router)
        var direct = ResolveUrl("/" + thumbSpec.TrimStart('/'));
        yield return LoadPreviewDirect(direct, attachAuthHeader: true);
    }

    IEnumerator LoadPreviewDirect(string url, bool attachAuthHeader)
    {
        if (string.IsNullOrEmpty(url)) { SetPreviewTexture(null); yield break; }

        using (var req = UnityWebRequestTexture.GetTexture(url, true))
        {
            req.timeout = 10;

            bool looksPresigned = url.IndexOf("X-Amz-", StringComparison.OrdinalIgnoreCase) >= 0
                               || url.IndexOf("X-Minio-", StringComparison.OrdinalIgnoreCase) >= 0
                               || url.IndexOf("Signature=", StringComparison.OrdinalIgnoreCase) >= 0;

            if (attachAuthHeader && !looksPresigned && !string.IsNullOrEmpty(Token))
                req.SetRequestHeader("Authorization", "Bearer " + Token);

            Debug.Log($"[ProcessingPartView] GET preview: {url}");
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            if (!ok)
            {
                Debug.LogWarning($"[ProcessingPartView] preview load failed {req.responseCode} {req.error} url={url}");
                SetPreviewTexture(null);
            }
            else
            {
                var tex = DownloadHandlerTexture.GetContent(req);
                SetPreviewTexture(tex);
            }
        }
    }

    // ====== Path helpers (for fallback) ======
    string ResolveUrl(string maybeRelative)
    {
        if (string.IsNullOrWhiteSpace(maybeRelative)) return null;
        var s = maybeRelative.Trim();

        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return s;

        if (!s.StartsWith("/")) s = "/" + s;
        s = EncodePathPreserveSlash(s);
        return BackendBase + s;
    }

    static string EncodePathPreserveSlash(string path)
    {
        var parts = path.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            if (string.IsNullOrEmpty(parts[i])) continue;
            parts[i] = Uri.EscapeDataString(parts[i]);
        }
        return string.Join("/", parts);
    }

    // ====== Reflection helpers ======
    static string GetStringField(object obj, string name)
    {
        if (obj == null) return null;
        var t = obj.GetType();
        var f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (f != null && f.FieldType == typeof(string)) return (string)f.GetValue(obj);

        var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (p != null && p.PropertyType == typeof(string)) return (string)p.GetValue(obj, null);
        return null;
    }

    static int GetIntField(object obj, string name, int fallback = -1)
    {
        if (obj == null) return fallback;
        var t = obj.GetType();

        var f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (f != null)
        {
            try { return Convert.ToInt32(f.GetValue(obj)); } catch { }
        }

        var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (p != null)
        {
            try { return Convert.ToInt32(p.GetValue(obj, null)); } catch { }
        }

        return fallback;
    }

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
}
