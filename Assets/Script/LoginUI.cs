using System;
using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

#region DTOs
[Serializable] class LoginIn { public string employee_id; }
[Serializable] class User { public string employee_id; public string name; public string email; }

[Serializable]
class LoginOut
{
    public string access_token;
    public string token;
    public string refresh_token;
    public string token_type;
    public bool needs_confirm;
    public User user;
}

[Serializable] class RefreshIn { public string refresh_token; }
[Serializable] class RefreshOk { public string access_token; public string token_type; }
#endregion

public class LoginUI : MonoBehaviour
{
    public static string TokenGlobal;
    public static string TokenTypeGlobal = "Bearer";
    public static event System.Action<string> OnTokenChanged;

    [Header("Behavior")]
    [SerializeField] bool logoutOnStart = true;

    [Header("UI Refs")]
    [SerializeField] TMP_InputField inputEN;
    [SerializeField] TMP_Text userLabel;
    [SerializeField] GameObject loginPanel;
    [SerializeField] GameObject mainPanel;
    [SerializeField] TMP_Text errorLabel;

    private TouchScreenKeyboard keyboard;
    string accessToken;
    string refreshToken;

    float T() => Time.realtimeSinceStartup;

    void Awake()
    {
        if (!inputEN) inputEN = GetComponentInChildren<TMP_InputField>(true);

        // ✅ กำหนดให้รับเฉพาะตัวเลข
        if (inputEN)
        {
            inputEN.lineType = TMP_InputField.LineType.SingleLine;
            inputEN.contentType = TMP_InputField.ContentType.IntegerNumber;
            inputEN.shouldHideMobileInput = true;
            inputEN.onValidateInput += (string text, int charIndex, char addedChar) =>
                char.IsDigit(addedChar) ? addedChar : '\0';
        }
    }

    void Start()
    {
        if (logoutOnStart)
        {
            HardLogoutAndBroadcast();
            ShowLogin();
            return;
        }

        if (errorLabel) errorLabel.text = "";

        accessToken = PlayerPrefs.GetString("auth.token", "");
        refreshToken = PlayerPrefs.GetString("auth.refresh_token", "");

        if (!string.IsNullOrEmpty(accessToken))
        {
            TokenGlobal = accessToken;
            if (GlobalBackend.I && GlobalBackend.I.settings)
                GlobalBackend.I.settings.token = accessToken;
            OnTokenChanged?.Invoke(accessToken);
            StartCoroutine(TryLoadMeOrRefresh());
        }
        else if (!string.IsNullOrEmpty(refreshToken))
        {
            StartCoroutine(RefreshThenLoad(refreshToken));
        }
        else
        {
            ShowLogin();
        }
    }

    // ==================== OPEN SYSTEM KEYBOARD ====================
    public void OpenSystemKeyboard()
    {
        if (!inputEN)
        {
            Debug.LogWarning("[LoginUI] TMP_InputField (inputEN) is not assigned.");
            return;
        }

#if UNITY_WSA && !UNITY_EDITOR
        inputEN.ActivateInputField();
        keyboard = TouchScreenKeyboard.Open(
            "",
            TouchScreenKeyboardType.NumberPad,
            false, false, false, false,
            inputEN.placeholder is TextMeshProUGUI p ? p.text : ""
        );
#else
        inputEN.ActivateInputField(); // ใน Editor ใช้คีย์บอร์ดจริง
        Debug.Log("[LoginUI] Editor/PC: System keyboard not available.");
#endif
    }

    void Update()
    {
#if UNITY_WSA && !UNITY_EDITOR
        if (keyboard != null)
        {
            // ❌ อย่า sync keyboard.text เข้า TMP_InputField (จะทำให้เลขเบิ้ล)
            if (keyboard.status == TouchScreenKeyboard.Status.Done ||
                keyboard.status == TouchScreenKeyboard.Status.Canceled)
            {
                if (inputEN) inputEN.DeactivateInputField();
                keyboard = null;
            }
        }
#endif
    }

    // ==================== LOGIN ====================
    public void OnLoginClicked()
    {
        var en = inputEN ? inputEN.text.Trim() : "";
        if (string.IsNullOrEmpty(en))
        {
            SetError("Please enter your EN before logging in.");
            return;
        }
        if (en.StartsWith("EN", StringComparison.OrdinalIgnoreCase)) en = en.Substring(2);
        ClearError();
        StartCoroutine(LoginRoutine(en));
    }

    IEnumerator LoginRoutine(string emp)
    {
        float t0 = T();
        var body = JsonUtility.ToJson(new LoginIn { employee_id = emp });
        var url = GlobalBackend.I.Url("/auth/login");

        using (var req = new UnityWebRequest(url, "POST"))
        {
            req.timeout = 12;
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Accept", "application/json");

            Debug.Log($"[LoginUI] POST {url} emp={emp} t+{T() - t0:0.000}s");
            yield return req.SendWebRequest();
            Debug.Log($"[LoginUI] RESP login {req.responseCode} t+{T() - t0:0.000}s");

            if (req.result != UnityWebRequest.Result.Success || req.responseCode >= 400)
            {
                Debug.LogError($"Login failed [{req.responseCode}] :: {req.error} :: {req.downloadHandler.text}");
                SetError("Login failed. Please check your EN and try again.");
                yield break;
            }

            var data = JsonUtility.FromJson<LoginOut>(req.downloadHandler.text);
            accessToken = !string.IsNullOrEmpty(data.access_token) ? data.access_token : data.token;
            refreshToken = data.refresh_token;

            var ttype = string.IsNullOrEmpty(data.token_type) ? "Bearer" : data.token_type;
            TokenTypeGlobal = char.ToUpper(ttype[0]) + ttype.Substring(1).ToLower();

            PlayerPrefs.SetString("auth.token", accessToken);
            PlayerPrefs.SetString("auth.refresh_token", refreshToken);
            PlayerPrefs.Save();

            TokenGlobal = accessToken;
            if (GlobalBackend.I && GlobalBackend.I.settings)
                GlobalBackend.I.settings.token = accessToken;
            OnTokenChanged?.Invoke(accessToken);

            var store = FindObjectOfType<CustomStoreUI>(true);
            if (store) store.ReloadNow();

            ShowMain(data.user.name, data.user.employee_id);
        }
    }

    IEnumerator LoadUserProfile()
    {
        float t0 = T();
        var url = GlobalBackend.I.Url("/auth/me");

        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = 8;
            AttachAuth(req);

            Debug.Log($"[LoginUI] GET {url} t+{T() - t0:0.000}s");
            yield return req.SendWebRequest();
            Debug.Log($"[LoginUI] RESP /auth/me {req.responseCode} t+{T() - t0:0.000}s");

            if (req.result == UnityWebRequest.Result.Success && req.responseCode < 400)
            {
                var user = JsonUtility.FromJson<User>(req.downloadHandler.text);
                ShowMain(user.name, user.employee_id);
            }
            else if (req.responseCode == 401 && !string.IsNullOrEmpty(refreshToken))
            {
                yield return RefreshThenLoad(refreshToken);
            }
            else
            {
                Debug.LogError($"Load profile failed [{req.responseCode}] :: {req.error} :: {req.downloadHandler.text}");
                HardLogoutAndBroadcast();
                ShowLogin();
            }
        }
    }

    IEnumerator TryLoadMeOrRefresh()
    {
        yield return LoadUserProfile();
    }

    IEnumerator RefreshThenLoad(string rt)
    {
        var body = JsonUtility.ToJson(new RefreshIn { refresh_token = rt });
        var url = GlobalBackend.I.Url("/auth/refresh");

        using (var req = new UnityWebRequest(url, "POST"))
        {
            req.timeout = 12;
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Accept", "application/json");

            Debug.Log("[LoginUI] POST /auth/refresh");
            yield return req.SendWebRequest();
            Debug.Log($"[LoginUI] RESP /auth/refresh {req.responseCode}");

            if (req.result != UnityWebRequest.Result.Success || req.responseCode >= 400)
            {
                Debug.LogError($"Refresh failed [{req.responseCode}] :: {req.error} :: {req.downloadHandler.text}");
                HardLogoutAndBroadcast();
                ShowLogin();
                yield break;
            }

            var ok = JsonUtility.FromJson<RefreshOk>(req.downloadHandler.text);
            accessToken = ok.access_token;
            if (!string.IsNullOrEmpty(ok.token_type))
                TokenTypeGlobal = ok.token_type;

            PlayerPrefs.SetString("auth.token", accessToken);
            PlayerPrefs.Save();

            TokenGlobal = accessToken;
            if (GlobalBackend.I && GlobalBackend.I.settings)
                GlobalBackend.I.settings.token = accessToken;
            OnTokenChanged?.Invoke(accessToken);

            var store = FindObjectOfType<CustomStoreUI>(true);
            if (store) store.ReloadNow();

            yield return LoadUserProfile();
        }
    }

    public void OnLogoutClicked()
    {
        HardLogoutAndBroadcast();
        ShowLogin();
    }

    void HardLogoutAndBroadcast()
    {
        PlayerPrefs.DeleteKey("auth.token");
        PlayerPrefs.DeleteKey("auth.refresh_token");
        PlayerPrefs.Save();

        accessToken = null;
        refreshToken = null;
        TokenGlobal = null;
        TokenTypeGlobal = "Bearer";

        if (GlobalBackend.I && GlobalBackend.I.settings)
            GlobalBackend.I.settings.token = "";

        OnTokenChanged?.Invoke(null);
    }

    void AttachAuth(UnityWebRequest req)
    {
        if (string.IsNullOrEmpty(accessToken)) return;
        req.SetRequestHeader("Authorization", "Bearer " + accessToken);
        req.SetRequestHeader("X-Auth", accessToken);
        req.SetRequestHeader("X-Access-Token", accessToken);
    }

    TMP_Text ResolveUserLabel()
    {
        if (userLabel) return userLabel;
        foreach (var t in GameObject.FindObjectsOfType<TMP_Text>(true))
        {
            var n = t.name.ToLowerInvariant();
            if (n.Contains("user") || n.Contains("signed")) return t;
        }
        return null;
    }

    void ShowLogin()
    {
        if (loginPanel) loginPanel.SetActive(true);
        if (mainPanel) mainPanel.SetActive(false);

        var lbl = ResolveUserLabel();
        if (lbl) lbl.text = "Not signed in";
        ClearError();
    }

    void ShowMain(string name, string en)
    {
        if (loginPanel) loginPanel.SetActive(false);
        if (mainPanel) mainPanel.SetActive(true);

        var lbl = ResolveUserLabel();
        if (lbl) lbl.text = $"Signed in as {name} (EN {en})";
        ClearError();
    }

    void SetError(string msg)
    {
        if (!errorLabel) return;
        errorLabel.text = msg ?? "Unknown error";
        errorLabel.color = Color.red;
    }

    void ClearError()
    {
        if (!errorLabel) return;
        errorLabel.text = "";
    }
}
