// Assets/Scripts/QueueClient.cs
using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public class QueueClient : MonoBehaviour
{
    [Header("Printer (Global)")]
    [Tooltip("ปล่อยว่างเพื่อใช้ค่า Default Printer จาก BackendSettings.asset")]
    [SerializeField] string printerIdOverride = "";

    [Header("Request")]
    [SerializeField] int timeoutSec = 15;

    // ================= DTOs =================
    [Serializable]
    public class PrintJobOut
    {
        public int id;
        public string printer_id;
        public string employee_id;
        public string name;
        public string thumb;
        public int time_min;
        public string source;
        public string status;
        public string uploaded_at;
        public string started_at;
        public string finished_at;
        public string octoprint_job_id;
        public bool me_can_cancel;
        public string employee_name;
        public string gcode_path;

        // >>> NEW: times from backend <<<
        public int remaining_min;    // เหลือจริงของแถวนี้
        public int wait_before_min;  // เวลารอก่อนถึงคิวเรา
        public int wait_total_min;   // เวลารอ + เวลาพิมพ์ของเรา
    }

    [Serializable]
    public class QueueListOut
    {
        public string printer_id;
        public PrintJobOut[] items;
    }

    [Serializable]
    public class CurrentJobOut
    {
        public int queueNumber;
        public string fileName;
        public string thumbnailUrl;
        public int jobId;
        public string status;
        public string startedAt;
        public int timeMin;
        public int remainingMin;
    }

    [Serializable]
    public class CurrentJobRaw
    {
        public int queue_number;
        public string file_name;
        public string thumbnail_url;
        public int job_id;
        public string status;
        public string started_at;
        public int time_min;
        public int remaining_min;

        public CurrentJobOut ToCamel() => new CurrentJobOut
        {
            queueNumber = queue_number,
            fileName = file_name,
            thumbnailUrl = thumbnail_url,
            jobId = job_id,
            status = status,
            startedAt = started_at,
            timeMin = time_min,
            remainingMin = remaining_min
        };
    }

    [Serializable]
    class EnqueueIn
    {
        public string name;
        public string gcode_key;   // สำหรับ MinIO key เช่น "catalog/.../file.gcode"
        public string source;      // "storage" | "upload"
        public string gcode_path;  // สำหรับ path อัปโหลด เช่น "/uploads/..."
        public string thumb;
        public int time_min;
    }

    // ================= Helpers (GlobalBackend) =================
    string DefaultPrinterId =>
        string.IsNullOrEmpty(printerIdOverride)
            ? (GlobalBackend.I?.DefaultPrinterId ?? "prusa-core-one")
            : printerIdOverride;

    string Url(string path)
    {
        if (GlobalBackend.I == null) { Debug.LogError("[QueueClient] GlobalBackend.I is null"); return path; }
        return GlobalBackend.I.Url(path);
    }

    static string Body(UnityWebRequest req) =>
        req.downloadHandler != null ? req.downloadHandler.text : "";

    static void AddCommonHeaders(UnityWebRequest req)
    {
        req.SetRequestHeader("Accept", "application/json");
    }

    static bool Is2xx(UnityWebRequest req) =>
#if UNITY_2020_2_OR_NEWER
        (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
        (!req.isHttpError && !req.isNetworkError);
#endif

    void ApplyAuth(UnityWebRequest req)
    {
        if (GlobalBackend.I == null)
        {
            Debug.LogWarning("[QueueClient] GlobalBackend not found → no auth headers applied.");
            return;
        }
        var headers = GlobalBackend.I.BuildAuthHeaders();
        foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);
    }

    UnityWebRequest NewGet(string url)
    {
        var req = UnityWebRequest.Get(url);
        req.timeout = timeoutSec;
        AddCommonHeaders(req);
        ApplyAuth(req);
        return req;
    }

    UnityWebRequest NewPostJson(string url, string json = "{}")
    {
        var req = new UnityWebRequest(url, "POST");
        req.timeout = timeoutSec;
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json ?? "{}"));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        AddCommonHeaders(req);
        ApplyAuth(req);
        return req;
    }

    UnityWebRequest NewPostEmpty(string url)
    {
        var req = new UnityWebRequest(url, "POST");
        req.timeout = timeoutSec;
        req.uploadHandler = new UploadHandlerRaw(new byte[0]);
        req.downloadHandler = new DownloadHandlerBuffer();
        AddCommonHeaders(req);
        ApplyAuth(req);
        return req;
    }

    // ================= Public APIs =================

    /// <summary>Enqueue โดยส่ง gcode_key (ไฟล์อยู่ MinIO/storage)</summary>
    public IEnumerator EnqueueFromStorageKey(
        string printerId,
        string name,
        string gcodeKey,
        string thumb = null,
        int timeMin = 0,
        Action<PrintJobOut> onOk = null,
        Action<string> onErr = null)
    {
        yield return EnqueuePrint(
            printerId: printerId,
            name: name,
            gcodeKeyOrPath: gcodeKey,
            source: "storage",
            thumb: thumb,
            timeMin: timeMin,
            onOk: onOk,
            onErr: onErr
        );
    }

    /// <summary>Enqueue โดยส่ง gcode_path (เพิ่งอัปโหลดผ่าน backend)</summary>
    public IEnumerator EnqueueFromUploadPath(
        string printerId,
        string name,
        string uploadPath,
        string thumb = null,
        int timeMin = 0,
        Action<PrintJobOut> onOk = null,
        Action<string> onErr = null)
    {
        yield return EnqueuePrint(
            printerId: printerId,
            name: name,
            gcodeKeyOrPath: uploadPath,
            source: "upload",
            thumb: thumb,
            timeMin: timeMin,
            onOk: onOk,
            onErr: onErr
        );
    }

    /// <summary>เมธอดหลัก: รองรับทั้ง gcode_key (storage) และ gcode_path (upload)</summary>
    public IEnumerator EnqueuePrint(
        string printerId,
        string name,
        string gcodeKeyOrPath,
        string source = "storage",
        string thumb = null,
        int timeMin = 0,
        Action<PrintJobOut> onOk = null,
        Action<string> onErr = null)
    {
        if (string.IsNullOrEmpty(printerId)) printerId = DefaultPrinterId;

        // ตัดสินใจเซ็ต gcode_key หรือ gcode_path
        string gcode_key = null, gcode_path = null;
        if (source == "upload" || (!string.IsNullOrEmpty(gcodeKeyOrPath) && gcodeKeyOrPath.StartsWith("/uploads/")))
            gcode_path = gcodeKeyOrPath;
        else
            gcode_key = gcodeKeyOrPath;

        var payload = new EnqueueIn
        {
            name = name,
            gcode_key = gcode_key,
            gcode_path = gcode_path,
            source = source,
            thumb = thumb,
            time_min = timeMin
        };
        var json = JsonUtility.ToJson(payload);

        using (var req = NewPostJson(Url($"/printers/{printerId}/queue"), json))
        {
            yield return req.SendWebRequest();
            if (Is2xx(req))
            {
                var body = Body(req);
                PrintJobOut dto = null;
                try { dto = JsonUtility.FromJson<PrintJobOut>(body); } catch { }

                if (dto != null)
                {
                    // เดิม: callback ของผู้เรียก
                    onOk?.Invoke(dto);

                    // ✅ ใหม่: bind runmap ทันทีหลัง enqueue สำเร็จ
                    if (dto.id > 0)
                        StartCoroutine(BindRunmapAfterEnqueue(dto));
                }
                else onErr?.Invoke($"[enqueue {printerId}] ParseError :: {body}");
            }
            else
            {
                onErr?.Invoke($"[enqueue {printerId}] {req.responseCode} {req.error} :: {Body(req)}");
            }
        }
    }

    // Bind RUNMAP เพื่อให้ชื่อชิ้นงาน/เจ้าของติดไปจนถึง completed
    private IEnumerator BindRunmapAfterEnqueue(PrintJobOut job)
    {
        // เผื่อ dto.printer_id ว่าง → ใช้ DefaultPrinterId
        var pid = string.IsNullOrEmpty(job.printer_id) ? DefaultPrinterId : job.printer_id;

        // ใช้ URL จาก GlobalBackend (จะได้ base เดียวกันเสมอ)
        var baseUrl = GlobalBackend.I != null ? GlobalBackend.I.Url("") : "";
        var url = (baseUrl ?? "").TrimEnd('/') + $"/printers/{pid}/internal/runmap/bind";

        // เลือก employee_id จาก dto ถ้ามี (ถ้าไม่มีปล่อยว่างไว้ก็ได้ — backend ยัง bind ได้)
        var empId = string.IsNullOrEmpty(job.employee_id) ? "" : job.employee_id;
        var partName = job.name ?? "";

        // ทำ JSON เองเพื่อเลี่ยงข้อจำกัด JsonUtility
        var bindJson = "{\"job_id\":" + job.id +
                       ",\"employee_id\":\"" + JsonEscape(empId) + "\"" +
                       ",\"name\":\"" + JsonEscape(partName) + "\"" +
                       ",\"octo_user\":\"pi\"}";

        // ใช้ NewPostJson → จะเรียก ApplyAuth() ซึ่งดึง header จาก GlobalBackend.BuildAuthHeaders()
        using (var req = NewPostJson(url, bindJson))
        {
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
        bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            if (ok) Debug.Log($"[QueueClient] runmap bind OK: job#{job.id} {partName}");
            else Debug.LogWarning($"[QueueClient] runmap bind FAIL {req.responseCode} {req.error} :: {Body(req)}");
        }
    }

    // escape ข้อความสำหรับ JSON string
    private string JsonEscape(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r");
    }

    public IEnumerator GetQueue(
        string printerId,
        bool includeAll,
        Action<QueueListOut> onOk,
        Action<string> onErr)
    {
        if (string.IsNullOrEmpty(printerId)) printerId = DefaultPrinterId;

        var url = Url($"/printers/{printerId}/queue?include_all={(includeAll ? "1" : "0")}&_={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");

        using (var req = NewGet(url))
        {
            yield return req.SendWebRequest();

            if (Is2xx(req))
            {
                var body = Body(req);
                QueueListOut dto = null;
                try { dto = JsonUtility.FromJson<QueueListOut>(body); } catch { }

                if (dto == null)
                {
                    onErr?.Invoke($"[queue {printerId}] ParseError :: {body}");
                    yield break;
                }

                if (dto.items == null) dto.items = Array.Empty<QueueClient.PrintJobOut>();

                Debug.Log($"[QueueClient] queue ok: items={dto.items.Length}");
                onOk?.Invoke(dto);
            }
            else
            {
                onErr?.Invoke($"[queue {printerId}] {req.responseCode} {req.error} :: {Body(req)}");
            }
        }
    }

    public IEnumerator GetCurrentJob(
        string printerId,
        Action<CurrentJobOut> onOk,
        Action<string> onErr)
    {
        if (string.IsNullOrEmpty(printerId)) printerId = DefaultPrinterId;

        var url = Url($"/api/printers/{printerId}/current-job");
        using (var req = NewGet(url))
        {
            yield return req.SendWebRequest();
            if (Is2xx(req))
            {
                var json = Body(req);
                try
                {
                    var raw = JsonUtility.FromJson<CurrentJobRaw>(json);
                    if (raw == null) throw new Exception("Empty parse");
                    onOk?.Invoke(raw.ToCamel());
                }
                catch (Exception ex)
                {
                    onErr?.Invoke($"[current parse] {ex.Message} :: {json}");
                }
            }
            else
            {
                onErr?.Invoke($"[current {printerId}] {req.responseCode} {req.error} :: {Body(req)}");
            }
        }
    }

    /// <summary>เรียกคิวถัดไป (เวอร์ชัน /internal/ ใช้ X-Admin-Token/Bearer จาก GlobalBackend)</summary>
    public IEnumerator ProcessNext(string printerId, Action<string> onOk = null, Action<string> onErr = null)
    {
        if (string.IsNullOrEmpty(printerId)) printerId = DefaultPrinterId;
        using (var req = NewPostJson(Url($"/internal/printers/{printerId}/queue/process-next"), "{}"))
        {
            yield return req.SendWebRequest();
            if (Is2xx(req)) onOk?.Invoke(Body(req));
            else onErr?.Invoke($"[process-next {printerId}] {req.responseCode} {req.error} :: {Body(req)}");
        }
    }

    /// <summary>Mark finished: รองรับหลายสาขา endpoint</summary>
    public IEnumerator MarkFinished(
        string printerId,
        Action<string> onOk = null,
        Action<string> onErr = null)
    {
        if (string.IsNullOrEmpty(printerId)) printerId = DefaultPrinterId;

        string[] paths =
        {
            $"/printers/{printerId}/job-finished",
            $"/api/printers/{printerId}/job-finished",
            $"/printers/{printerId}/queue/finish-current"
        };

        UnityWebRequest lastReq = null;
        foreach (var p in paths)
        {
            using (var req = NewPostJson(Url(p), "{}"))
            {
                lastReq = req;
                yield return req.SendWebRequest();
                if (Is2xx(req)) { onOk?.Invoke(Body(req)); yield break; }
                if (req.responseCode != 404 && req.responseCode != 405)
                {
                    onErr?.Invoke($"[job-finished {printerId}] {req.responseCode} {req.error} :: {Body(req)}");
                    yield break;
                }
            }
        }
        onErr?.Invoke($"[job-finished {printerId}] {lastReq?.responseCode} {lastReq?.error} :: {Body(lastReq)}");
    }

    public IEnumerator CancelQueueItem(
        string printerId,
        int jobId,
        Action<string> onOk = null,
        Action<string> onErr = null)
    {
        if (string.IsNullOrEmpty(printerId)) printerId = DefaultPrinterId;

        var url = Url($"/printers/{printerId}/queue/{jobId}");
        using (var req = UnityWebRequest.Delete(url))
        {
            req.timeout = timeoutSec;
            req.downloadHandler = new DownloadHandlerBuffer();
            AddCommonHeaders(req);
            ApplyAuth(req);

            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif

            var body = Body(req);
            if (ok) onOk?.Invoke(body);
            else onErr?.Invoke($"[cancel-queue {printerId} #{jobId}] {req.responseCode} {req.error} :: {body}");
        }
    }

    public IEnumerator PrintNowFromUrl(
        string presignedUrl,
        string filename,
        Action<string> onOk = null,
        Action<string> onErr = null)
    {
        var url = Url("/octo/print-now");
        WWWForm form = new WWWForm();
        form.AddField("file_url", presignedUrl);
        form.AddField("filename", filename);
        form.AddField("location", "local");
        form.AddField("select", "true");
        form.AddField("auto_print", "true");

        using (var req = UnityWebRequest.Post(url, form))
        {
            req.timeout = timeoutSec;
            AddCommonHeaders(req);
            ApplyAuth(req);

            yield return req.SendWebRequest();

            if (Is2xx(req)) onOk?.Invoke(Body(req));
            else onErr?.Invoke($"[octo/print-now] {req.responseCode} {req.error} :: {Body(req)}");
        }
    }
}
