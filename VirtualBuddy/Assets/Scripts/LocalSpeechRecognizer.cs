using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;

public class LocalSpeechRecognizer : MonoBehaviour
{
    public event Action RecordingStarted;
    public event Action WakeDetected;
    public event Action<bool> AutomaticCaptureFinished;
    public bool IsCapturing => capturing;
    public bool IsAutomatic { get; private set; }
    public bool IsWakeListening { get; private set; }
    public bool HasDetectedVoice { get; private set; }
    public UnityEvent<string> OnTranscription = new UnityEvent<string>();
    public bool IsRecording { get; private set; }
    public bool IsBusy { get; private set; }
    public string Status { get; private set; } = "Hold V to speak";
    public string LastText { get; private set; } = "";
    public string LastWakeText { get; private set; } = "";
    public string microphoneDevice;
    public int maxSeconds = 30;
    public int sampleRate = 16000;
    [Min(0.001f)] public float voiceThreshold = 0.012f;
    [Min(0.001f)] public float interruptionThreshold = 0.025f;
    [Min(0.03f)] public float voiceConfirmationSeconds = 0.12f;
    private AudioClip recording;
    private bool capturing;
    private bool stopRequested;
    private UnityWebRequest request;
    [Serializable] private class Transcript { public string text; }

    public void StartRecording()
    {
        if (IsAutomatic) Cancel();
        if (!isActiveAndEnabled || IsBusy || IsRecording || capturing) return;
        stopRequested = false;
        capturing = true;
        StartCoroutine(Capture());
    }
    public bool StartAutomatic(bool wakeOnly)
    {
        if (!isActiveAndEnabled || capturing || IsBusy) return false;
        IsAutomatic = true; IsWakeListening = wakeOnly; HasDetectedVoice = false; capturing = true; stopRequested = false;
        StartCoroutine(AutomaticCapture(wakeOnly)); return true;
    }
    private IEnumerator AutomaticCapture(bool wakeOnly)
    {
        yield return Capture(true, wakeOnly);
        IsAutomatic = false; IsWakeListening = false;
        AutomaticCaptureFinished?.Invoke(wakeOnly);
    }
    public void StopRecording() { stopRequested = true; }
    public void ToggleRecording()
    {
        if (capturing) StopRecording(); else StartRecording();
    }
    private IEnumerator Capture(bool automatic = false, bool wakeOnly = false)
    {
        var service = CompanionRuntime.Instance ? CompanionRuntime.Instance.Service : null;
        if (service)
        {
            Status = "正在检查语音服务…";
            yield return service.EnsureReady();
            if (!service.Ready) { Status = service.Status; capturing = false; yield break; }
        }
        Status = "Requesting microphone...";
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
        {
            UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);
            float until = Time.realtimeSinceStartup + 15f;
            while (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone)
                && Time.realtimeSinceStartup < until && !stopRequested) yield return null;
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            { Status = "Microphone permission required. Try again after allowing access."; capturing = false; yield break; }
        }
#else
        if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
            yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
        if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
        { Status = "Microphone permission denied."; capturing = false; yield break; }
#endif
        if (stopRequested) { Status = "Recording cancelled"; capturing = false; yield break; }
        if (Microphone.devices.Length == 0)
        { Status = "No microphone found"; capturing = false; yield break; }
        if (!automatic) try { RecordingStarted?.Invoke(); } catch (Exception ex) { Debug.LogWarning("Recording event: " + ex.GetType().Name); }
        var tts = FindObjectOfType<TTSManager>();
        if (tts && !automatic) tts.StopSpeaking();
        string device = string.IsNullOrEmpty(microphoneDevice) ? null : microphoneDevice;
        Exception failure = null;
        int duration = Mathf.Clamp(maxSeconds, 1, 60);
        try { recording = Microphone.Start(device, false, duration, sampleRate); }
        catch (Exception ex) { failure = ex; }
        if (failure != null || !recording)
        { Status = "Cannot start microphone"; capturing = false; yield break; }
        IsRecording = true;
        Status = "Recording... release V or click Stop";
        float started = Time.realtimeSinceStartup;
        int frames = 0;
        float lastVoice = started, voiceStarted = -1;
        int checkedFrames = 0, candidateFrame = -1, firstVoiceFrame = 0;
        var level = new float[512];
        while (!stopRequested && Time.realtimeSinceStartup - started < duration - 0.1f)
        {
            frames = Mathf.Max(frames, Microphone.GetPosition(device));
            if (automatic)
            {
                if (frames - checkedFrames >= level.Length && recording.GetData(level, frames - level.Length))
                {
                    checkedFrames = frames;
                    float power = 0; foreach (float value in level) power += value * value;
                    bool playing = tts && tts.audioSource && tts.audioSource.isPlaying;
                    float threshold = playing ? Mathf.Max(voiceThreshold, interruptionThreshold) : voiceThreshold;
                    if (Mathf.Sqrt(power / level.Length) > threshold)
                    {
                        if (candidateFrame < 0) candidateFrame = frames - level.Length;
                        bool confirmed = frames - candidateFrame >= recording.frequency * voiceConfirmationSeconds;
                        if (voiceStarted < 0 && !confirmed) { yield return null; continue; }
                        HasDetectedVoice = true; lastVoice = Time.realtimeSinceStartup;
                        if (voiceStarted < 0)
                        {
                            firstVoiceFrame = Mathf.Max(0, candidateFrame - Mathf.RoundToInt(recording.frequency * 0.15f));
                            voiceStarted = lastVoice;
                            if (!wakeOnly)
                            {
                                try { RecordingStarted?.Invoke(); }
                                catch (Exception ex) { Debug.LogWarning("Recording event: " + ex.GetType().Name); }
                                if (tts) tts.StopSpeaking();
                            }
                        }
                    }
                    else candidateFrame = -1;
                }
                if (voiceStarted >= 0 && Time.realtimeSinceStartup - lastVoice > 0.75f) break;
                if (voiceStarted < 0 && Time.realtimeSinceStartup - started > (wakeOnly ? 8 : 10)) break;
                if (wakeOnly && voiceStarted >= 0 && Time.realtimeSinceStartup - voiceStarted > 3) break;
            }
            yield return null;
        }
        frames = Mathf.Max(frames, Microphone.GetPosition(device));
        Microphone.End(device);
        IsRecording = false;
        if ((automatic && voiceStarted < 0) || frames < sampleRate / 5)
        { Status = "Recording too short"; Destroy(recording); recording = null; capturing = false; yield break; }
        byte[] wav = null;
        try
        {
            int end = Mathf.Min(frames, recording.samples);
            int start = automatic ? Mathf.Min(firstVoiceFrame, end) : 0;
            wav = EncodeWav(recording, end - start, start);
        }
        catch (Exception ex) { Status = "Cannot read microphone audio: " + ex.GetType().Name; }
        Destroy(recording); recording = null;
        if (wav == null) { capturing = false; yield break; }
        yield return Transcribe(wav, wakeOnly);
    }
    // Also accepts a prerecorded PCM16 WAV, using the exact same path as live capture.
    public bool TranscribeAudio(byte[] wav, bool wakeOnly = false)
    {
        if (!isActiveAndEnabled || capturing || IsBusy || wav == null || wav.Length == 0) return false;
        capturing = true; StartCoroutine(Transcribe(wav, wakeOnly)); return true;
    }
    private IEnumerator Transcribe(byte[] wav, bool wakeOnly = false)
    {
        IsBusy = true; Status = "Transcribing locally...";
        try
        {
            try { request = CompanionSettings.Post("/transcribe?language=" + UnityWebRequest.EscapeURL(wakeOnly ? "en" : CompanionSettings.Current.language) + (wakeOnly ? "&mode=wake" : ""), wav, "audio/wav"); }
            catch (Exception ex) { Status = "Invalid recognition connection: " + ex.GetType().Name; }
            if (request == null) yield break;
            yield return request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success)
            {
                Transcript result = null;
                try { result = JsonUtility.FromJson<Transcript>(request.downloadHandler.text); }
                catch (Exception ex) { Debug.LogWarning("Invalid transcription: " + ex.GetType().Name); }
                if (wakeOnly)
                {
                    LastWakeText = result == null ? "" : result.text;
                    bool matched = IsWakePhrase(LastWakeText);
                    Status = matched ? "Paches 已唤醒，请说话" : "等待单独呼叫 Paches";
                    if (matched) WakeDetected?.Invoke();
                    yield break;
                }
                string recognized = result == null ? "" : result.text;
                if (string.IsNullOrWhiteSpace(recognized))
                {
                    Status = "No speech detected";
                    yield break;
                }
                LastText = recognized.Trim();
                Status = "Transcription ready";
                if (!string.IsNullOrWhiteSpace(LastText))
                    try { OnTranscription.Invoke(LastText); }
                    catch (Exception ex) { Debug.LogWarning("Transcription listener: " + ex.GetType().Name); }
            }
            else
            {
                if (request.responseCode == 0)
                {
                    if (CompanionRuntime.Instance && CompanionRuntime.Instance.Service) CompanionRuntime.Instance.Service.MarkOffline();
                    Status = "无法连接本地语音服务，请在 Esc 设置中重试连接。";
                }
                else if (request.responseCode == 401 || request.responseCode == 403) Status = "本地服务访问令牌不匹配，请检查 Esc 设置。";
                else Status = "本地识别失败（" + request.responseCode + "），请检查语音模型和服务日志。";
            }
        }
        finally
        {
            if (request != null) { request.Dispose(); request = null; }
            IsBusy = false; capturing = false;
        }
    }
    public static byte[] EncodeWav(AudioClip clip, int frames, int startFrame = 0)
    {
        float[] samples = new float[clip.samples * clip.channels];
        clip.GetData(samples, 0);
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            int bytes = frames * clip.channels * 2;
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + bytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
            writer.Write((short)1); writer.Write((short)clip.channels); writer.Write(clip.frequency);
            writer.Write(clip.frequency * clip.channels * 2); writer.Write((short)(clip.channels * 2)); writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(bytes);
            for (int i = 0; i < frames * clip.channels; i++)
                writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(samples[startFrame * clip.channels + i], -1f, 1f) * 32767));
            return stream.ToArray();
        }
    }
    public static bool IsWakePhrase(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var word = new StringBuilder();
        foreach (char value in text.Trim().ToLowerInvariant())
        {
            if (char.IsLetter(value)) word.Append(value);
            else if (!char.IsWhiteSpace(value) && !char.IsPunctuation(value)) return false;
            else if (char.IsWhiteSpace(value)) word.Append(' ');
        }
        string phrase = word.ToString().Trim();
        return phrase == "paches" || phrase == "patches" || phrase == "帕奇斯" || phrase == "帕奇丝";
    }
    public void Cancel()
    {
        StopAllCoroutines();
        if (request != null) { request.Abort(); request.Dispose(); request = null; }
        if (IsRecording) Microphone.End(string.IsNullOrEmpty(microphoneDevice) ? null : microphoneDevice);
        if (recording) Destroy(recording);
        recording = null; capturing = false; IsRecording = false; IsBusy = false; IsAutomatic = false; IsWakeListening = false; Status = "Hold V to speak";
    }
    private void OnDisable() { Cancel(); }
}
