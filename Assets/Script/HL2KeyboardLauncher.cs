using TMPro;
using UnityEngine;

public class HL2KeyboardLauncher : MonoBehaviour
{
    public TMP_InputField targetInput;

    void Reset()
    {
        if (!targetInput) targetInput = GetComponentInChildren<TMP_InputField>(true);
    }

    public void OpenKeyboard()
    {
        if (!targetInput) return;

#if UNITY_WSA && !UNITY_EDITOR
        TouchScreenKeyboard.Open(
            targetInput.text,
            TouchScreenKeyboardType.Default,
            false,false,false,false,
            (targetInput.placeholder as TextMeshProUGUI)?.text
        );
        targetInput.ActivateInputField();
#else
        // Editor/PC: ไม่มี OSK — ให้ใช้คีย์บอร์ดจริงพิมพ์
        targetInput.ActivateInputField();
        Debug.Log("Editor mode: use your hardware keyboard to type.");
#endif
    }
}
