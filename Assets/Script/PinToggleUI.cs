using System.Collections.Generic;
using MixedReality.Toolkit.SpatialManipulation;
using MixedReality.Toolkit.UX;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class PinToggleUI : MonoBehaviour
{
    [Header("MRTK3 UI")]
    public PressableButton pinButton;      // ปุ่ม Pin
    public Graphic frameRenderer;          // ขอบ/พื้นหลัง (Image, RawImage, ฯลฯ)
    public Material defaultMaterial;       // วัสดุปกติ
    public Material activeMaterial;        // วัสดุเมื่อ Pinned

    public TMP_Text label;
    public string labelWhenOff = "Pin";
    public string labelWhenOn = "Pinned";

    public GameObject iconOff;             // ไอคอนเข็มหมุดปกติ
    public GameObject iconOn;              // ไอคอนเมื่อปัก

    [Header("Target behaviours")]
    public Follow followScript;            // Follow ของพาเนลนี้
    public ObjectManipulator manipulator;  // ตัวลาก/หมุน (ถ้ามี)
    public MonoBehaviour[] disableWhenPinned; // behaviour อื่น ๆ ที่อยากปิดเมื่อ pin

    [Header("Persist")]
    public bool rememberInPrefs = true;
    [Tooltip("ปล่อยว่างเพื่อให้สคริปต์สร้างคีย์ไม่ชนกันอัตโนมัติ (scene + object name).")]
    public string rememberKey = "";

    [Header("Events")]
    public UnityEvent<bool> OnPinChanged;  // true = pinned, false = unpinned

    [SerializeField] bool pinned;

    void Awake()
    {
        // กำหนดคีย์จำสถานะอัตโนมัติถ้าไม่ใส่
        if (string.IsNullOrWhiteSpace(rememberKey))
        {
            var scene = gameObject.scene.IsValid() ? gameObject.scene.name : "noscn";
            rememberKey = $"pin:{scene}:{gameObject.name}:{GetInstanceID()}";
        }

        if (pinButton)
            pinButton.OnClicked.AddListener(ToggleFromUI);

        if (rememberInPrefs)
            pinned = PlayerPrefs.GetInt(rememberKey, 0) == 1;

        Apply(silent: true);
    }

    // เรียกจากปุ่ม
    public void ToggleFromUI()
    {
        SetPinned(!pinned);
    }

    // เรียกตั้งค่าจากโค้ดภายนอกก็ได้
    public void SetPinned(bool value)
    {
        if (pinned == value) return;
        pinned = value;

        if (rememberInPrefs)
        {
            PlayerPrefs.SetInt(rememberKey, pinned ? 1 : 0);
            PlayerPrefs.Save();
        }

        Apply();
        OnPinChanged?.Invoke(pinned);
    }

    void Apply(bool silent = false)
    {
        // กรอบ
        if (frameRenderer)
            frameRenderer.material = pinned ? activeMaterial : defaultMaterial;

        // Label
        if (label)
            label.text = pinned ? labelWhenOn : labelWhenOff;

        // Icons
        if (iconOn) iconOn.SetActive(pinned);
        if (iconOff) iconOff.SetActive(!pinned);

        // Follow / Manipulator
        if (followScript) followScript.enabled = !pinned;  // pinned = อยู่กับที่
        if (manipulator) manipulator.enabled = !pinned;

        if (disableWhenPinned != null)
        {
            foreach (var m in disableWhenPinned)
                if (m) m.enabled = !pinned;
        }
    }

    public bool IsPinned() => pinned;

    // เผื่ออยากเปลี่ยนเป้าหมายขณะรัน
    public void SetTargets(Follow follow, ObjectManipulator mani = null, params MonoBehaviour[] alsoDisable)
    {
        followScript = follow;
        manipulator = mani;
        disableWhenPinned = alsoDisable;
        Apply(silent: true);
    }
}
