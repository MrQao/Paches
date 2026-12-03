using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Exercises production components against integration_gateway.py, without cloud credentials.
public static class CompanionPipelineValidation
{
    private static bool wakeSeen;
    private static double started, stageStarted;
    private static int stage;
    private static GPTClient client;
    private static NavPointSystem nav;
    private static LocalSpeechRecognizer speech;
    private static TTSManager tts;
    private static NavPoint point;
    private static string exception;
    private static BehaviorTicket<NavPoint> timeoutTicket;
    private static bool receivedSpeech;

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/CommonScene.unity");
        SessionState.SetBool("CompanionPipelineValidation", true);
        EditorApplication.isPlaying = true;
    }
    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if (!SessionState.GetBool("CompanionPipelineValidation", false)) return;
        string store = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/CompanionValidation/pipeline-" + Guid.NewGuid().ToString("N") + ".json"));
        CompanionMemory.UseValidationStore(store);
        CompanionMemory.Current.Data.nickname = "测试朋友";
        CompanionMemory.Current.Data.notes = "喜欢星星";
        CompanionSettings.Current.wakeWordEnabled = false; // prerecorded tests never open the microphone
        CompanionSettings.Current.serviceUrl = "http://127.0.0.1:18765";
        CompanionSettings.Current.serviceToken = "pipeline-validation";
        CompanionSettings.Current.language = "en";
        CompanionSettings.Current.desktopMode = true;
        started = stageStarted = EditorApplication.timeSinceStartup; stage = 0; receivedSpeech = false; exception = null;
        Application.logMessageReceived += (text, stack, type) => { if (type == LogType.Exception) exception = text; };
        EditorApplication.update += Tick;
    }
    private static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        try
        {
            if (EditorApplication.timeSinceStartup - started > 150) throw new Exception("Pipeline verification timed out at stage " + stage);
            if (exception != null) throw new Exception("Runtime exception: " + exception);
            double elapsed = EditorApplication.timeSinceStartup - stageStarted;
            if (stage == 0)
            {
                if (elapsed < 3) return;
                client = UnityEngine.Object.FindObjectOfType<GPTClient>();
                nav = UnityEngine.Object.FindObjectOfType<NavPointSystem>();
                speech = CompanionRuntime.Speech; tts = UnityEngine.Object.FindObjectOfType<TTSManager>();
                Require(client && nav && speech && tts, "Main scene has recognition, chat, TTS and navigation");
                if (CompanionRuntime.Instance.DesktopPanels) CompanionRuntime.Instance.DesktopPanels.HideTutorial();
                wakeSeen = false;
                speech.WakeDetected += () => wakeSeen = CompanionRuntime.Instance.GetComponent<CompanionWakeListener>().Armed;
                nav.autonomousEnabled = false; nav.CancelAllActions();
                nav.arrivalTimeout = 4; nav.actionTimeout = 1; nav.animationExitTimeout = 0.5f; nav.queueTimeout = 5;
                point = new GameObject("Validation reachable action").AddComponent<NavPoint>();
                point.transform.position = nav.agent.transform.position;
                point.pointName = "NavSit"; point.waitAfterArrival = 0.1f;
                nav.navInteractions = new System.Collections.Generic.List<NavPoint> { point };
                client.maxRetries = 1; client.requestTimeoutSeconds = 5; client.presentationTimeout = 12;
                speech.OnTranscription.AddListener(text => {
                    receivedSpeech = !string.IsNullOrWhiteSpace(text);
                    Require(client.PendingCount >= 1 || client.IsBusy, "Speech automatically enters request queue");
                    Require(client.TrySend("Second queued turn"), "Second turn queued");
                    Require(client.TrySend("Third queued turn"), "Third turn queued");
                });
                byte[] wav = File.ReadAllBytes(Path.Combine(Application.dataPath, "../../local-service/models/validation-wake.wav"));
                Require(speech.TranscribeAudio(wav, true), "Wake audio uses the production local recognition route");
                Next(8); return;
            }
            if (stage == 8)
            {
                if (speech.IsBusy) return;
                var wake = CompanionRuntime.Instance.GetComponent<CompanionWakeListener>();
                Require(wake && wakeSeen, "Real name recognition arms the next utterance; heard=" + speech.LastWakeText + "; " + speech.Status);
                Require(!receivedSpeech && !client.IsBusy && client.SuccessfulTurns == 0 && CompanionMemory.Current.Data.messages.Count == 0,
                    "Wake name never enters dialogue, memory or provider queue");
                Require(!CompanionRuntime.Instance.DebugConversationVisible, "Wake does not open debug windows");
                byte[] wav = File.ReadAllBytes(Path.Combine(Application.dataPath, "../../local-service/models/validation-speech.wav"));
                Require(speech.TranscribeAudio(wav), "Next utterance enters the normal conversation route");
                Next(1); return;
            }
            if (stage == 1)
            {
                if (client.SuccessfulTurns < 3 || client.IsBusy || speech.IsBusy) return;
                Require(receivedSpeech, "Real local Whisper transcription arrived in Unity");
                var memory = CompanionMemory.Current.Data;
                Require(memory.messages.Count == 6 && !string.IsNullOrEmpty(memory.messages[0].content) &&
                    memory.messages[2].content == "Second queued turn" && memory.messages[4].content == "Third queued turn", "Three turns retain FIFO history");
                Require(tts.CompletedCount == 3, "Three WAV clips decoded and played through production TTS");
                Require(nav.CompletedCount >= 3, "Three requested NavMesh actions completed");
                Require(memory.emotion == "happy" && memory.nickname == "测试朋友", "Conversation updates persistent emotion and preserves profile");
                Require(client.TrySend("TEST_SLOW cancelled request"), "Slow request accepted");
                Next(2); return;
            }
            if (stage == 2)
            {
                if (elapsed < 0.4) return;
                client.CancelRequests();
                Require(!client.IsBusy && client.PendingCount == 0, "In-flight cancellation releases request queue");
                client.TrySend("TEST_INVALID malformed response");
                client.TrySend("Recovered turn after error");
                Next(3); return;
            }
            if (stage == 3)
            {
                if (client.SuccessfulTurns < 4 || client.FailedTurns < 1 || client.IsBusy || elapsed < 3) return;
                Require(client.SuccessfulTurns == 4 && client.FailedTurns == 1, "Malformed reply rejected and later request recovered");
                Require(!client.LastReply.Contains("TEST_SLOW") && CompanionMemory.Current.Data.messages.Count == 8, "Late cancelled response cannot alter reply/history");
                Require(tts.CompletedCount == 4, "Audio resumes after cancellation and failure");
                point.waitAfterArrival = 2; nav.actionTimeout = 0.1f;
                timeoutTicket = nav.RequestPoint(point, BehaviorPriority.User);
                Require(timeoutTicket != null, "Timeout scenario scheduled");
                Next(4); return;
            }
            if (stage == 4)
            {
                if (!timeoutTicket.IsDone) return;
                Require(timeoutTicket.State == BehaviorState.TimedOut, "Action phase timeout ends stalled behavior");
                point.waitAfterArrival = 0.05f; nav.actionTimeout = 1;
                timeoutTicket = nav.RequestPoint(point, BehaviorPriority.User);
                Require(timeoutTicket != null, "New action accepted after timeout");
                Next(5); return;
            }
            if (stage == 5)
            {
                if (!timeoutTicket.IsDone) return;
                Require(timeoutTicket.State == BehaviorState.Completed, "Behavior recovers after timeout");
                UnityEngine.SceneManagement.SceneManager.LoadScene("MenuRoom"); Next(6); return;
            }
            if (stage == 6)
            {
                if (elapsed < 2) return;
                UnityEngine.SceneManagement.SceneManager.LoadScene("CommonScene"); Next(7); return;
            }
            if (stage == 7)
            {
                if (elapsed < 3) return;
                var nextClient = UnityEngine.Object.FindObjectOfType<GPTClient>();
                Require(nextClient && nextClient.BuildMessages("Still remember me?").Length == 10, "Conversation context survives scene round trip");
                Require(CompanionMemory.Current.Data.nickname == "测试朋友" && CompanionMemory.Current.Data.notes == "喜欢星星", "Profile survives scene round trip");
                Debug.Log("COMPANION_PIPELINE_VALIDATION_PASSED");
                SessionState.SetBool("CompanionPipelineValidation", false); EditorApplication.Exit(0);
            }
        }
        catch (Exception ex)
        {
            SessionState.SetBool("CompanionPipelineValidation", false);
            Debug.LogException(ex); EditorApplication.Exit(1);
        }
    }
    private static void Next(int next) { stage = next; stageStarted = EditorApplication.timeSinceStartup; }
    private static void Require(bool condition, string check)
    { if (!condition) throw new Exception("Pipeline check failed: " + check); Debug.Log("PIPELINE PASS: " + check); }
}
