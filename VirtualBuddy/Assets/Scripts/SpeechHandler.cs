using TMPro;
using UnityEngine;

// Legacy Android plugin entry points now route to the local recognizer.
public class SpeechHandler : MonoBehaviour
{
    public TMP_InputField inputField;
    public TMP_Text outputText;
    public void StartSpeechRecognition() { CompanionRuntime.Speech?.ToggleRecording(); }
    public void OnSpeechResult(string result)
    {
        if (string.IsNullOrWhiteSpace(result) || result.StartsWith("Error:")) return;
        if (inputField) inputField.text = result;
        if (outputText) outputText.text = result;
    }
}
