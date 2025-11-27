using MixedReality.Toolkit.UX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

[Serializable]
class EnqueueReqWebLike
{
    public string name;
    public string source;
    public string thumb;        // URL พร้อมใช้ (ไม่ใช่ key)
    public string gcode_key;
    public string original_key; // optional
    public int? time_min;       // optional
    public string time_text;    // optional
    public float? filament_g;   // optional
    public string model;        // optional
    public string material;     // optional
}

[Serializable] class StorageItem { public string object_key; public string content_type; public long size; public string owner; public string uploaded_at; }
[Serializable] class StorageItem2 { public string key; public string contentType; public long size; public string owner; public string uploadedAt; }
[Serializable] class StorageListA { public List<StorageItem> items; }
[Serializable] class StorageListB { public List<StorageItem> data; }
[Serializable] class StorageTopArray { public StorageItem[] items; }
[Serializable] class StorageOkA { public bool ok; public List<StorageItem> items; }
[Serializable] class StorageOkB { public bool ok; public StorageListA data; }
[Serializable] class S3ListA { public List<StorageItem2> items; }
[Serializable] class S3ListB { public List<StorageItem2> data; }
[Serializable] class S3TopArray { public StorageItem2[] items; }

// ==== catalog schema (ใหม่) ====
[Serializable] class CatalogUploader { public string employee_id; public string name; public string email; }
[Serializable]
class CatalogItem
{
    public string object_key;     // .gcode
    public string name;           // display
    public string thumb;          // preview key (*.preview.png) หรือ URL ถ้า with_urls=1
    public string json_key;       // manifest
    public CatalogUploader uploader;
    public long size;
    public string uploaded_at;
}
[Serializable] class CatalogResp { public bool ok; public List<CatalogItem> items; }

[Serializable] class UrlWrap { public string url; }
[Serializable] class PartMeta { public string name; public int time_min; public string infill; public string material; public string owner; }

public class CustomStoreUI : MonoBehaviour
{
    [Header("Backend (Global)")]
    [SerializeField] string listEndpointOverride = "";   // เว้นว่าง → /api/storage/catalog
    [SerializeField] string presignEndpointOverride = ""; // เว้นว่าง → settings.presignEndpoint (/api/storage/presign?object_key=)

    [Header("Auth")]
    [SerializeField] bool requireAuth = true;

    [Header("Machines")]
    [SerializeField] bool autoDetectMachines = true;
    [SerializeField] bool includeAllCategory = true;
    [SerializeField] string allLabel = "All";
    [SerializeField] string[] machines = new string[] { "Hontech", "Delta" };

    [Header("Search (MRTK)")]
    [SerializeField] MRTKTMPInputField searchInputMrtk;
    [SerializeField] PressableButton searchBtnMrtk;

    [Header("Machine List (Left)")]
    [SerializeField] Transform machineListParent;
    [SerializeField] GameObject machineBtnPrefab;

    [Header("Grid (Center)")]
    [SerializeField] Transform gridParent;
    [SerializeField] GameObject cardPrefab;             // ต้องมี RawImage + TMP_Texts
    [SerializeField] string cardImageName = "RawImage";
    [SerializeField] bool fillImage = true;

    [Header("Preview Panel (Right)")]
    [SerializeField] RectTransform previewPanel;
    [SerializeField] RawImage previewImage;
    [SerializeField] TMP_Text txtName, txtOwner, txtInfill, txtMaterial, txtTime;
    [SerializeField] PressableButton btnConfirmMrtk;

    [Header("Preview Animation")]
    [SerializeField] bool previewStartsHidden = true;
    [SerializeField] float previewAnimTime = 0.25f;
    [SerializeField] Vector2 previewHiddenOffset = new Vector2(420f, 0f);

    [Header("Card title formatting")]
    [SerializeField] int titleMaxChars = 22;
    [SerializeField] bool titleSingleLine = true;
    [SerializeField] bool dropCommonSuffixes = true;

    [Header("Printing target")]
    [SerializeField] string printerIdOverride = ""; // เว้นว่าง → DefaultPrinterId

    [Header("Toast")]
    [SerializeField] TMP_Text toastText;
    [SerializeField] float toastSeconds = 2.0f;

    // --- Scroll Buttons ---
    [Header("Scroll Buttons")]
    [SerializeField] ScrollRect scroll;
    [SerializeField] PressableButton btnScrollUp;
    [SerializeField] PressableButton btnScrollDown;
    [SerializeField, Range(0.05f, 1f)] float stepByViewport = 0.8f;
    [SerializeField] float smoothTime = 0.12f;
    Coroutine _scrollCo;

    [Header("Category Visuals")]
    [SerializeField] string backplateObjectName = "Backplate";
    [SerializeField] Material backplateMatNormal, backplateMatSelected;

    // ---------- Internal ----------
    class Part
    {
        public string id;
        public string gcode_key;
        public string preview_png; // key (ไม่ใช่ URL)
        public string meta_json;
        public string owner;
        public PartMeta meta;
    }

    string currentMachine = "__ALL__";
    readonly List<Part> _parts = new();
    Part _selected;
    bool _initialLoaded;

    Vector2 previewShownPos;
    CanvasGroup previewCg;
    Coroutine previewAnimCo, toastCo;
    readonly List<GameObject> _categoryBtns = new();
    readonly Dictionary<string, TMP_Text> _ownerLabelById = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TMP_Text> _titleLabelById = new(StringComparer.OrdinalIgnoreCase);

    // ===================== Unity =====================
    void Awake()
    {
        if (previewPanel)
        {
            previewCg = previewPanel.GetComponent<CanvasGroup>() ?? previewPanel.gameObject.AddComponent<CanvasGroup>();
            previewShownPos = previewPanel.anchoredPosition;
            if (previewStartsHidden) HidePreviewPanelImmediate();
        }
    }

    void OnEnable()
    {
        if (searchBtnMrtk) searchBtnMrtk.OnClicked.AddListener(OnSearchClicked);
        if (btnConfirmMrtk) btnConfirmMrtk.OnClicked.AddListener(() =>
        {
            if (_selected != null) StartCoroutine(QueuePrintWebLike(_selected.gcode_key, _selected.id, PrinterId));
        });

        if (btnScrollUp) btnScrollUp.OnClicked.AddListener(OnScrollUp);
        if (btnScrollDown) btnScrollDown.OnClicked.AddListener(OnScrollDown);

        LoginUI.OnTokenChanged += HandleTokenChanged;

        BuildMachineButtons();
        currentMachine = "__ALL__";
        ApplyCategorySelectionVisuals();

        _initialLoaded = false;
        StartCoroutine(EnsureInitialLoad());
    }

    void OnDisable()
    {
        if (searchBtnMrtk) searchBtnMrtk.OnClicked.RemoveAllListeners();
        if (btnConfirmMrtk) btnConfirmMrtk.OnClicked.RemoveAllListeners();
        if (btnScrollUp) btnScrollUp.OnClicked.RemoveAllListeners();
        if (btnScrollDown) btnScrollDown.OnClicked.RemoveAllListeners();
        LoginUI.OnTokenChanged -= HandleTokenChanged;
    }

    // ===================== Helpers: Global =====================
    string ListEndpoint => string.IsNullOrEmpty(listEndpointOverride) ? "/api/storage/catalog" : listEndpointOverride;

    string PresignEndpoint =>
        string.IsNullOrEmpty(presignEndpointOverride)
            ? (GlobalBackend.I?.settings?.presignEndpoint ?? "/api/storage/presign?object_key=")
            : presignEndpointOverride;

    string PrinterId => string.IsNullOrEmpty(printerIdOverride)
            ? (GlobalBackend.I?.DefaultPrinterId ?? "prusa-core-one")
            : printerIdOverride;

    Dictionary<string, string> AuthHeaders =>
        GlobalBackend.I != null ? GlobalBackend.I.BuildAuthHeaders() : new Dictionary<string, string>();

    // ===================== Token Flow =====================
    void HandleTokenChanged(string tok)
    {
        if (!string.IsNullOrEmpty(tok))
        {
            Debug.Log("[Store] Token changed -> reload parts");
            ReloadNow();
        }
    }

    IEnumerator EnsureInitialLoad()
    {
        if (requireAuth && (GlobalBackend.I == null || string.IsNullOrEmpty(GlobalBackend.I.settings?.token)))
        {
            Debug.Log("[Store] Waiting for token... (won't load yet)");
            yield break;
        }
        StartCoroutine(LoadParts(currentMachine, GetSearch()));
    }

    public void ReloadNow()
    {
        StopAllCoroutines();
        StartCoroutine(LoadParts(currentMachine, GetSearch()));
    }

    // ===================== UI: Machines & Search =====================
    void OnSearchClicked() => StartCoroutine(LoadParts(currentMachine, GetSearch()));
    string GetSearch() => (searchInputMrtk ? (searchInputMrtk.text?.Trim() ?? "") : "");

    void BuildMachineButtons()
    {
        foreach (Transform c in machineListParent) Destroy(c.gameObject);
        _categoryBtns.Clear();

        if (includeAllCategory)
        {
            var goAll = Instantiate(machineBtnPrefab, machineListParent);
            _categoryBtns.Add(goAll);
            goAll.GetComponentInChildren<TMP_Text>(true).text = allLabel;
            goAll.GetComponentInChildren<PressableButton>(true).OnClicked.AddListener(() => OnSelectMachine("__ALL__"));
        }

        foreach (var m in machines)
        {
            var go = Instantiate(machineBtnPrefab, machineListParent);
            _categoryBtns.Add(go);
            go.GetComponentInChildren<TMP_Text>(true).text = m;
            go.GetComponentInChildren<PressableButton>(true).OnClicked.AddListener(() => OnSelectMachine(m));
        }
    }

    void OnSelectMachine(string m)
    {
        currentMachine = m; _selected = null; ClearPreview(); ApplyCategorySelectionVisuals();
        StartCoroutine(LoadParts(currentMachine, GetSearch()));
    }

    void ApplyCategorySelectionVisuals()
    {
        foreach (var go in _categoryBtns)
        {
            if (!go) continue;
            bool selected = false;
            var label = go.GetComponentInChildren<TMP_Text>(true);
            if (label)
            {
                var txt = label.text;
                selected = currentMachine == "__ALL__"
                    ? string.Equals(txt, allLabel, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(txt, currentMachine, StringComparison.OrdinalIgnoreCase);
            }
            SetCategoryBackplate(go.transform, selected);
        }
    }

    void SetCategoryBackplate(Transform root, bool selected)
    {
        if (!root) return;
        var bp = FindNamedChild(root, backplateObjectName);
        if (!bp) return;

        var g = bp.GetComponent<Graphic>();
        if (g) { g.material = selected ? backplateMatSelected : backplateMatNormal; g.SetMaterialDirty(); return; }
        var r = bp.GetComponent<Renderer>();
        if (r) r.sharedMaterial = selected ? backplateMatSelected : backplateMatNormal;
    }

    Transform FindNamedChild(Transform root, string nameWanted)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (string.Equals(t.name, nameWanted, StringComparison.OrdinalIgnoreCase)) return t;
        return null;
    }

    // ===================== Networking Helpers =====================
    void AddAuth(UnityWebRequest req)
    {
        if (!requireAuth) return;
        foreach (var kv in AuthHeaders) req.SetRequestHeader(kv.Key, kv.Value);
    }

    List<StorageItem> Map2(IEnumerable<StorageItem2> src)
    {
        var list = new List<StorageItem>();
        if (src == null) return list;
        foreach (var s in src)
        {
            if (s == null) continue;
            list.Add(new StorageItem { object_key = s.key, content_type = s.contentType, size = s.size, owner = s.owner, uploaded_at = s.uploadedAt });
        }
        return list;
    }

    List<StorageItem> ParseStorageList(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        if (json.Length > 0 && json[0] == '<') { Debug.LogError("[Store] XML received (S3 direct?)."); return null; }

        if (json[0] == '[')
        {
            try { var wrapped = "{\"items\":" + json + "}"; var top = JsonUtility.FromJson<StorageTopArray>(wrapped); if (top?.items != null) return new List<StorageItem>(top.items); } catch { }
            try { var wrappedS3 = "{\"items\":" + json + "}"; var top2 = JsonUtility.FromJson<S3TopArray>(wrappedS3); var map = top2?.items != null ? Map2(top2.items) : null; if (map != null) return map; } catch { }
        }
        try { var a = JsonUtility.FromJson<StorageListA>(json); if (a?.items != null) return a.items; } catch { }
        try { var b = JsonUtility.FromJson<StorageListB>(json); if (b?.data != null) return b.data; } catch { }
        try { var okA = JsonUtility.FromJson<StorageOkA>(json); if (okA != null && okA.ok && okA.items != null) return okA.items; } catch { }
        try { var okB = JsonUtility.FromJson<StorageOkB>(json); if (okB != null && okB.ok && okB.data?.items != null) return okB.data.items; } catch { }
        try { var s3a = JsonUtility.FromJson<S3ListA>(json); var m1 = Map2(s3a?.items); if (m1 != null && m1.Count > 0) return m1; } catch { }
        try { var s3b = JsonUtility.FromJson<S3ListB>(json); var m2 = Map2(s3b?.data); if (m2 != null && m2.Count > 0) return m2; } catch { }

        try { var single = JsonUtility.FromJson<StorageItem>(json); if (!string.IsNullOrEmpty(single?.object_key)) return new List<StorageItem> { single }; } catch { }
        try { var single2 = JsonUtility.FromJson<StorageItem2>(json); if (!string.IsNullOrEmpty(single2?.key)) return Map2(new[] { single2 }); } catch { }
        return null;
    }

    // ===================== Load & Build Cards =====================
    IEnumerator LoadParts(string machine, string search)
    {
        if (!gridParent || !cardPrefab)
        {
            Debug.LogError("[Store] gridParent/cardPrefab not set.");
            yield break;
        }

        foreach (Transform c in gridParent) Destroy(c.gameObject);
        _ownerLabelById.Clear(); _titleLabelById.Clear(); _parts.Clear();

        var qs = new List<string>();
        if (!string.Equals(currentMachine, "__ALL__", StringComparison.OrdinalIgnoreCase))
            qs.Add("model=" + UnityWebRequest.EscapeURL(currentMachine));
        if (!string.IsNullOrEmpty(search))
            qs.Add("q=" + UnityWebRequest.EscapeURL(search));
        qs.Add("with_urls=0"); // จะ presign เอง

        string url = GlobalBackend.I.Url(ListEndpoint + (qs.Count > 0 ? "?" + string.Join("&", qs) : ""));
        string bodyText;

        using (var req = UnityWebRequest.Get(url))
        {
            AddAuth(req);
            req.timeout = 15;
            Debug.Log("[Store] GET " + url);
            yield return req.SendWebRequest();
            bodyText = req.downloadHandler != null ? req.downloadHandler.text : "";

#if UNITY_2020_2_OR_NEWER
            bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 400);
#else
            bool ok = (!req.isHttpError && !req.isNetworkError);
#endif
            if (!ok)
            {
                if (req.responseCode == 401) { Debug.LogWarning("[Store] 401 Not authenticated"); yield break; }
                Debug.LogError($"[Store] list failed. body: {bodyText}");
                yield break;
            }
        }

        CatalogResp cat = null;
        try { cat = JsonUtility.FromJson<CatalogResp>(bodyText); } catch { }
        if (cat != null && cat.ok && cat.items != null)
        {
            if (autoDetectMachines && string.Equals(currentMachine, "__ALL__", StringComparison.OrdinalIgnoreCase))
            {
                var detected = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var it in cat.items)
                {
                    var k = it?.object_key; if (string.IsNullOrEmpty(k)) continue;
                    if (!k.StartsWith("catalog/", StringComparison.OrdinalIgnoreCase)) continue;
                    var seg = k.Split('/');
                    if (seg.Length >= 2) detected.Add(seg[1]);
                }
                if (detected.Count > 0)
                {
                    bool changed = machines.Length != detected.Count || !detected.All(m => machines.Contains(m, StringComparer.OrdinalIgnoreCase));
                    if (changed) { machines = detected.ToArray(); BuildMachineButtons(); ApplyCategorySelectionVisuals(); }
                }
            }

            if (!_initialLoaded) { _initialLoaded = true; currentMachine = "__ALL__"; ApplyCategorySelectionVisuals(); }

            IEnumerable<CatalogItem> filtered = cat.items.Where(it => it != null && !string.IsNullOrEmpty(it.object_key));
            if (!string.Equals(currentMachine, "__ALL__", StringComparison.OrdinalIgnoreCase))
                filtered = filtered.Where(it => it.object_key.StartsWith($"catalog/{currentMachine}/", StringComparison.OrdinalIgnoreCase));

            foreach (var it in filtered.OrderBy(it => it.name ?? it.object_key))
            {
                var p = new Part
                {
                    id = it.name ?? FolderName(it.object_key),
                    gcode_key = it.object_key,
                    preview_png = !string.IsNullOrEmpty(it.thumb) ? it.thumb : BuildPreviewKeyFromGcode(it.object_key),
                    meta_json = it.json_key,
                    owner = it.uploader != null
                                    ? (!string.IsNullOrEmpty(it.uploader.name) ? it.uploader.name : it.uploader.employee_id)
                                    : null
                };

                _parts.Add(p);
                var go = Instantiate(cardPrefab, gridParent);
                go.name = p.id;
                SetCardTexts(go.transform, p);

                if (!string.IsNullOrEmpty(p.preview_png))
                    StartCoroutine(LoadTextureViaPresign(p.preview_png, tex => SetPreviewOnCard(go, tex)));

                if (!string.IsNullOrEmpty(p.meta_json))
                {
                    var pid = p.id;
                    StartCoroutine(LoadMetaViaPresign(p.meta_json, meta =>
                    {
                        p.meta = meta;
                        if (_titleLabelById.TryGetValue(pid, out var t)) t.text = MakeDisplayTitle(meta?.name ?? pid);
                        if (_ownerLabelById.TryGetValue(pid, out var u)) u.text = meta?.owner ?? p.owner ?? "-";
                        if (_selected != null && _selected.id == pid) FillPreviewFrom(p);
                    }));
                }

                var pbtn = go.GetComponentInChildren<PressableButton>(true);
                if (pbtn) pbtn.OnClicked.AddListener(() => ShowPreview(p));
            }
            yield break;
        }

        var items = ParseStorageList(bodyText);
        if (items == null) { Debug.LogWarning("[Store] unknown schema or empty list."); yield break; }

        if (autoDetectMachines && string.Equals(currentMachine, "__ALL__", StringComparison.OrdinalIgnoreCase))
        {
            var detected = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in items)
            {
                var k = it?.object_key; if (string.IsNullOrEmpty(k)) continue;
                if (!k.StartsWith("catalog/", StringComparison.OrdinalIgnoreCase)) continue;
                var seg = k.Split('/');
                if (seg.Length >= 2) detected.Add(seg[1]);
            }
            if (detected.Count > 0)
            {
                bool changed = machines.Length != detected.Count || !detected.All(m => machines.Contains(m, StringComparer.OrdinalIgnoreCase));
                if (changed) { machines = detected.ToArray(); BuildMachineButtons(); ApplyCategorySelectionVisuals(); }
            }
        }

        if (!_initialLoaded) { _initialLoaded = true; currentMachine = "__ALL__"; ApplyCategorySelectionVisuals(); }

        IEnumerable<StorageItem> filtered2 = currentMachine == "__ALL__"
            ? items.Where(it => it != null && it.object_key != null && it.object_key.StartsWith("catalog/"))
            : items.Where(it => it != null && it.object_key != null && it.object_key.StartsWith($"catalog/{currentMachine}/"));

        var byBase = new Dictionary<string, Part>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in filtered2)
        {
            var key = it.object_key; var lower = key.ToLowerInvariant();
            var baseName = FolderName(key);

            if (!byBase.TryGetValue(baseName, out var p))
                byBase[baseName] = p = new Part { id = baseName, owner = it.owner };

            if (lower.EndsWith(".gcode") || lower.EndsWith(".gco") || lower.EndsWith(".gc")) p.gcode_key = key;
            else if (lower.EndsWith(".png") || lower.EndsWith(".jpg") || lower.EndsWith(".jpeg"))
            {
                if (p.preview_png == null || lower.Contains("preview"))
                    p.preview_png = key;
            }
            else if (lower.EndsWith(".json")) p.meta_json = key;
        }

        string s = (search ?? "").ToLowerInvariant();
        foreach (var p in byBase.Values.OrderBy(v => v.id))
        {
            if (!string.IsNullOrEmpty(s) && p.id.ToLowerInvariant().IndexOf(s, StringComparison.Ordinal) < 0) continue;

            if (string.IsNullOrEmpty(p.preview_png) && !string.IsNullOrEmpty(p.gcode_key))
                p.preview_png = BuildPreviewKeyFromGcode(p.gcode_key);

            _parts.Add(p);
            var go = Instantiate(cardPrefab, gridParent);
            go.name = p.id;
            SetCardTexts(go.transform, p);

            if (!string.IsNullOrEmpty(p.preview_png))
                StartCoroutine(LoadTextureViaPresign(p.preview_png, tex => SetPreviewOnCard(go, tex)));

            if (!string.IsNullOrEmpty(p.meta_json))
            {
                var pid = p.id;
                StartCoroutine(LoadMetaViaPresign(p.meta_json, meta =>
                {
                    p.meta = meta;
                    if (_titleLabelById.TryGetValue(pid, out var t)) t.text = MakeDisplayTitle(meta?.name ?? pid);
                    if (_ownerLabelById.TryGetValue(pid, out var u)) u.text = meta?.owner ?? p.owner ?? "-";
                    if (_selected != null && _selected.id == pid) FillPreviewFrom(p);
                }));
            }

            var pbtn = go.GetComponentInChildren<PressableButton>(true);
            if (pbtn) pbtn.OnClicked.AddListener(() => ShowPreview(p));
        }
    }

    string FolderName(string key)
    {
        var parts = key.Split('/');
        return parts.Length >= 3 ? parts[parts.Length - 2] : System.IO.Path.GetFileNameWithoutExtension(key);
    }

    // ===================== Preview =====================
    void ShowPreview(Part p)
    {
        _selected = p;
        FillPreviewFrom(p);

        if (!string.IsNullOrEmpty(p.preview_png))
            StartCoroutine(LoadTextureViaPresign(p.preview_png, tex => { if (previewImage) previewImage.texture = tex; }));

        if (p.meta == null && !string.IsNullOrEmpty(p.meta_json))
            StartCoroutine(LoadMetaViaPresign(p.meta_json, meta => { p.meta = meta; FillPreviewFrom(p); UpdateOwnerLabelOnCard(p); }));

        ShowPreviewPanel(true);
        if (btnConfirmMrtk) btnConfirmMrtk.enabled = !string.IsNullOrEmpty(p.gcode_key);
    }

    void FillPreviewFrom(Part p)
    {
        if (txtName) txtName.text = $"{p.meta?.name ?? p.id}";
        if (txtOwner) txtOwner.text = $"{p.meta?.owner ?? p.owner ?? "-"}";

        string material = p.meta?.material ?? "-";
        string infill = p.meta?.infill ?? "-";
        if (txtInfill) txtInfill.text = $"{material}, {infill}";

        int tmin = p.meta?.time_min ?? 0;
        int h = tmin / 60;
        int m = tmin % 60;
        if (txtTime) txtTime.text = (h > 0) ? $"{h}h {m}m" : $"{m} min";
    }

    void UpdateOwnerLabelOnCard(Part p)
    {
        if (_ownerLabelById.TryGetValue(p.id, out var lbl))
            lbl.text = p.meta?.owner ?? p.owner ?? "-";
        if (_titleLabelById.TryGetValue(p.id, out var tl))
            tl.text = MakeDisplayTitle(p.meta?.name ?? p.id);
    }

    void ClearPreview()
    {
        if (txtName) txtName.text = "Name :";
        if (txtOwner) txtOwner.text = "Owner :";
        if (txtInfill) txtInfill.text = "Infill :";
        if (txtMaterial) txtMaterial.text = "Material :";
        if (txtTime) txtTime.text = "Printing time :";
        if (previewImage) previewImage.texture = null;
        ShowPreviewPanel(false);
        if (btnConfirmMrtk) btnConfirmMrtk.enabled = false;
    }

    // ===================== Presign / Meta / Download =====================
    IEnumerator LoadMetaViaPresign(string s3Key, Action<PartMeta> onDone)
    {
        string api = GlobalBackend.I.Url(PresignEndpoint + UnityWebRequest.EscapeURL(s3Key));
        using var pre = UnityWebRequest.Get(api); AddAuth(pre);
        yield return pre.SendWebRequest();
        if (pre.result != UnityWebRequest.Result.Success) yield break;
        var signed = JsonUtility.FromJson<UrlWrap>(pre.downloadHandler.text).url;

        using var req = UnityWebRequest.Get(signed);
        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success) yield break;

        var meta = JsonUtility.FromJson<PartMeta>(req.downloadHandler.text);
        onDone?.Invoke(meta);
    }

    IEnumerator LoadTextureViaPresign(string s3Key, Action<Texture2D> onDone)
    {
        if (string.IsNullOrEmpty(s3Key)) yield break;

        // 1) ใช้ proxy ของ Backend ก่อนเสมอ  → HoloLens เข้าถึงได้แน่นอน
        string rawUrl = GlobalBackend.I.Url("/api/files/raw?object_key=" + UnityWebRequest.EscapeURL(s3Key));
        using (var texReq1 = UnityWebRequestTexture.GetTexture(rawUrl))
        {
            AddAuth(texReq1);            // แนบ Authorization ให้ BE ดึงจาก MinIO ให้
            texReq1.timeout = 15;
            yield return texReq1.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok1 = (texReq1.result == UnityWebRequest.Result.Success && texReq1.responseCode < 400);
#else
        bool ok1 = (!texReq1.isHttpError && !texReq1.isNetworkError);
#endif
            if (ok1)
            {
                onDone(DownloadHandlerTexture.GetContent(texReq1));
                yield break;
            }
            Debug.LogWarning("Backend proxy failed, try presign. err=" + texReq1.error);
        }

        // 2) คิวรอง: presign → ใช้ได้เมื่อ URL ที่ presign มาเป็น host ที่ HoloLens มองเห็น
        string api = GlobalBackend.I.Url(PresignEndpoint + UnityWebRequest.EscapeURL(s3Key));
        using (var pre = UnityWebRequest.Get(api))
        {
            AddAuth(pre);
            pre.timeout = 10;
            yield return pre.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            bool okPre = (pre.result == UnityWebRequest.Result.Success && pre.responseCode < 400);
#else
        bool okPre = (!pre.isHttpError && !pre.isNetworkError);
#endif
            if (!okPre) yield break;

            var wrap = JsonUtility.FromJson<UrlWrap>(pre.downloadHandler.text);
            string signed = wrap != null ? wrap.url : null;
            if (string.IsNullOrEmpty(signed)) yield break;

            using (var texReq2 = UnityWebRequestTexture.GetTexture(signed))
            {
                texReq2.timeout = 15;
                yield return texReq2.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
                bool ok2 = (texReq2.result == UnityWebRequest.Result.Success && texReq2.responseCode < 400);
#else
            bool ok2 = (!texReq2.isHttpError && !texReq2.isNetworkError);
#endif
                if (ok2)
                    onDone(DownloadHandlerTexture.GetContent(texReq2));
            }
        }
    }

    // -------- Helpers (Web-like) --------

    IEnumerator KeyOrUrlToLoadableUrl(string keyOrUrl, Action<string> onReady)
    {
        if (string.IsNullOrEmpty(keyOrUrl)) { onReady?.Invoke(null); yield break; }
        if (keyOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { onReady?.Invoke(keyOrUrl); yield break; }

        string presignApi = GlobalBackend.I.Url(
            (GlobalBackend.I.settings?.presignEndpoint ?? "/api/storage/presign?object_key=")
            + UnityWebRequest.EscapeURL(keyOrUrl)
        );
        using (var pre = UnityWebRequest.Get(presignApi))
        {
            foreach (var kv in GlobalBackend.I.BuildAuthHeaders()) pre.SetRequestHeader(kv.Key, kv.Value);
            yield return pre.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
            if (pre.result == UnityWebRequest.Result.Success && pre.responseCode < 400)
#else
            if (!pre.isHttpError && !pre.isNetworkError)
#endif
            {
                var url = JsonUtility.FromJson<UrlWrap>(pre.downloadHandler.text)?.url;
                if (!string.IsNullOrEmpty(url)) { onReady?.Invoke(url); yield break; }
            }
        }

        // fallback raw + token
        string rawUrl = GlobalBackend.I.Url("/files/raw?object_key=" + UnityWebRequest.EscapeURL(keyOrUrl));
        string token = GlobalBackend.I?.settings?.token;
        if (!string.IsNullOrEmpty(token)) rawUrl += (rawUrl.Contains("?") ? "&" : "?") + "token=" + UnityWebRequest.EscapeURL(token);
        onReady?.Invoke(rawUrl);
    }

    // ===================== Queue (Web-like payload) =====================
    IEnumerator QueuePrintWebLike(string s3Key, string partId, string machine)
    {
        if (string.IsNullOrEmpty(s3Key)) { ShowToast("ไม่มี gcode_key"); yield break; }
        if (string.IsNullOrEmpty(machine)) machine = PrinterId;

        string safeName = !string.IsNullOrWhiteSpace(partId)
            ? partId.Trim()
            : System.IO.Path.GetFileNameWithoutExtension(s3Key) ?? "Unnamed";

        // 1) เดา preview key แบบ Web (.preview.png) แล้ว fallback *_preview.png
        string previewKey = !string.IsNullOrEmpty(_selected?.preview_png)
            ? _selected.preview_png
            : BuildPreviewKeyFromGcode(s3Key);

        // 2) แปลง key → URL (presign)
        string thumbUrl = null; bool done = false;
        yield return KeyOrUrlToLoadableUrl(previewKey, u => { thumbUrl = u; done = true; });
        if (!done) yield break;

        // 3) payload เทียบเท่าเว็บ
        var payload = new EnqueueReqWebLike
        {
            name = safeName,
            source = s3Key.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase) ? "upload"
                     : s3Key.StartsWith("history/", StringComparison.OrdinalIgnoreCase) ? "history"
                     : "storage",
            thumb = thumbUrl,              // << URL พร้อมใช้
            gcode_key = s3Key,
            original_key = null,
            time_min = _selected?.meta?.time_min,
            time_text = null,
            filament_g = null,
            model = null,
            material = _selected?.meta?.material
        };

        string json = JsonUtility.ToJson(payload, false);

        // ใช้เส้นทางเดียวกับเว็บ: POST /api/print?printer_id=...
        string url = GlobalBackend.I.Url($"/api/print?printer_id={UnityWebRequest.EscapeURL(machine)}");

        using var req = new UnityWebRequest(url, "POST");
        req.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        req.SetRequestHeader("Idempotency-Key", $"reprint:{machine.Trim().ToLowerInvariant()}:{s3Key}");
        AddAuth(req);

        Debug.Log($"POST {url} body={json}");
        yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
        bool ok = (req.result == UnityWebRequest.Result.Success && req.responseCode < 300);
#else
        bool ok = (!req.isHttpError && !req.isNetworkError && req.responseCode < 300);
#endif
        if (ok) ShowToast($"Queued: {safeName}");
        else { Debug.LogError($"QueuePrint failed [{req.responseCode}]: {req.error} :: {req.downloadHandler.text}"); ShowToast("คิวพิมพ์ไม่สำเร็จ"); }
    }

    // ===================== Card & Preview UI helpers =====================
    void SetCardTexts(Transform root, Part p)
    {
        TMP_Text main = null, user = null;
        foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
        {
            var n = t.name.ToLowerInvariant();
            if (main == null && (n.Contains("partname") || n.Contains("title"))) main = t;
            else if (user == null && (n.Contains("user") || n.Contains("owner"))) user = t;
        }
        if (main)
        {
            var title = MakeDisplayTitle(p.id);
            main.text = title; main.alpha = 1f;
            if (main is TextMeshProUGUI tm)
            {
                tm.overflowMode = TextOverflowModes.Ellipsis;
                tm.enableWordWrapping = !titleSingleLine;
                if (!titleSingleLine) tm.maxVisibleLines = 2;
            }
            _titleLabelById[p.id] = main;
        }
        if (user) { user.text = p.owner ?? "-"; user.alpha = 1f; _ownerLabelById[p.id] = user; }
    }

    void SetPreviewOnCard(GameObject card, Texture2D tex)
    {
        RawImage raw = null;
        if (!string.IsNullOrEmpty(cardImageName))
            foreach (var r in card.GetComponentsInChildren<RawImage>(true))
                if (r.name.Equals(cardImageName, StringComparison.OrdinalIgnoreCase)) { raw = r; break; }
        if (!raw)
        {
            float area = -1f;
            foreach (var r in card.GetComponentsInChildren<RawImage>(true))
            {
                float a = Mathf.Abs(r.rectTransform.rect.width * r.rectTransform.rect.height);
                if (a > area) { area = a; raw = r; }
            }
        }
        if (!raw) { Debug.LogWarning("RawImage not found on card"); return; }
        raw.texture = tex; raw.color = Color.white;

        var fitter = raw.GetComponent<AspectRatioFitter>() ?? raw.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectRatio = (float)tex.width / tex.height;
        fitter.aspectMode = fillImage ? AspectRatioFitter.AspectMode.EnvelopeParent
                                      : AspectRatioFitter.AspectMode.FitInParent;
        foreach (var f in raw.GetComponents<AspectRatioFitter>()) if (f != fitter) Destroy(f);
    }

    string MakeDisplayTitle(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "-";
        var s = raw;
        s = s.Replace('_', ' ').Trim();
        if (s.Length > Math.Max(3, titleMaxChars)) s = s.Substring(0, titleMaxChars - 1) + "…";
        return s;
    }

    void ShowPreviewPanel(bool show)
    {
        if (!previewPanel) return;
        if (previewAnimCo != null) StopCoroutine(previewAnimCo);
        previewAnimCo = StartCoroutine(AnimatePreview(show));
    }

    void HidePreviewPanelImmediate()
    {
        if (!previewPanel) return;
        previewPanel.anchoredPosition = previewShownPos + previewHiddenOffset;
        if (previewCg) previewCg.alpha = 0f;
        previewPanel.gameObject.SetActive(false);
    }

    IEnumerator AnimatePreview(bool show)
    {
        previewPanel.gameObject.SetActive(true);
        Vector2 from = previewPanel.anchoredPosition;
        Vector2 to = show ? previewShownPos : (previewShownPos + previewHiddenOffset);
        float a0 = previewCg ? previewCg.alpha : 1f, a1 = show ? 1f : 0f;

        float t = 0f, dur = Mathf.Max(0.01f, previewAnimTime);
        while (t < dur)
        {
            float u = Mathf.SmoothStep(0f, 1f, t / dur);
            previewPanel.anchoredPosition = Vector2.Lerp(from, to, u);
            if (previewCg) previewCg.alpha = Mathf.Lerp(a0, a1, u);
            t += Time.unscaledDeltaTime; yield return null;
        }
        previewPanel.anchoredPosition = to;
        if (previewCg) previewCg.alpha = a1;
        if (!show) previewPanel.gameObject.SetActive(false);
    }

    void ShowToast(string msg)
    {
        Debug.Log(msg);
        if (!toastText) return;
        if (toastCo != null) StopCoroutine(toastCo);
        toastCo = StartCoroutine(ToastRoutine(msg));
    }

    IEnumerator ToastRoutine(string msg)
    {
        toastText.text = msg; toastText.alpha = 1f;
        yield return new WaitForSecondsRealtime(toastSeconds);
        toastText.alpha = 0f;
    }

    // ===== Scroll Button logic =====
    void OnScrollUp() => Nudge(+1);
    void OnScrollDown() => Nudge(-1);

    void Nudge(int dir)
    {
        if (!scroll || !scroll.content || !scroll.viewport) return;

        float vh = ((RectTransform)scroll.viewport).rect.height;
        float ch = scroll.content.rect.height;
        if (ch <= vh + 1f) return;

        float normStep = Mathf.Clamp01((vh * stepByViewport) / Mathf.Max(1f, ch - vh));
        float targetY = Mathf.Clamp01(scroll.normalizedPosition.y + (dir > 0 ? +normStep : -normStep));
        SmoothTo(targetY);
    }

    void SmoothTo(float targetY)
    {
        if (_scrollCo != null) StopCoroutine(_scrollCo);
        _scrollCo = StartCoroutine(SmoothScrollY(targetY));
    }

    IEnumerator SmoothScrollY(float targetY)
    {
        float t = 0f;
        float start = scroll.normalizedPosition.y;
        float dur = Mathf.Max(0.01f, smoothTime);
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / dur);
            scroll.normalizedPosition = new Vector2(0f, Mathf.Lerp(start, targetY, k));
            yield return null;
        }
        scroll.normalizedPosition = new Vector2(0f, targetY);
    }

    // ===================== Helpers =====================
    static string BuildPreviewKeyFromGcode(string fileKey)
    {
        if (string.IsNullOrWhiteSpace(fileKey)) return null;
        int slash = fileKey.LastIndexOf('/');
        string dir = slash >= 0 ? fileKey.Substring(0, slash + 1) : "";
        string fname = slash >= 0 ? fileKey.Substring(slash + 1) : fileKey;
        int dot = fname.LastIndexOf('.');
        string stem = dot >= 0 ? fname.Substring(0, dot) : fname;

        // ✅ ใช้ชื่อแบบ .preview.png ก่อน (ให้ตรงกับไฟล์จริงใน MinIO)
        string dotStyle = dir + stem + ".preview.png";
        string underStyle = dir + stem + "_preview.png";
        return dotStyle; // ถ้าอยากกันพลาด สามารถตรวจสองไฟล์ได้ แต่ส่วนใหญ่ dotStyle ก็พอแล้ว
    }
}
