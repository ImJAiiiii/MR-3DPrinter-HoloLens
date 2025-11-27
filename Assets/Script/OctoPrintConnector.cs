using UnityEngine;
using UnityEngine.Networking;
using System.Collections;

public class OctoPrintConnector : MonoBehaviour
{
    private string apiKey = "CpAKmt39WfwyYA1KRd_8Kw0OQYP7ikLhEcjwAKHkeXU";
    private string baseUrl = "http://172.20.10.2:5000/api";

    void Start()
    {
        StartCoroutine(GetPrinterStatus());
    }

    IEnumerator GetPrinterStatus()
    {
        UnityWebRequest request = UnityWebRequest.Get(baseUrl + "/printer");
        request.SetRequestHeader("X-Api-Key", apiKey);

        yield return request.SendWebRequest();

        if (request.result == UnityWebRequest.Result.Success)
        {
            Debug.Log("Printer Status: " + request.downloadHandler.text);
            // ตรงนี้ parse JSON แล้วอัปเดตค่า UI เช่น Temp, Speed, Time
        }
        else
        {
            Debug.LogError("Error: " + request.error);
        }
    }

    // ตัวอย่างสั่ง Pause
    public IEnumerator PausePrint()
    {
        string json = "{\"command\":\"pause\",\"action\":\"pause\"}";
        UnityWebRequest request = new UnityWebRequest(baseUrl + "/job", "POST");
        byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(json);
        request.uploadHandler = new UploadHandlerRaw(bodyRaw);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        request.SetRequestHeader("X-Api-Key", apiKey);

        yield return request.SendWebRequest();

        if (request.result == UnityWebRequest.Result.Success)
            Debug.Log("Paused Print");
        else
            Debug.LogError("Pause Error: " + request.error);
    }
}
