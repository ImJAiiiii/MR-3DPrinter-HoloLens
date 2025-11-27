using MixedReality.Toolkit.UX;
using System;
using System.IO;
using TMPro;
using UnityEngine;

public class WaitingPartView : MonoBehaviour
{
    [Header("UI")]
    public TMP_Text queueNoText;     // 001 / 002
    public TMP_Text nameText;        // [Part Name]
    public TMP_Text userText;        // [User Name]
    public TMP_Text statusText;      // queued/paused/...
    public TMP_Text waitTimeText;    // "1h 30m"
    public TMP_Text feedbackText;    // optional: แสดง error/success สั้นๆ
    public PressableButton cancelButton;
    public GameObject busyOverlay;   // ปิด interaction ระหว่างส่งคำสั่ง

    [Header("Options")]
    [Tooltip("แสดงนามสกุลไฟล์ (.gcode) หรือไม่")]
    public bool showExtension = true;

    [Header("Backend (optional ถ้ามีจะยกเลิกเองทันที)")]
    public QueueClient client;                 // อ้างถึงตัวเดียวกับที่ login แล้ว
    public string printerId = "prusa-core-one";

    [Header("Limits (สำหรับข้อความ)")]
    public string statusQueuedText = "queued";
    public string cancelOkText = "Canceled";
    public string cancelFailText = "Cancel failed";

    private QueueClient.PrintJobOut _job;
    private int _queueNum;

    /// <summary>
    /// ถ้าอยากให้ภายนอกเป็นคนยกเลิกเอง ให้ตั้ง delegate นี้
    /// ตัวอย่าง: (id, view) => StartCoroutine(CancelAndRemove(id, view));
    /// ถ้าไม่ตั้ง และมี client → คลิกปุ่มจะยกเลิกเองอัตโนมัติ
    /// </summary>
    public Action<int, WaitingPartView> OnCancel;

    void Awake()
    {
        if (cancelButton) cancelButton.OnClicked.AddListener(OnClickCancel);
    }

    void OnDestroy()
    {
        if (cancelButton) cancelButton.OnClicked.RemoveListener(OnClickCancel);
    }

    void OnClickCancel()
    {
        if (_job == null) return;

        if (OnCancel != null)
        {
            OnCancel.Invoke(_job.id, this);
        }
        else
        {
            SetFeedback("No cancel handler.");
        }
    }


    /// <summary>
    /// waitingMinutes: ถ้ามีให้ส่งมาจะใช้ค่านี้เป็น "เวลารอ"; ถ้าไม่ส่งจะใช้ job.time_min
    /// userDisplay: ถ้ามีให้ส่งชื่อผู้ใช้มา; ถ้าไม่ส่งจะ fallback เป็น employee_id
    /// </summary>
    public void Bind(QueueClient.PrintJobOut job, int queueNum, int waitingMinutes = -1, string userDisplay = null)
    {
        _job = job;
        _queueNum = queueNum;

        if (queueNoText) queueNoText.text = queueNum.ToString("D3");

        string display = BestName(job);
        if (string.IsNullOrEmpty(display)) display = "[Part Name]";
        if (nameText) nameText.text = display;

        if (statusText) statusText.text = string.IsNullOrEmpty(job?.status) ? statusQueuedText : job.status;

        // User display
        string user = !string.IsNullOrWhiteSpace(userDisplay)
                        ? userDisplay
                        : (!string.IsNullOrWhiteSpace(job?.employee_id) ? job.employee_id : "[User Name]");
        if (userText) userText.text = user;

        // Waiting time
        int minutes = (waitingMinutes >= 0) ? waitingMinutes : (job != null ? job.time_min : 0);
        if (waitTimeText) waitTimeText.text = FormatMinutes(minutes);

        SetFeedback("");
        SetCancelBusy(false);
    }

    public void SetQueueNumber(int n)
    {
        _queueNum = n;
        if (queueNoText) queueNoText.text = n.ToString("D3");
    }

    public void SetUserName(string name)
    {
        if (userText) userText.text = string.IsNullOrWhiteSpace(name) ? "[User Name]" : name;
    }

    public void SetWaitingMinutes(int minutes)
    {
        if (waitTimeText) waitTimeText.text = FormatMinutes(minutes);
    }

    public void SetCancelBusy(bool busy)
    {
        if (cancelButton) cancelButton.enabled = !busy;
        if (busyOverlay) busyOverlay.SetActive(busy);
    }


    // ---------- Helpers ----------
    string BestName(QueueClient.PrintJobOut j)
    {
        if (j == null) return null;

        // 1) ใช้ name ถ้ามี
        if (!string.IsNullOrWhiteSpace(j.name))
            return ApplyExtOption(j.name);

        // 2) ลองจาก path
        if (!string.IsNullOrWhiteSpace(j.gcode_path))
        {
            var fn = Path.GetFileName(j.gcode_path);
            if (!string.IsNullOrWhiteSpace(fn))
                return ApplyExtOption(fn);
        }

        return null;
    }

    string ApplyExtOption(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        if (showExtension) return s;
        try { return Path.GetFileNameWithoutExtension(s); }
        catch { return s; }
    }

    static string FormatMinutes(int minutes)
    {
        if (minutes <= 0) return "-";
        int h = minutes / 60;
        int m = minutes % 60;
        if (h > 0 && m > 0) return $"{h}h {m}m";
        if (h > 0) return $"{h}h";
        return $"{m}m";
    }

    void SetFeedback(string msg)
    {
        if (feedbackText) feedbackText.text = msg ?? "";
    }
}
