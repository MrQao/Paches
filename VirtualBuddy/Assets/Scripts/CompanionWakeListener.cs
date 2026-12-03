using UnityEngine;

// Shares the recognizer's single microphone owner; wake audio never enters the chat queue.
public class CompanionWakeListener : MonoBehaviour
{
    public bool Armed { get; private set; }
    private bool ConversationActive => CompanionRuntime.Instance && CompanionRuntime.Instance.ConversationActive;
    public string Status => Armed || ConversationActive ? "交流中，我在听…" : "单独说 Paches 唤醒 · 或按住 V 说话";
    private LocalSpeechRecognizer speech;
    private bool available, suspended, previousSetting;
    private double armedUntil, retryAt;
    private SpeechTicket wakeAcknowledgement;
    private void Awake()
    {
        speech = GetComponent<LocalSpeechRecognizer>();
        speech.WakeDetected += Wake;
        speech.AutomaticCaptureFinished += Finished;
        speech.RecordingStarted += Recording;
    }
    public void SetAvailable(bool value)
    {
        available = value;
        if (!value) Reset();
    }
    private void Wake()
    {
        Armed = true; armedUntil = Time.realtimeSinceStartupAsDouble + 10;
        retryAt = Time.realtimeSinceStartupAsDouble + 0.15;
        wakeAcknowledgement = CompanionRuntime.Instance ? CompanionRuntime.Instance.AcknowledgeWake() : null;
    }
    private void Recording()
    { if (!speech.IsAutomatic) { Armed = false; suspended = false; } }
    private void Finished(bool wakeOnly)
    {
        if (!wakeOnly) Armed = false;
        retryAt = Time.realtimeSinceStartupAsDouble + 0.3;
        // Permission denial/no device is retried only after a setting toggle or manual recording.
        string status = speech.Status.ToLowerInvariant();
        if (status.Contains("permission") || status.Contains("no microphone") || status.Contains("cannot start microphone")) suspended = true;
        if (status.Contains("连接") || status.Contains("connection")) retryAt += 10;
    }
    private void Update()
    {
        bool setting = CompanionSettings.Current.wakeWordEnabled;
        if (setting != previousSetting) { Reset(); suspended = false; previousSetting = setting; }
        if (!setting || !available || suspended) return;
        // Keep listening during replies (including the wake acknowledgement).
        // RecordingStarted cancels the old turn without cancelling this recording.
        if (wakeAcknowledgement != null)
        {
            armedUntil = Time.realtimeSinceStartupAsDouble + 10;
            if (wakeAcknowledgement.IsDone) wakeAcknowledgement = null;
        }
        if (Armed && !speech.HasDetectedVoice && Time.realtimeSinceStartupAsDouble > armedUntil) { Reset(); return; }
        if (!Armed && !ConversationActive && speech.IsAutomatic && !speech.IsWakeListening &&
            !speech.HasDetectedVoice && !speech.IsBusy)
            speech.Cancel();
        if (!speech.IsCapturing && !speech.IsBusy && Time.realtimeSinceStartupAsDouble >= retryAt)
            speech.StartAutomatic(!(Armed || ConversationActive));
    }
    public void Reset()
    { Armed = false; wakeAcknowledgement = null; if (speech && speech.IsAutomatic) speech.Cancel(); }
    public void EndConversationSession()
    {
        Armed = false; wakeAcknowledgement = null;
        retryAt = Time.realtimeSinceStartupAsDouble + 0.8;
        // A dismissal can arrive inside the transcription callback. Let that
        // request finish disposing itself rather than cancelling its coroutine.
        if (speech && speech.IsAutomatic && !speech.IsBusy) speech.Cancel();
    }
    private void OnDisable() { Reset(); }
    private void OnDestroy()
    {
        if (!speech) return;
        speech.WakeDetected -= Wake; speech.AutomaticCaptureFinished -= Finished; speech.RecordingStarted -= Recording;
    }
}
