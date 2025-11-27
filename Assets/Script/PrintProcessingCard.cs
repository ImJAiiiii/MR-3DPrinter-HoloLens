using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class PrintProcessingCard : MonoBehaviour
{
    [Header("UI refs")]
    public TMP_Text queueNumberText;
    public TMP_Text nameText;
    public TMP_Text timeText;
    public RawImage thumbnail;     // ถ้าไม่มี ใส่เป็น null ได้
    public Button cancelButton;    // ปกติ processing ฝั่งผู้ใช้ทั่วไปจะยกเลิกไม่ได้ → ซ่อนไว้ได้

    public bool forceShowForDebug = false;

    int jobId;
    System.Action<int> onCancel;

    public void Bind(int queueNumber, string fileName, int timeMin, int jobId, string status,
                     Texture thumbTex, bool showCancel, System.Action<int> onCancelCb)
    {
        bool hasJob = jobId > 0 || forceShowForDebug;
        gameObject.SetActive(hasJob);

        if (queueNumberText) queueNumberText.text = queueNumber.ToString("D3");
        if (nameText) nameText.text = fileName ?? "-";
        if (timeText) timeText.text = timeMin > 0 ? $"{timeMin / 60}h {timeMin % 60}m" : "-";

        this.jobId = jobId;
        this.onCancel = onCancelCb;

        if (thumbnail && thumbTex) thumbnail.texture = thumbTex;

        if (cancelButton)
        {
            cancelButton.gameObject.SetActive(showCancel);
            cancelButton.onClick.RemoveAllListeners();
            if (showCancel) cancelButton.onClick.AddListener(() => onCancel?.Invoke(this.jobId));
        }
    }
}
