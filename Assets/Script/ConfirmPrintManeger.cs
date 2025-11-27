using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ConfirmPrintManeger : MonoBehaviour
{
    public GameObject confirmPopup;
    // ปุ่ม Go Back
    public void GoBack()
    {
        confirmPopup.SetActive(false);  // ซ่อน Popup
    }

    // ปุ่ม Yes, Confirm
    public void ConfirmPrint()
    {
        // ทำการพิมพ์ Part
        Debug.Log("Part printing confirmed!");
        confirmPopup.SetActive(false);  // ซ่อน Popup หลังยืนยันการพิมพ์
    }
}
