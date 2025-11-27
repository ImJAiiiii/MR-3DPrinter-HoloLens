using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using MixedReality.Toolkit.UX;

[DisallowMultipleComponent]
[RequireComponent(typeof(PressableButton))]
public class PressableCardScrollBridge : MonoBehaviour,
    IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [Tooltip("ปล่อยว่างไว้ได้ สคริปต์จะหาจากพาเรนต์ให้อัตโนมัติ")]
    public ScrollRect scrollRect;

    [Tooltip("ระยะลาก (พิกเซลบนจอ) ที่จะสลับเป็นโหมดเลื่อน")]
    public float dragThreshold = 12f;

    PressableButton pressable;
    bool forwarding;
    Vector2 downPos;

    void Awake()
    {
        pressable = GetComponent<PressableButton>();
        if (!scrollRect)
            scrollRect = GetComponentInParent<ScrollRect>(true); // หา ScrollRect จากพาเรนต์
    }

    public void OnPointerDown(PointerEventData e)
    {
        forwarding = false;
        downPos = e.position;
    }

    public void OnBeginDrag(PointerEventData e)
    {
        TryStartForward(e);
        if (forwarding && scrollRect)
            ExecuteEvents.Execute(scrollRect.gameObject, e, ExecuteEvents.beginDragHandler);
    }

    public void OnDrag(PointerEventData e)
    {
        TryStartForward(e);
        if (forwarding && scrollRect)
            ExecuteEvents.Execute(scrollRect.gameObject, e, ExecuteEvents.dragHandler);
    }

    public void OnEndDrag(PointerEventData e)
    {
        if (forwarding && scrollRect)
            ExecuteEvents.Execute(scrollRect.gameObject, e, ExecuteEvents.endDragHandler);
        forwarding = false;
    }

    void TryStartForward(PointerEventData e)
    {
        if (forwarding) return;

        // เริ่มโหมด “เลื่อน” ถ้าลากเกิน threshold
        if ((e.position - downPos).magnitude >= dragThreshold)
        {
            forwarding = true;

            // กันปุ่มกินอีเวนต์ต่อ: ปิด Pressable ชั่วคราว 1 เฟรม
            StartCoroutine(DisablePressableOneFrame());
        }
    }

    System.Collections.IEnumerator DisablePressableOneFrame()
    {
        bool prev = pressable.enabled;
        pressable.enabled = false;
        yield return null;            // 1 เฟรม
        pressable.enabled = prev;
    }
}
