using UnityEngine;
using UnityEngine.UI;
using TMPro;
using MixedReality.Toolkit.UX;   // MRTK3

public class HistoryCard : MonoBehaviour
{
    [Header("Select (MRTK3)")]
    public PressableButton selectButton;

    [Header("Highlight (RawImage)")]
    public RawImage highlightImage;
    public Texture defaultHighlightTex;
    public Texture selectedHighlightTex;

    [Header("UI")]
    public RawImage thumbnail;
    public TMP_Text statusLabel;
    public TMP_Text titleLabel;
    public TMP_Text ownerLabel;
    public TMP_Text durationLabel;
    public TMP_Text lastPrintLabel;

    // ถ้ามี placeholder เป็น Texture หรือ Sprite เลือกใส่ได้อย่างใดอย่างหนึ่ง
    [Header("Placeholder")]
    public Texture placeholderTexture;
    public Sprite placeholderSprite;

    [Header("Status Colors")]
    public Color32 okColor = new Color32(66, 181, 102, 255); // เขียว
    public Color32 badColor = new Color32(220, 71, 71, 255); // แดง

    string _id;
    string _previewKeyOrUrl;
    PrintHistoryUI _controller;

    void Awake()
    {
        if (selectButton) selectButton.OnClicked.AddListener(OnSelect);
        // กัน RawImage เป็นสีเทาโปร่ง (บางธีมตั้งไว้) → ให้ขาวทึบ
        if (thumbnail) thumbnail.color = Color.white;
    }
    void OnDestroy()
    {
        if (selectButton) selectButton.OnClicked.RemoveListener(OnSelect);
    }

    public void Bind(
        string id,
        string displayName,
        string owner,
        string status,
        string durationText,
        string lastPrintText,
        string previewKeyOrUrl,
        PrintHistoryUI controller)
    {
        _id = id;
        _previewKeyOrUrl = previewKeyOrUrl;
        _controller = controller;

        if (titleLabel) titleLabel.text = string.IsNullOrEmpty(displayName) ? "-" : displayName;
        if (ownerLabel) ownerLabel.text = string.IsNullOrEmpty(owner) ? "-" : owner;
        if (statusLabel)
        {
            var s = (status ?? "").ToLowerInvariant();
            statusLabel.text = string.IsNullOrEmpty(status) ? "" : status;
            bool isBad = s.Contains("cancel") || s.Contains("fail") || s.Contains("error");
            statusLabel.color = isBad ? (Color)badColor : (Color)okColor;
        }
        if (durationLabel) durationLabel.text = string.IsNullOrEmpty(durationText) ? "" : durationText;
        if (lastPrintLabel) lastPrintLabel.text = string.IsNullOrEmpty(lastPrintText) ? "" : lastPrintText;

        name = id;
        SetSelected(false);

        // ถ้า Bind แล้วพรีวิวว่าง ให้โชว์ placeholder ทันที
        if (string.IsNullOrEmpty(_previewKeyOrUrl))
            SetPlaceholder();
    }

    // --- รองรับทั้ง Texture / Sprite ---
    public void SetThumbnail(Texture tex)
    {
        if (!thumbnail || tex == null) return;
        thumbnail.texture = tex;
        thumbnail.color = Color.white;
        FitAspect(thumbnail, tex.width, tex.height);
    }
    public void SetThumbnail(Texture2D tex2D) => SetThumbnail((Texture)tex2D);
    public void SetThumbnail(Sprite sprite)
    {
        if (!thumbnail || sprite == null) return;
        thumbnail.texture = sprite.texture;
        thumbnail.color = Color.white;
        FitAspect(thumbnail, sprite.rect.width, sprite.rect.height);
    }

    public void SetPlaceholder()
    {
        // ลำดับความสำคัญ: Texture ก่อน ถ้าไม่มีใช้ Sprite
        if (placeholderTexture) SetThumbnail(placeholderTexture);
        else if (placeholderSprite) SetThumbnail(placeholderSprite);
    }

    static void FitAspect(RawImage img, float w, float h)
    {
        if (w <= 0 || h <= 0) return;
        var fitter = img.GetComponent<AspectRatioFitter>();
        if (!fitter) fitter = img.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fitter.aspectRatio = w / h;

        // ป้องกันมี Fitter ซ้ำ
        var arr = img.GetComponents<AspectRatioFitter>();
        foreach (var f in arr) if (f != fitter) Destroy(f);
    }

    void OnSelect() => _controller?.SelectPartById(_id, _previewKeyOrUrl);

    public void SetSelected(bool selected)
    {
        if (!highlightImage) return;
        if (selected && selectedHighlightTex) highlightImage.texture = selectedHighlightTex;
        else if (!selected && defaultHighlightTex) highlightImage.texture = defaultHighlightTex;
    }
}
