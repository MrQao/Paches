using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Real local recognition -> configured DeepSeek -> real local Piper -> scene navigation.
public static class CompanionLiveValidation
{
    private static int stage;
    private static double started, stageStarted;
    private static GPTClient client;
    private static NavPointSystem navigation;
    private static TTSManager tts;
    private static bool facedPlayer, originalRotation;
    private static string exception;

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/CommonScene.unity");
        SessionState.SetBool("CompanionLiveValidation", true);
        EditorApplication.isPlaying = true;
    }
    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if (!SessionState.GetBool("CompanionLiveValidation", false)) return;
        CompanionMemory.UseValidationStore(Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Library/CompanionValidation/live-" + Guid.NewGuid().ToString("N") + ".json")));
        CompanionSettings.Current.wakeWordEnabled = false; // prerecorded tests never open the microphone
        CompanionSettings.Current.serviceUrl = "http://127.0.0.1:18766";
        CompanionSettings.Current.serviceToken = "pipeline-live-validation";
        CompanionSettings.Current.language = "zh";
        CompanionSettings.Current.desktopMode = true;
        stage = 0; started = stageStarted = EditorApplication.timeSinceStartup;
        facedPlayer = false; exception = null;
        Application.logMessageReceived += (text, stack, type) => { if (type == LogType.Exception) exception = text; };
        EditorApplication.update += Tick;
    }
    private static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        try
        {
            if (exception != null) throw new Exception(exception);
            if (EditorApplication.timeSinceStartup - started > 150) throw new Exception("Live validation timed out at stage " + stage);
            double elapsed = EditorApplication.timeSinceStartup - stageStarted;
            if (navigation && navigation.Facing && tts && tts.IsSpeaking && navigation.Facing.IsAligned(Camera.main.transform, 5)) facedPlayer = true;
            if (stage == 0)
            {
                if (elapsed < 3) return;
                client = UnityEngine.Object.FindObjectOfType<GPTClient>();
                navigation = UnityEngine.Object.FindObjectOfType<NavPointSystem>();
                tts = UnityEngine.Object.FindObjectOfType<TTSManager>();
                Require(client && navigation && tts && CompanionRuntime.Speech, "Main scene components available");
                navigation.autonomousEnabled = false; navigation.CancelAllActions();
                originalRotation = navigation.agent.updateRotation;
                navigation.arrivalTimeout = 30; navigation.actionTimeout = 12; navigation.animationExitTimeout = 5;
                Require(client.presentation && client.presentation.Snapshot().points.Length >= 6, "Original room/player navigation capabilities exported");
                Require(client.presentation.Snapshot().gestures.Length >= 8, "Original Animator gestures exported");
                Require(tts.audioSource.spatialBlend == 1 && tts.VoiceAnchor.IsChildOf(navigation.agent.transform), "Voice is a spatial source on character");
                Require(client.presentation.Expressions && client.presentation.Expressions.FaceRenderer, "Original face material slot bound");
                var exported = client.presentation.Snapshot();
                Require(Array.Exists(exported.points, p => p.label.Contains("Sofa1")), "Actual sofa point available to LangChain");
                var physical = UnityEngine.Object.FindObjectOfType<AnCtrl>();
                if (physical && physical.player == navigation.animator)
                {
                    physical.PlayerAn("beimomo");
                    Require(navigation.Current != null && navigation.Current.Priority == BehaviorPriority.Physical, "Original touch UnityEvent routes through priority scheduler");
                    navigation.CancelAllActions();
                }
                Require(CompanionRuntime.Speech.TranscribeAudio(File.ReadAllBytes(Path.Combine(Application.dataPath,
                    "../../local-service/models/validation-chinese.wav"))), "Real recognition request submitted");
                Next(1); return;
            }
            if (stage == 1)
            {
                if (client.FailedTurns > 0) throw new Exception("Real DeepSeek request failed: " + client.Status);
                if (client.SuccessfulTurns < 1 || client.IsBusy) return;
                Require(tts.CompletedCount == 1 && navigation.CompletedCount >= 1, "Real Whisper, DeepSeek, Piper and NavMesh complete first turn");
                Require(facedPlayer, "Character faces player while speaking");
                Require(client.presentation.LastPlan.Contains("zuo") && client.presentation.LastPlan.Contains("Sofa"),
                    "LangChain coordinates Chinese sofa request with original sitting animation and sofa point");
                // Move the player view above/to the other side: yaw must track, without pitch.
                Camera.main.transform.position = navigation.charactertf.position + new Vector3(2, 3, 0);
                facedPlayer = false;
                client.TrySend("你还记得我刚才提议做什么吗？请用中文简短回答。");
                Next(2); return;
            }
            if (stage == 2)
            {
                if (client.FailedTurns > 0) throw new Exception("Second live request failed: " + client.Status);
                if (client.SuccessfulTurns < 2 || client.IsBusy) return;
                Require(tts.CompletedCount == 2 && navigation.CompletedCount >= 2, "Second real turn completes continuously");
                Require(facedPlayer, "Facing follows the moved player");
                Require(Vector3.Dot(navigation.charactertf.up, Vector3.up) > 0.999f, "Player height does not tilt character");
                Require(CompanionMemory.Current.Data.messages.Count == 4, "Live multi-turn memory retained");
                Require(!CompanionRuntime.Instance.DebugConversationVisible, "Voice turns never open debug window");
                Require(CompanionRuntime.Speech.LastText != "" && System.Text.RegularExpressions.Regex.IsMatch(CompanionRuntime.Speech.LastText, @"[\u4e00-\u9fff]"), "Chinese transcription remains Chinese");
                Next(3); return;
            }
            if (stage == 3)
            {
                if (elapsed < 10.5) return;
                Require(!navigation.Facing.IsFacingPlayer && navigation.agent.updateRotation == originalRotation,
                    "Dialogue end releases facing and restores navigation rotation");
                SessionState.SetBool("CompanionLiveValidation", false);
                Debug.Log("COMPANION_LIVE_VALIDATION_PASSED"); EditorApplication.Exit(0);
            }
        }
        catch (Exception ex)
        { SessionState.SetBool("CompanionLiveValidation", false); Debug.LogException(ex); EditorApplication.Exit(1); }
    }
    private static void Next(int next) { stage = next; stageStarted = EditorApplication.timeSinceStartup; }
    private static void Require(bool condition, string message)
    { if (!condition) throw new Exception("Live validation failed: " + message); Debug.Log("LIVE PASS: " + message); }
}
