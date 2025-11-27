using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class StatusBadge : MonoBehaviour
{
    [Header("UI")]
    public Graphic frameGraphic;   // Image/Graphic ของกรอบปุ่ม
    public TMP_Text label;         // ข้อความบนปุ่ม (Online / Offline)

    [Header("Materials")]
    public Material onlineMaterial;    // เขียว
    public Material offlineMaterial;   // แดง

    [Header("Label Colors")]
    public Color onlineTextColor = Color.white;
    public Color offlineTextColor = Color.white;

    /// <summary>
    /// เรียกใช้เพื่ออัปเดตสถานะ Online/Offline
    /// </summary>
    public void SetOnline(bool online)
    {
        if (label)
        {
            label.text = online ? "Online" : "Offline";
            label.color = online ? onlineTextColor : offlineTextColor;
        }

        if (frameGraphic)
        {
            if (online && onlineMaterial) frameGraphic.material = onlineMaterial;
            else if (!online && offlineMaterial) frameGraphic.material = offlineMaterial;
        }
    }
}
