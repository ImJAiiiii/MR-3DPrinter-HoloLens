using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;

public class ModeBadge : MonoBehaviour
{
    [Header("UI")]
    public Graphic frameGraphic;     // ภาพกรอบ/พื้นหลัง (Image/Graphic)
    public TMP_Text label;           // ข้อความบนป้าย

    [Header("Materials (optional)")]
    [Tooltip("ใช้กับโหมด: Normal, Printing, Completed")]
    public Material greenMat;
    [Tooltip("ใช้กับโหมด: Queued, Paused")]
    public Material yellowMat;
    [Tooltip("ใช้กับโหมด: Cancelling, Error")]
    public Material redMat;

    [Header("Fallback Colors (ถ้าไม่ได้ใส่ Material)")]
    public Color greenColor = new Color(0.20f, 0.80f, 0.25f, 1f);
    public Color yellowColor = new Color(1.00f, 0.80f, 0.20f, 1f);
    public Color redColor = new Color(0.95f, 0.30f, 0.25f, 1f);

    // เรียกอันนี้เวลาคุณได้ "status" มาจาก backend โดยตรง
    public void SetFromBackend(string backendStatus)
    {
        var mode = NormalizeModeFromBackend(backendStatus);
        SetMode(mode);
    }

    // เรียกอันนี้ถ้าคุณอยากกำหนดโหมดตามชื่อเอง (เช่น "Printing")
    public void SetMode(string mode)
    {
        string m = string.IsNullOrWhiteSpace(mode) ? "Normal" : mode.Trim();
        var (mat, col) = PickStyle(m);

        if (frameGraphic)
        {
            // ถ้ามี material ตามหมวด ให้ใช้ material; ไม่งั้นใช้สี fallback
            if (mat != null)
            {
                frameGraphic.material = mat;
            }
            else
            {
                frameGraphic.material = null;         // เคลียร์ material เดิม
                frameGraphic.color = col;             // ใช้สีแทน
            }
        }

        if (label) label.text = m;
    }

    // ----- Helpers -----

    // Map สถานะฝั่ง backend -> โหมดที่ป้ายใช้
    // ตัวอย่างสถานะจาก backend:
    // - processing, printing, running
    // - queued, paused
    // - completed/finished/success
    // - cancelling/cancelled
    // - error/failed
    string NormalizeModeFromBackend(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "Normal";
        var t = s.Trim().ToLowerInvariant();

        // Printing/กำลังทำงาน
        if (t == "processing" || t == "printing" || t == "running") return "Printing";

        // เข้าคิว/พัก
        if (t == "queued") return "Queued";
        if (t == "paused" || t == "hold") return "Paused";

        // เสร็จงาน
        if (t == "completed" || t == "finished" || t == "success" || t == "done") return "Completed";

        // ยกเลิก
        if (t == "cancelling" || t == "canceling" || t == "cancelled" || t == "canceled") return "Cancelling";

        // ผิดพลาด
        if (t == "error" || t == "failed" || t == "fail" || t == "aborted") return "Error";

        // ไม่รู้จัก → ถือเป็น Normal
        return "Normal";
    }

    // เลือก Material/Color ตามโหมด
    (Material, Color) PickStyle(string mode)
    {
        switch (mode)
        {
            // เขียว (ปกติ/กำลังพิมพ์/เสร็จแล้ว)
            case "Normal":
            case "Printing":
            case "Completed":
                return (greenMat, greenColor);

            // เหลือง (รอคิว/พัก)
            case "Queued":
            case "Paused":
                return (yellowMat, yellowColor);

            // แดง (ยกเลิก/ผิดพลาด)
            case "Cancelling":
            case "Error":
                return (redMat, redColor);

            default:
                return (greenMat, greenColor);
        }
    }
}
