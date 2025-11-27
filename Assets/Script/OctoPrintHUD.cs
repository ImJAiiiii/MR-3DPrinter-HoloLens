using UnityEngine;
using UnityEngine.Networking;
using System.Collections;
using TMPro;
using System.Linq;
using System.Text;

public class OctoPrintHUD : MonoBehaviour
{
    [Header("OctoPrint")]
    [SerializeField] string baseUrl = "http://172.20.10.2:5000/api";
    [SerializeField] string apiKey = "3mHI_yuCMasHdaBz7n4isY9w2cyQnPCRoBYOGApP0A0";
    [SerializeField] float pollSeconds = 2f;

    [Header("TMP UI")]
    public TextMeshProUGUI nozzleTmp, nozzleTargetTmp;
    public TextMeshProUGUI bedTmp, bedTargetTmp;
    public TextMeshProUGUI stateTmp, remainingTmp;

    void OnEnable() => StartCoroutine(PollLoop());
    void OnDisable() => StopAllCoroutines();

    static string CleanKey(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Trim();
        s = new string(s.Where(ch => ch >= 32 && ch != 127).ToArray());
        if (s.Length >= 2 && s.StartsWith("\"") && s.EndsWith("\""))
            s = s.Substring(1, s.Length - 2);
        return s;
    }

    IEnumerator PollLoop()
    {
        var wait = new WaitForSeconds(pollSeconds);
        while (true)
        {
            yield return GetPrinter();
            yield return GetJob();
            yield return wait;
        }
    }

    // ===== helper: อ่าน actual/target จาก label ที่กำหนด (เช่น "tool0", "bed") =====
    static bool TryGetTemps(string json, string label, out float actual, out float target)
    {
        actual = float.NaN; target = float.NaN;

        // หาเริ่มบล็อกของ label เช่น "tool0":{ ... }
        string head = $"\"{label}\":";
        int i = json.IndexOf(head);
        if (i < 0) return false;

        // ตัดเฉพาะช่วงในบล็อก (จนกว่าจะพบ '}' ตัวแรกหลัง head)
        i = i + head.Length;
        int open = json.IndexOf('{', i);
        if (open < 0) return false;
        int depth = 1, p = open + 1;
        while (p < json.Length && depth > 0)
        {
            if (json[p] == '{') depth++;
            else if (json[p] == '}') depth--;
            p++;
        }
        if (depth != 0) return false; // โครงสร้างไม่ครบ
        string block = json.Substring(open + 1, (p - 1) - (open + 1)); // เนื้อใน {...}

        // หา "actual": และ "target": ภายในบล็อกนี้
        actual = ExtractFloat(block, "\"actual\":", ",", allowNull: true);
        if (float.IsNaN(actual)) actual = ExtractFloat(block, "\"actual\":", "}", allowNull: true);

        target = ExtractFloat(block, "\"target\":", ",", allowNull: true);
        if (float.IsNaN(target)) target = ExtractFloat(block, "\"target\":", "}", allowNull: true);

        return true;
    }

    // ===== แทนที่ GetPrinter() เดิมด้วยเวอร์ชันนี้ =====
    IEnumerator GetPrinter()
    {
        string url = $"{baseUrl}/printer?nocache={System.DateTime.UtcNow.Ticks}";
        using var req = UnityWebRequest.Get(url);
        req.SetRequestHeader("X-Api-Key", CleanKey(apiKey));
        req.SetRequestHeader("Cache-Control", "no-store, no-cache, must-revalidate, max-age=0");
        req.SetRequestHeader("Pragma", "no-cache");
        req.SetRequestHeader("If-Modified-Since", "Mon, 01 Jan 1990 00:00:00 GMT");

        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
        {
            stateTmp.text = (req.responseCode == 401 || req.responseCode == 403) ? "Auth Error" : "Disconnected";
            yield break;
        }

        string json = req.downloadHandler.text;

        // เลือก nozzle แบบ fallback: tool0 -> tool1 -> A -> X
        float nozAct = float.NaN, nozTar = float.NaN;
        if (!(TryGetTemps(json, "tool0", out nozAct, out nozTar) ||
              TryGetTemps(json, "tool1", out nozAct, out nozTar) ||
              TryGetTemps(json, "A", out nozAct, out nozTar) ||
              TryGetTemps(json, "X", out nozAct, out nozTar)))
        { /* ไม่พบ ก็ปล่อยเป็น NaN */ }

        // bed
        float bedAct = float.NaN, bedTar = float.NaN;
        TryGetTemps(json, "bed", out bedAct, out bedTar);

        // state
        string state = ExtractString(json, "\"state\":{\"text\":\"", "\"");

        // ⭐️ แม็พให้ถูก: Real/Actual → nozzleTmp, Target → nozzleTargetTmp
        nozzleTmp.text = float.IsNaN(nozAct) ? "-" : $"{nozAct:0}°C";
        nozzleTargetTmp.text = float.IsNaN(nozTar) ? "-" : $"{nozTar:0}°C";

        bedTmp.text = float.IsNaN(bedAct) ? "-" : $"{bedAct:0}°C";
        bedTargetTmp.text = float.IsNaN(bedTar) ? "-" : $"{bedTar:0}°C";

        if (!string.IsNullOrEmpty(state)) stateTmp.text = state;
    }


    IEnumerator GetJob()
    {
        string url = $"{baseUrl}/job?nocache={System.DateTime.UtcNow.Ticks}";
        using var req = UnityWebRequest.Get(url);
        req.SetRequestHeader("X-Api-Key", CleanKey(apiKey));
        req.SetRequestHeader("Cache-Control", "no-store, no-cache, must-revalidate, max-age=0");
        req.SetRequestHeader("Pragma", "no-cache");
        req.SetRequestHeader("If-Modified-Since", "Mon, 01 Jan 1990 00:00:00 GMT");

        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
        {
            remainingTmp.text = "-";
            yield break;
        }

        string json = req.downloadHandler.text;
        int leftSec = ExtractInt(json, "\"printTimeLeft\":", ",", allowNull: true);
        remainingTmp.text = leftSec > 0 ? FormatHMS(leftSec) : "-";
    }

    // ====== Extract helpers ======
    static float ExtractFloat(string src, string keyStart, string keyEnd, bool allowNull = false)
    {
        int i = src.IndexOf(keyStart);
        if (i < 0) return float.NaN;
        i += keyStart.Length;
        int j = src.IndexOf(keyEnd, i);
        if (j < 0) j = src.Length - 1;
        string seg = src.Substring(i, Mathf.Max(0, j - i));
        int k = 0;
        while (k < seg.Length && "-0123456789.".IndexOf(seg[k]) < 0) k++;
        int k2 = k;
        while (k2 < seg.Length && "-0123456789.eE+".IndexOf(seg[k2]) >= 0) k2++;
        if (k2 <= k) return allowNull ? 0f : float.NaN;
        if (float.TryParse(seg.Substring(k, k2 - k), System.Globalization.NumberStyles.Float,
                           System.Globalization.CultureInfo.InvariantCulture, out var v))
            return v;
        return allowNull ? 0f : float.NaN;
    }

    static int ExtractInt(string src, string keyStart, string keyEnd, bool allowNull = false)
    {
        int i = src.IndexOf(keyStart);
        if (i < 0) return 0;
        i += keyStart.Length;
        int j = src.IndexOf(keyEnd, i);
        if (j < 0) j = src.Length - 1;
        string seg = src.Substring(i, Mathf.Max(0, j - i));
        int k = 0;
        while (k < seg.Length && "-0123456789".IndexOf(seg[k]) < 0) k++;
        int k2 = k;
        while (k2 < seg.Length && "-0123456789".IndexOf(seg[k2]) >= 0) k2++;
        if (k2 <= k) return allowNull ? 0 : 0;
        if (int.TryParse(seg.Substring(k, k2 - k), out var v)) return v;
        return allowNull ? 0 : 0;
    }

    static string ExtractString(string src, string keyStart, string keyEnd)
    {
        int i = src.IndexOf(keyStart);
        if (i < 0) return null;
        i += keyStart.Length;
        int j = src.IndexOf(keyEnd, i);
        if (j < 0) return null;
        return src.Substring(i, j - i);
    }

    static string FormatHMS(int seconds)
    {
        int h = seconds / 3600;
        int m = (seconds % 3600) / 60;
        return h > 0 ? $"{h}h {m}m" : $"{m}m";
    }
}
