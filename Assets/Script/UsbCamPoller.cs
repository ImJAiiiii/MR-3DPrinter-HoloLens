using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using System.Collections;

public class UsbCamPoller : MonoBehaviour
{
    [Header("ตัวอย่าง: http://<PiIP>:8000/snapshot.jpg หรือ :8080/?action=snapshot")]
    public string baseUrl = "http://172.20.10.2:8000/snapshot.jpg";

    public RawImage targetUI;
    [Range(1, 30)] public int fps = 10;

    [Tooltip("ใช้ AspectRatioFitter ให้รูป 'พอดีในพาเรนต์' (แนะนำ)")]
    public bool fitInParent = true;

    IEnumerator Start()
    {
        if (!targetUI) { Debug.LogError("[UsbCamPoller] Assign RawImage to targetUI"); yield break; }

        // ถ้าจะให้ Fit In Parent ทำงานดี: ใส่ anchor ของ RawImage ให้เต็มพาเรนต์ (stretch)
        float delay = 1f / Mathf.Max(1, fps);

        while (true)
        {
            string url = baseUrl.Contains("?")
                ? $"{baseUrl}&ts={(int)(Time.realtimeSinceStartup * 1000f)}"
                : $"{baseUrl}?ts={(int)(Time.realtimeSinceStartup * 1000f)}";

            using (var req = UnityWebRequestTexture.GetTexture(url, false))
            {
                req.timeout = 10;
                yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
                if (req.result != UnityWebRequest.Result.Success)
#else
                if (req.isNetworkError || req.isHttpError)
#endif
                {
                    Debug.LogWarning($"[UsbCamPoller] HTTP error: {req.error} :: {url}");
                }
                else
                {
                    var tex = DownloadHandlerTexture.GetContent(req);
                    if (tex != null)
                    {
                        targetUI.texture = tex;

                        if (fitInParent)
                        {
                            // เพิ่ม/ใช้ AspectRatioFitter อัตโนมัติ
                            var arf = targetUI.GetComponent<AspectRatioFitter>();
                            if (!arf) arf = targetUI.gameObject.AddComponent<AspectRatioFitter>();

                            arf.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                            arf.aspectRatio = (float)tex.width / tex.height;

                            // ให้มั่นใจว่าเห็นภาพ (ไม่โปร่งใส)
                            var c = targetUI.color; c.a = 1f; targetUI.color = c;
                        }
                        else
                        {
                            // ถ้าอยากได้ขนาดพิกเซลจริง (อาจใหญ่มาก) — ไม่แนะนำ
                            targetUI.SetNativeSize();
                        }
                    }
                }
            }
            yield return new WaitForSeconds(delay);
        }
    }
}
