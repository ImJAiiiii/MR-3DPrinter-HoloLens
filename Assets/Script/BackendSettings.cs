using UnityEngine;

public enum AuthScheme { None, Bearer, XAuth, Admin }

[CreateAssetMenu(fileName = "BackendSettings", menuName = "App/Backend Settings")]
public class BackendSettings : ScriptableObject
{
    [Header("Backend")]
    public string backendBase = "http://127.0.0.1:8001";
    public string defaultPrinterId = "prusa-core-one";

    [Header("Auth")]
    public AuthScheme authScheme = AuthScheme.XAuth;
    public string token = "";
    public string adminToken = "";

    [Header("Common Endpoints")]
    public string pauseEndpoint = "/cmd/pause";
    public string historyList = "/history/my";
    public string presignEndpoint = "/storage/presign?object_key=";

    public string ResolveBase()
    {
        var pp = PlayerPrefs.GetString("backend.base", "").Trim();
        return string.IsNullOrEmpty(pp) ? backendBase.TrimEnd('/') : pp.TrimEnd('/');
    }

    public string BuildUrl(string endpoint)
    {
        if (string.IsNullOrEmpty(endpoint)) return ResolveBase();
        if (!endpoint.StartsWith("/")) endpoint = "/" + endpoint;
        return ResolveBase() + endpoint;
    }
}
