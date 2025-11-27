using UnityEngine;
using TMPro;  // ใช้ TextMeshPro

public class DisplayOctoPrintData : MonoBehaviour
{
    public TextMeshProUGUI temperatureText;
    public TextMeshProUGUI printSpeedText;
    public TextMeshProUGUI statusText;

    // ใช้ค่า API ที่ได้จาก OctoPrint (หลังจากดึงข้อมูลแล้ว)
    public void UpdateUI(string temperature, string speed, string status)
    {
        temperatureText.text = "Temperature: " + temperature;
        printSpeedText.text = "Speed: " + speed;
        statusText.text = "Status: " + status;
    }
}
