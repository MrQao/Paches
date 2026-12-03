using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public enum SpeechState { Queued, Playing, Completed, Cancelled, Failed, TimedOut }
public sealed class SpeechTicket
{
    public long Id { get; internal set; }
    public SpeechState State { get; internal set; }
    public bool IsDone => State != SpeechState.Queued && State != SpeechState.Playing;
    internal string Text;
    internal string VoiceStyle;
}
public class TTSManager : MonoBehaviour
{
    public AudioSource audioSource;
    public float playbackTimeout = 30f;
    public bool IsSpeaking => worker != null;
    public string Status { get; private set; } = "Ready";
    public SpeechTicket Current { get; private set; }
    public long CompletedCount { get; private set; }
    private readonly Queue<SpeechTicket> queue = new Queue<SpeechTicket>();
    private UnityWebRequest activeRequest;
    private AudioClip ownedClip;
    private Coroutine worker;
    private long nextId;
    [Serializable] private class SpeechRequest { public string text; public string voice_style; }
    public Transform VoiceAnchor => audioSource ? audioSource.transform : null;
    public void BindActor(Transform actor, Animator animator)
    {
        StopSpeaking();
        var anchor = new GameObject("Paches Voice");
        Transform head = animator && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
        if (!head && animator) foreach (var bone in animator.GetComponentsInChildren<Transform>())
            if (bone.name.ToLowerInvariant() == "head") { head = bone; break; }
        anchor.transform.SetParent(head ? head : actor, false);
        if (!head) anchor.transform.localPosition = Vector3.up;
        audioSource = anchor.AddComponent<AudioSource>();
        audioSource.playOnAwake = false; audioSource.spatialBlend = 1;
        audioSource.minDistance = 1.5f; audioSource.maxDistance = 20; audioSource.dopplerLevel = 0;
        audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
    }
    public void Speak(string text) { Enqueue(text); }
    public SpeechTicket Enqueue(string text, string voiceStyle = "gentle")
    {
        if (!isActiveAndEnabled || string.IsNullOrWhiteSpace(text) || text.Length > 4000 || queue.Count >= 256) return null;
        var ticket = new SpeechTicket { Id = ++nextId, Text = text, VoiceStyle = voiceStyle, State = SpeechState.Queued };
        queue.Enqueue(ticket);
        if (worker == null) worker = StartCoroutine(PlayQueue());
        return ticket;
    }
    private IEnumerator PlayQueue()
    {
        // Yield once so the worker handle is assigned before any early completion.
        yield return null;
        try
        {
            if (!audioSource) audioSource = GetComponent<AudioSource>();
            if (!audioSource) audioSource = gameObject.AddComponent<AudioSource>();
            while (queue.Count > 0)
            {
                Current = queue.Dequeue();
                byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new SpeechRequest { text = Current.Text, voice_style = Current.VoiceStyle }));
                UnityWebRequest request = null;
                try { request = CompanionSettings.Post("/tts", body, "application/json"); }
                catch (Exception ex) { Status = "TTS connection configuration invalid: " + ex.GetType().Name; }
                if (request == null) { Current.State = SpeechState.Failed; continue; }
                using (request)
                {
                    request.timeout = 45;
                    request.downloadHandler.Dispose();
                    request.downloadHandler = new DownloadHandlerAudioClip(request.url, AudioType.WAV);
                    activeRequest = request;
                    Status = "Preparing speech...";
                    yield return request.SendWebRequest();
                    activeRequest = null;
                    if (request.result != UnityWebRequest.Result.Success)
                    { Status = "Voice unavailable (" + request.responseCode + "); text and actions continue."; Current.State = SpeechState.Failed; continue; }
                    AudioClip clip = null;
                    try { clip = DownloadHandlerAudioClip.GetContent(request); }
                    catch (Exception ex) { Status = "Cannot decode speech: " + ex.GetType().Name; }
                    if (!clip || clip.length <= 0) { Current.State = SpeechState.Failed; continue; }
                    if (ownedClip) Destroy(ownedClip);
                    ownedClip = clip; audioSource.clip = ownedClip;
                    Current.State = SpeechState.Playing; Status = "Speaking...";
                    audioSource.Play();
                    double until = Time.realtimeSinceStartupAsDouble + Mathf.Clamp(playbackTimeout, 0.1f, 120);
                    while (audioSource && audioSource.isPlaying && Time.realtimeSinceStartupAsDouble < until) yield return null;
                    bool timedOut = audioSource && audioSource.isPlaying;
                    if (timedOut) audioSource.Stop();
                    Current.State = timedOut ? SpeechState.TimedOut : SpeechState.Completed;
                    if (!timedOut) CompletedCount++;
                    Status = timedOut ? "Speech playback timed out." : "Ready";
                }
            }
        }
        finally
        {
            if (activeRequest != null) { activeRequest.Dispose(); activeRequest = null; }
            if (Current != null && !Current.IsDone) Current.State = SpeechState.Failed;
            Current = null; worker = null;
        }
    }
    public void StopSpeaking()
    {
        if (activeRequest != null) activeRequest.Abort();
        if (Current != null && !Current.IsDone) Current.State = SpeechState.Cancelled;
        foreach (var ticket in queue) ticket.State = SpeechState.Cancelled;
        queue.Clear();
        StopAllCoroutines();
        if (activeRequest != null) { activeRequest.Dispose(); activeRequest = null; }
        worker = null; Current = null;
        if (audioSource) audioSource.Stop();
        if (ownedClip) { Destroy(ownedClip); ownedClip = null; }
        Status = "Ready";
    }
    private void OnDisable() { StopSpeaking(); }
}
