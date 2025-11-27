// Assets/Scripts/QueuePanelController.cs
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using MixedReality.Toolkit.UX;

public class QueuePanelController : MonoBehaviour
{
    [Header("Prefab (One for all rows)")]
    public QueueItemView itemPrefab;

    [Header("Root (Single)")]
    public Transform itemsRoot;

    [Header("Client")]
    public QueueClient client;
    public string printerId = "prusa-core-one";
    [Range(1f, 30f)] public float refreshSeconds = 3f;

    // ===== Fallback / Sticky to avoid blank panel when API hiccups =====
    const float StickySeconds = 8f;
    readonly List<QueueClient.PrintJobOut> _lastVisible = new();
    QueueClient.PrintJobOut _stickyProcessing;
    float _stickyExpireAt;
    bool _lastFetchOk;

    Coroutine _loop;

    // ===== Scroll Buttons =====
    [Header("Scroll Buttons")]
    [Tooltip("ScrollRect ของ Panel ที่ห่อ itemsRoot")]
    [SerializeField] ScrollRect scroll;
    [SerializeField] PressableButton btnScrollUp;
    [SerializeField] PressableButton btnScrollDown;
    [SerializeField, Range(0.05f, 1f)] float stepByViewport = 0.8f;
    [SerializeField] float smoothTime = 0.12f;
    Coroutine _scrollCo;

    void OnEnable()
    {
        if (_loop != null) StopCoroutine(_loop);
        _loop = StartCoroutine(RefreshLoop());

        if (btnScrollUp) btnScrollUp.OnClicked.AddListener(OnScrollUp);
        if (btnScrollDown) btnScrollDown.OnClicked.AddListener(OnScrollDown);
    }

    void OnDisable()
    {
        if (_loop != null) StopCoroutine(_loop);
        _loop = null;

        if (btnScrollUp) btnScrollUp.OnClicked.RemoveListener(OnScrollUp);
        if (btnScrollDown) btnScrollDown.OnClicked.RemoveListener(OnScrollDown);
    }

    IEnumerator RefreshLoop()
    {
        var wait = new WaitForSeconds(refreshSeconds);
        while (true)
        {
            yield return QuickRefreshOnce();
            yield return wait;
        }
    }

    public IEnumerator QuickRefreshOnce()
    {
        if (client == null) yield break;

        QueueClient.CurrentJobOut cur = null; string curErr = null;
        QueueClient.QueueListOut q = null; string qErr = null;

        // 1) main queue
        yield return client.GetQueue(
            printerId, false,
            d => { q = d; _lastFetchOk = true; },
            e => { qErr = e; _lastFetchOk = false; }
        );

        // 2) current job (fallback สำหรับ processing row)
        yield return client.GetCurrentJob(
            printerId,
            d => cur = d,
            e => curErr = e
        );

        BuildUI(cur, q, curErr, qErr);
    }

    void BuildUI(QueueClient.CurrentJobOut cur, QueueClient.QueueListOut data, string curErr, string qErr)
    {
        var toShow = new List<QueueClient.PrintJobOut>();
        QueueClient.PrintJobOut processing = null;

        // ----- จาก queue -----
        if (data?.items != null && data.items.Length > 0)
        {
            // หา processing/printing
            foreach (var j in data.items)
            {
                var s = (j.status ?? "").ToLowerInvariant();
                if (s == "processing" || s == "printing")
                {
                    processing = j;
                    break;
                }
            }

            // เก็บ queued / paused
            foreach (var j in data.items)
            {
                var s = (j.status ?? "").ToLowerInvariant();
                if (s == "queued" || s == "paused") toShow.Add(j);
            }
        }

        // ----- เติม processing จาก current-job ถ้า queue ไม่รู้ -----
        if (processing == null &&
            cur != null &&
            IsProcessingLike(cur.status) &&
            !string.IsNullOrEmpty(cur.fileName))
        {
            QueueClient.PrintJobOut match = null;
            if (data?.items != null && cur.jobId > 0)
            {
                foreach (var j in data.items)
                {
                    if (j.id == cur.jobId) { match = j; break; }
                }
            }

            if (match != null)
            {
                processing = new QueueClient.PrintJobOut
                {
                    id = match.id,
                    name = string.IsNullOrWhiteSpace(cur.fileName) ? match.name : cur.fileName,
                    time_min = cur.timeMin > 0 ? cur.timeMin : match.time_min,
                    status = "processing",
                    employee_id = match.employee_id,
                    employee_name = match.employee_name,
                    printer_id = printerId,
                    thumb = match.thumb,
                    gcode_path = match.gcode_path,
                    remaining_min = cur.remainingMin > 0 ? cur.remainingMin :
                                    (cur.timeMin > 0 ? cur.timeMin : match.time_min),
                };
            }
            else
            {
                // current-job ไม่มีใน queue → สร้าง row ชั่วคราว
                processing = new QueueClient.PrintJobOut
                {
                    id = cur.jobId,
                    name = cur.fileName,
                    time_min = cur.timeMin,
                    status = "processing",
                    employee_id = "",
                    employee_name = "",
                    printer_id = printerId,
                    gcode_path = cur.fileName
                };
            }
        }

        // ----- anti-blank: ใช้ sticky + lastVisible เมื่อรอบนี้ว่าง -----
        bool emptyThisRound = (processing == null && toShow.Count == 0);
        if (emptyThisRound)
        {
            if (_stickyProcessing != null && Time.time < _stickyExpireAt)
                processing = _stickyProcessing;

            if (_lastVisible.Count > 0)
                toShow.AddRange(_lastVisible);
        }

        // ----- สร้าง UI -----
        DestroyAllChildren(itemsRoot);

        int row = 0;
        if (processing != null)
        {
            var v = Instantiate(itemPrefab, itemsRoot);
            v.Bind(processing, ++row, forcedStatus: "printing");
            v.OnCancel = (id, view) =>
            {
                if (id > 0) StartCoroutine(CancelAndRemove(id, view));
            };
        }

        foreach (var j in toShow)
        {
            if (processing != null && processing.id > 0 && j.id == processing.id) continue;

            var v = Instantiate(itemPrefab, itemsRoot);
            v.Bind(j, ++row);
            v.OnCancel = (id, view) => StartCoroutine(CancelAndRemove(id, view));
        }

        // ----- อัปเดต cache -----
        if (_lastFetchOk)
        {
            _lastVisible.Clear();
            _lastVisible.AddRange(toShow);

            if (processing != null)
            {
                _stickyProcessing = processing;
                _stickyExpireAt = Time.time + StickySeconds;
            }
            else if (cur != null && !IsProcessingLike(cur.status))
            {
                _stickyProcessing = null;
                _stickyExpireAt = 0f;
            }
        }
    }

    IEnumerator CancelAndRemove(int jobId, QueueItemView view)
    {
        if (!view) yield break;
        view.SetCancelBusy(true);

        bool ok = false; string err = null;
        yield return client.CancelQueueItem(
            printerId, jobId,
            onOk: _ => ok = true,
            onErr: e => err = e
        );

        if (!ok)
        {
            Debug.LogError("[QueuePanel] cancel error: " + err);
            view.SetCancelBusy(false);
            yield break;
        }

        Destroy(view.gameObject);
        ReindexNumbers();
    }

    void ReindexNumbers()
    {
        int n = 1;
        for (int i = 0; i < itemsRoot.childCount; i++)
        {
            var v = itemsRoot.GetChild(i).GetComponent<QueueItemView>();
            if (v) v.SetQueueNumber(n++);
        }
    }

    static void DestroyAllChildren(Transform root)
    {
        if (!root) return;
        for (int i = root.childCount - 1; i >= 0; i--)
            UnityEngine.Object.Destroy(root.GetChild(i).gameObject);
    }

    static bool IsProcessingLike(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        s = s.ToLowerInvariant();
        return s == "processing" || s == "printing" || s == "running";
    }

    // ===== Scroll Button logic =====
    void OnScrollUp() => Nudge(+1);
    void OnScrollDown() => Nudge(-1);

    void Nudge(int dir)
    {
        if (!scroll || !scroll.content || !scroll.viewport) return;

        float vh = ((RectTransform)scroll.viewport).rect.height;
        float ch = scroll.content.rect.height;
        if (ch <= vh + 1f) return;

        float normStep = Mathf.Clamp01((vh * stepByViewport) / Mathf.Max(1f, ch - vh));
        float targetY = Mathf.Clamp01(scroll.normalizedPosition.y + (dir > 0 ? +normStep : -normStep));
        SmoothTo(targetY);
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
        float dur = Mathf.Max(0.01f, smoothTime);
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / dur);
            scroll.normalizedPosition = new Vector2(0f, Mathf.Lerp(start, targetY, k));
            yield return null;
        }
        scroll.normalizedPosition = new Vector2(0f, targetY);
    }
}
