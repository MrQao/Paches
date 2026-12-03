using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Runs inside an already open Editor; never closes the user's Unity window.
public static class CompanionModeValidation
{
    private static int stage;
    private static double started, phaseStarted;
    private static string exception;
    private static bool finished;
    private static GPTClient client;
    private static TTSManager tts;
    [MenuItem("Paches/验证模式、窗口与语音 _F7")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Scenes/GameStart.unity");
        SessionState.SetBool("Paches.ForceDesktopNextPlay", false);
        SessionState.SetBool("Paches.ModeValidation", true);
        EditorApplication.isPlaying = true;
    }
    [MenuItem("Paches/验证模式、窗口与语音 _F7", true)]
    private static bool CanRun() { return !EditorApplication.isPlaying; }
    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if (!SessionState.GetBool("Paches.ModeValidation", false)) return;
        CompanionMemory.UseValidationStore(Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Library/CompanionValidation/mode-" + Guid.NewGuid().ToString("N") + ".json")));
        stage = 0; started = phaseStarted = EditorApplication.timeSinceStartup; exception = null; finished = false;
        Application.logMessageReceived += Capture;
        EditorApplication.update += Tick;
    }
    private static void Capture(string text, string stack, LogType type) { if (type == LogType.Exception) exception = text; }
    private static void Tick()
    {
        if (finished || !EditorApplication.isPlaying) return;
        try
        {
            Require(exception == null, "No runtime exception: " + exception, false);
            Require(EditorApplication.timeSinceStartup - started < 150, "Mode validation timeout", false);
            double elapsed = EditorApplication.timeSinceStartup - phaseStarted;
            var runtime = CompanionRuntime.Instance;
            if (stage == 0)
            {
                if (elapsed < 3) return;
                Require(runtime && !CompanionRuntime.IsDesktopMode && !runtime.HasDesktopPlayer, "Initial room defaults to VR without desktop takeover");
                Require(runtime.DesktopPanels == null, "VR hand menu/tutorial hierarchy preserved");
                runtime.SelectDesktopAndEnterRoom(); Next(1); return;
            }
            if (stage == 1)
            {
                if (elapsed < 3 || !runtime.Service.Ready) return;
                Require(CompanionRuntime.IsDesktopMode && runtime.HasDesktopPlayer, "F5 path selects desktop and creates player");
                var panels = runtime.DesktopPanels;
                Require(panels && panels.MenuCanvas && panels.CameraCanvas, "Original menu and camera windows found");
                Require(panels.CameraCanvas.renderMode == RenderMode.ScreenSpaceCamera && panels.CameraCanvas.worldCamera == Camera.main,
                    "Tutorial is rendered by player camera");
                Require(panels.MenuCanvas.transform.parent == Camera.main.transform, "B menu is attached to player camera");
                Require(panels.TutorialVisible && CompanionRuntime.BlocksGameplay, "Intro tutorial is visible and releases input");
                panels.NextTutorialPage(); panels.HideTutorial();
                runtime.HandleWindowKey(KeyCode.B);
                Require(panels.MenuVisible && CompanionRuntime.BlocksGameplay, "B opens original item window");
                runtime.HandleWindowKey(KeyCode.B);
                Require(!panels.MenuVisible && !CompanionRuntime.BlocksGameplay, "B closes window and resumes movement");
                runtime.HandleWindowKey(KeyCode.Tab); runtime.HandleWindowKey(KeyCode.Escape);
                Require(!CompanionRuntime.BlocksGameplay, "Tab and Esc remain compatible");
                var nav = UnityEngine.Object.FindObjectOfType<NavPointSystem>();
                nav.autonomousEnabled = false; nav.CancelAllActions(); nav.navInteractions = new List<NavPoint>();
                foreach (string action in new[] { "NavEat", "NavSit", "NavSit1", "NavSit2", "NavSmoke", "NavTV" })
                {
                    var point = new GameObject("Mode test " + action).AddComponent<NavPoint>();
                    point.pointName = action; point.transform.position = nav.agent.transform.position; point.waitAfterArrival = 0.05f;
                    nav.navInteractions.Add(point);
                }
                client = UnityEngine.Object.FindObjectOfType<GPTClient>(); tts = UnityEngine.Object.FindObjectOfType<TTSManager>();
                Require(runtime.Service.Ready, "Local speech service automatically started and connected");
                Require(CompanionRuntime.Speech.TranscribeAudio(File.ReadAllBytes(Path.Combine(Application.dataPath,
                    "../../local-service/models/validation-speech.wav"))), "Production voice upload accepted");
                Next(2); return;
            }
            if (stage == 2)
            {
                if (CompanionRuntime.Speech.IsBusy) return;
                Require(!string.IsNullOrWhiteSpace(CompanionRuntime.Speech.LastText), "Voice recognition no longer fails with connection code zero");
                Require(!CompanionRuntime.Instance.DebugConversationVisible, "Voice sends without opening debug window");
                Next(3); return;
            }
            if (stage == 3)
            {
                Require(client.FailedTurns == 0, "Real chat request did not fail: " + client.Status, false);
                if (client.SuccessfulTurns < 1 || client.IsBusy) return;
                Require(tts.CompletedCount > 0, "Real Piper playback completed after recognition and DeepSeek");
                Finish(true, "MODE_UI_VOICE_VALIDATION_PASSED");
            }
        }
        catch (Exception ex) { Debug.LogError(ex.Message); Finish(false, ex.Message); }
    }
    private static void Next(int next) { stage = next; phaseStarted = EditorApplication.timeSinceStartup; }
    private static void Require(bool value, string check, bool log = true)
    { if (!value) throw new Exception(check); if (log) Debug.Log("MODE PASS: " + check); }
    [Serializable] private class Result { public bool passed; public string result; }
    private static void Finish(bool passed, string result)
    {
        finished = true; SessionState.SetBool("Paches.ModeValidation", false);
        EditorApplication.update -= Tick; Application.logMessageReceived -= Capture;
        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/CompanionValidation/mode-ui-voice.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, JsonUtility.ToJson(new Result { passed = passed, result = result }, true));
        Debug.Log(result); EditorApplication.isPlaying = false;
    }
}
