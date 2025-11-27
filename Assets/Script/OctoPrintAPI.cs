using UnityEngine;
using UnityEngine.Networking;
using System.Collections;
public class OctoPrintAPI : MonoBehaviour
{
    private string apiUrl = "http://octopi.local/api/job";  // URL ของ OctoPrint API
    private string apiKey = "ANJiD_zyZeS-N8pdaYzaY6trro8rpO1vNLCnj7OFHYc";  // API Key

    void Start()
    {
        StartCoroutine(GetPrinterStatus());
    }

    IEnumerator GetPrinterStatus()
    {
        UnityWebRequest www = UnityWebRequest.Get(apiUrl);
        www.SetRequestHeader("X-Api-Key", apiKey);  // เพิ่ม API Key ใน Header

        yield return www.SendWebRequest();

        if (www.result == UnityWebRequest.Result.Success)
        {
            Debug.Log("Status: " + www.downloadHandler.text);  // แสดงผลข้อมูลที่ได้รับ
            // คุณสามารถทำการแปลง JSON และใช้งานข้อมูลได้ที่นี่
        }
        else
        {
            Debug.LogError("Error: " + www.error);
        }
    }
}
