using UnityEngine;
using TMPro;

public class PrintPartButton : MonoBehaviour
{
    public string partName;  // ชื่อ Part
    public GameObject confirmPopup;  // Popup ยืนยันการพิมพ์

    // เมื่อกดปุ่ม Print
    public void OnPrintPartClicked()
    {
        // เปิด popup และส่งชื่อ part
        if (confirmPopup != null)
        {
            confirmPopup.SetActive(true);
            var popupText = confirmPopup.GetComponentInChildren<TextMeshProUGUI>();
            if (popupText != null)
            {
                popupText.text = $"Confirm printing this part?\n{partName}";
            }
        }
    }
}
