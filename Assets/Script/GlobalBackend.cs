using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(-1000)]
public class GlobalBackend : MonoBehaviour
{
    public static GlobalBackend I { get; private set; }

    [Header("Settings Asset")]
    public BackendSettings settings;

    [Header("Overrides (optional)")]
    [Tooltip("ถ้าเปิด จะอ่าน PlayerPrefs(\"backend.base\") ทุกครั้งที่ Start/OnEnable")]
    public bool allowPlayerPrefsOverride = true;

    void Awake()
    {
        if (I != null && I != this) { Destroy(gameObject); return; }
        I = this;
        DontDestroyOnLoad(gameObject);

        // auto-load จาก Resources ถ้ายังไม่อ้างอิง
        if (settings == null)
        {
            settings = Resources.Load<BackendSettings>("BackendSettings");
        }
    }

    public string BaseUrl => settings ? settings.ResolveBase() : "";

    public string Url(string endpoint) => settings ? settings.BuildUrl(endpoint) : endpoint;

    public string DefaultPrinterId => settings ? settings.defaultPrinterId : "";

    /// <summary>คืน headers พร้อม Authorization ตาม scheme</summary>
    public Dictionary<string, string> BuildAuthHeaders()
    {
        var headers = new Dictionary<string, string>();
        if (settings == null) return headers;

        switch (settings.authScheme)
        {
            case AuthScheme.None:
                break;
            case AuthScheme.Bearer:
                if (!string.IsNullOrEmpty(settings.token))
                    headers["Authorization"] = "Bearer " + settings.token;
                break;
            case AuthScheme.XAuth:
                if (!string.IsNullOrEmpty(settings.token))
                    headers["X-Auth"] = settings.token;
                break;
            case AuthScheme.Admin:
                if (!string.IsNullOrEmpty(settings.adminToken))
                    headers["X-Admin-Token"] = settings.adminToken;
                break;
        }
        return headers;
    }
}
