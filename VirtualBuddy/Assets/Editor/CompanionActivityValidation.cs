using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Real scene navigation and original resting animation, without microphone/provider calls.
public static class CompanionActivityValidation
{
    private static NavPointSystem nav;
    private static int stage;
    private static double started, since, restStarted;
    private static Vector3 restingPosition, endpoint;
    private static BehaviorTicket<NavPoint> skipped;
    [MenuItem("Paches/验证游荡、歇息与交流保持")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) return;
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Scenes/CommonScene.unity");
        SessionState.SetBool("Paches.ActivityValidation", true); EditorApplication.isPlaying = true;
    }
    [InitializeOnLoadMethod] private static void Resume()
    {
        if (!SessionState.GetBool("Paches.ActivityValidation", false)) return;
        CompanionMemory.UseValidationStore(Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Library/CompanionValidation/activity-" + Guid.NewGuid().ToString("N") + ".json")));
        CompanionSettings.Current.wakeWordEnabled = false;
        stage = 0; started = since = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }
    private static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        try
        {
            double now = EditorApplication.timeSinceStartup;
            if (now - started > 110) throw new Exception("Activity validation timeout at stage " + stage);
            if (stage == 0)
            {
                if (now - since < 2) return;
                nav = UnityEngine.Object.FindObjectOfType<NavPointSystem>();
                Require(nav && nav.agent && nav.agent.isOnNavMesh, "Original scene navigation available");
                Require(nav.wanderingDwellSeconds == 10 && nav.restDurationSeconds == 30 && nav.conversationHoldSeconds == 10,
                    "Production defaults: 10s dwell, 30s rest, 10s conversation hold");
                foreach (var detection in UnityEngine.Object.FindObjectsOfType<FoodDetection>()) detection.enabled = false;
                nav.CancelAllActions(); nav.autonomousEnabled = true;
                nav.GoToNext(); Require(nav.Current != null, "Wandering selects a reachable original point");
                nav.RequestRestWhenWandering(); Next(1); return;
            }
            if (stage == 1)
            {
                if (!nav.IsResting) return;
                Require(nav.agent.isStopped, "Walking interrupted at current position for rest");
                restStarted = now; restingPosition = nav.agent.transform.position;
                Next(2); return;
            }
            if (stage == 2)
            {
                if (nav.IsResting)
                {
                    Require(Vector3.Distance(restingPosition, nav.agent.transform.position) < 0.15f, "Rest stays in place", false);
                    if (now - restStarted > 1) Require(nav.ActiveGesture == "zuo", "Original sitting gesture used for rest", false);
                    return;
                }
                Require(now - restStarted >= 29.8 && now - restStarted < 37, "Rest holds for full thirty seconds then exits");
                Require(!nav.agent.isStopped, "Rest restores NavMesh movement");
                Require(nav.CompletedCount >= 1, "Rest ends by completion rather than timing out");
                Next(3); return;
            }
            if (stage == 3)
            {
                if (nav.Current == null || !nav.IsPerformingAction) return;
                Require(nav.Current.Priority == BehaviorPriority.Autonomous, "Wandering resumes after rest");
                skipped = nav.Current; endpoint = nav.agent.transform.position;
                nav.RequestRestWhenWandering(); Next(4); return;
            }
            if (stage == 4)
            {
                if (!nav.IsResting) return;
                Require(skipped.State == BehaviorState.Cancelled, "Rest due at endpoint skips ongoing action");
                Require(Vector3.Distance(endpoint, nav.agent.transform.position) >= 0.3f,
                    "Next wandering leg departs before being interrupted for rest");
                nav.SetConversationActive(true);
                Require(!nav.IsResting && nav.InConversation && !nav.agent.isStopped, "Conversation preempts rest and restores movement");
                nav.SetConversationActive(false); Next(5); return;
            }
            if (stage == 5)
            {
                if (now - since < 9.8)
                { Require(nav.InConversation && nav.Current == null, "Ten-second exchange hold blocks autonomous wandering", false); return; }
                if (now - since < 10.3) return;
                Require(!nav.InConversation && nav.Current != null && nav.Current.Priority == BehaviorPriority.Autonomous,
                    "Exchange hold expires and wandering resumes");
                Debug.Log("COMPANION_ACTIVITY_VALIDATION_PASSED"); Finish(0);
            }
        }
        catch (Exception ex) { Debug.LogException(ex); Finish(1); }
    }
    private static void Next(int value) { stage = value; since = EditorApplication.timeSinceStartup; }
    private static void Require(bool condition, string message, bool log = true)
    { if (!condition) throw new Exception(message); if (log) Debug.Log("ACTIVITY PASS: " + message); }
    private static void Finish(int code)
    {
        SessionState.SetBool("Paches.ActivityValidation", false); EditorApplication.update -= Tick;
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.isPlaying = false;
    }
}
