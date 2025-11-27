using UnityEngine;
using UnityEngine.UI; // สำหรับ Graphic

public class MenuManager : MonoBehaviour
{
    [Header("Panels")]
    public GameObject mainPanel;
    public GameObject queuePanel;
    public GameObject numpadPanel;
    public GameObject historyPanel;
    public GameObject customStorePanel;   // ✅ เพิ่ม

    [Header("Buttons")]
    public Graphic controlButtonGraphic;
    public Graphic printingButtonGraphic;
    public Graphic customStoreButtonGraphic; // ✅ เพิ่ม

    [Header("Materials")]
    public Material defaultMaterial;
    public Material activeMaterial;

    [Header("Camera Stream")]
    public GameObject streamCameraObject; // Drag ตัว StreamCamera (หรือ RawImage/Panel) มาใส่ Inspector

    private void Start()
    {
        ShowControl(); // เริ่มต้นที่ Main Panel
    }

    public void ShowControl()
    {
        SetActivePanel(mainPanel);

        if (controlButtonGraphic) controlButtonGraphic.material = activeMaterial;
        if (printingButtonGraphic) printingButtonGraphic.material = defaultMaterial;
        if (customStoreButtonGraphic) customStoreButtonGraphic.material = defaultMaterial;

        // เปิด Stream Camera ตอนอยู่หน้า Control
        if (streamCameraObject != null) streamCameraObject.SetActive(true);
    }

    public void ShowPrinting()
    {
        SetActivePanel(queuePanel);

        if (controlButtonGraphic) controlButtonGraphic.material = defaultMaterial;
        if (printingButtonGraphic) printingButtonGraphic.material = activeMaterial;
        if (customStoreButtonGraphic) customStoreButtonGraphic.material = defaultMaterial;

        // ปิด Stream Camera ตอนอยู่หน้า Queue
        if (streamCameraObject != null) streamCameraObject.SetActive(false);
    }

    // ✅ เมธอดใหม่: ไปหน้า Custom Store
    public void ShowCustomStore()
    {
        SetActivePanel(customStorePanel);

        if (controlButtonGraphic) controlButtonGraphic.material = defaultMaterial;
        if (printingButtonGraphic) printingButtonGraphic.material = defaultMaterial;
        if (customStoreButtonGraphic) customStoreButtonGraphic.material = activeMaterial;

        // ปิด Stream Camera ตอนอยู่หน้า Custom Store
        if (streamCameraObject != null) streamCameraObject.SetActive(false);
    }

    public void ShowHistory()
    {
        SetActivePanel(historyPanel);

        if (controlButtonGraphic) controlButtonGraphic.material = defaultMaterial;
        if (printingButtonGraphic) printingButtonGraphic.material = defaultMaterial;
        if (customStoreButtonGraphic) customStoreButtonGraphic.material = defaultMaterial;

        // ปิด Stream Camera ตอนอยู่หน้า History
        if (streamCameraObject != null) streamCameraObject.SetActive(false);
    }


    private void SetActivePanel(GameObject panelToActivate)
    {
        // ปิดทุก Panel ก่อน
        if (mainPanel) mainPanel.SetActive(false);
        if (queuePanel) queuePanel.SetActive(false);
        if (numpadPanel) numpadPanel.SetActive(false);
        if (historyPanel) historyPanel.SetActive(false);
        if (customStorePanel) customStorePanel.SetActive(false); // ✅ เพิ่ม

        // เปิด Panel ที่เลือก
        if (panelToActivate) panelToActivate.SetActive(true);
    }
}
