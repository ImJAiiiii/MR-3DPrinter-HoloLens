using UnityEngine;
using UnityEngine.UI;

/// ใช้แทน Image เมื่ออยาก "รับ Raycast" แต่ "ไม่วาดอะไรเลย"
[RequireComponent(typeof(CanvasRenderer))]
public class EmptyRaycastGraphic : Graphic
{
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear(); // ไม่วาด
    }
}
