using TMPro;
using UnityEngine;
using UnityEngine.Events;

// Compatibility facade for existing Quest button and UnityEvent references.
public class VoiceStarter : MonoBehaviour
{
    public TMP_InputField inputField;
    public UnityEvent<string> OnFinalUtterance = new UnityEvent<string>();
    public UnityEvent OnSessionEnded = new UnityEvent();
    public bool _isListening => recognizer && recognizer.IsRecording;
    private LocalSpeechRecognizer recognizer;
    protected virtual void OnEnable()
    {
        recognizer = CompanionRuntime.Speech;
        if (recognizer) recognizer.OnTranscription.AddListener(Received);
    }
    protected virtual void OnDisable()
    {
        if (recognizer) recognizer.OnTranscription.RemoveListener(Received);
    }
    private void Received(string text)
    {
        if (inputField) inputField.text = text;
        OnFinalUtterance.Invoke(text);
        OnSessionEnded.Invoke();
    }
    public void StartSession() { if (recognizer) recognizer.ToggleRecording(); }
    public void StopListening() { if (recognizer) recognizer.StopRecording(); }
    public void EndSession() { StopListening(); }
    public void CancelSession() { if (recognizer) recognizer.Cancel(); OnSessionEnded.Invoke(); }
    public void EnsureSessionEnded() { CancelSession(); }
}
