using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
// Executes a LangChain tool plan. Scene assets remain authoritative; no keyword/action parser.
public class CompanionPresentation : MonoBehaviour
{
    [Serializable] public class Point { public string id, label; }
    [Serializable] public class Capabilities { public Point[] points; public string[] gestures; public string currentBehavior, recentInteraction; }
    public NavPointSystem Navigation { get; private set; }
    public CharacterExpressionManager Expressions { get; private set; }
    public string LastPlan { get; private set; } = "";
    private TTSManager voice;
    private readonly Dictionary<string, NavPoint> points = new Dictionary<string, NavPoint>();
    private readonly List<NavPoint> playerPoints = new List<NavPoint>();
    private NavPoint stationary;
    private NavPoint physicalAnchor;
    private string recentInteraction = "";
    private double interactionAt;
    private double nextPlayerPointUpdate;
    public void Configure(NavPointSystem navigation, TTSManager tts)
    {
        Navigation = navigation; voice = tts; navigation.EnsureReferences();
        if (navigation.animator)
        {
            Expressions = navigation.animator.GetComponent<CharacterExpressionManager>();
            if (!Expressions) Expressions = navigation.animator.gameObject.AddComponent<CharacterExpressionManager>();
            Expressions.Configure(Resources.Load<CompanionPresentationProfile>("PachesPresentation"), navigation.animator);
        }
        voice.BindActor(navigation.agent ? navigation.agent.transform : navigation.charactertf, navigation.animator);
        foreach (var list in new[] { navigation.navFurnitures, navigation.navInteractions, navigation.navStrollings })
            if (list != null) foreach (var point in list)
            {
                if (!point || points.ContainsValue(point)) continue;
                points.Add("point_" + points.Count, point);
                for (Transform parent = point.transform.parent; parent; parent = parent.parent)
                    if (parent.name == "NavInteraction") { playerPoints.Add(point); point.followsPlayer = true; break; }
            }
        var anchor = new GameObject("Paches Stay Response"); anchor.transform.SetParent(transform, false);
        stationary = anchor.AddComponent<NavPoint>(); stationary.pointName = "Stay";
        var physical = new GameObject("Paches Physical Response"); physical.transform.SetParent(transform, false);
        physicalAnchor = physical.AddComponent<NavPoint>(); physicalAnchor.pointName = "Physical interaction";
    }
    public Capabilities Snapshot()
    {
        var available = new List<Point>();
        foreach (var entry in points)
            if (entry.Value && Navigation.IsReachable(entry.Value))
                available.Add(new Point { id = entry.Key, label = entry.Value.pointName + " / " + entry.Value.name +
                    " / gesture: " + entry.Value.animTriggerName + (playerPoints.Contains(entry.Value) ? " / near player" : "") });
        var gestures = new List<string>();
        if (Navigation.animator) foreach (var p in Navigation.animator.parameters)
            if (p.type == AnimatorControllerParameterType.Trigger && p.name != "EndAction" && p.name != "zou") gestures.Add(p.name);
        return new Capabilities { points = available.ToArray(), gestures = gestures.ToArray(),
            currentBehavior = Navigation.ActivityMode + " / " + Navigation.LastOutcome,
            recentInteraction = Time.realtimeSinceStartupAsDouble - interactionAt < 120 ? recentInteraction : "" };
    }
    public void NotifyInteraction(string interaction)
    { recentInteraction = interaction; interactionAt = Time.realtimeSinceStartupAsDouble; }
    // Immediate tactile reflexes keep their existing UnityEvents and outrank conversation.
    // The next LangChain turn receives this event plus the updated persistent emotion.
    public bool PhysicalGesture(Animator actor, string gesture)
    {
        if (actor != Navigation.animator || !Navigation.SupportsGesture(gesture)) return false;
        NotifyInteraction("Player interaction: " + gesture);
        if (gesture == "EndAction") { Navigation.CancelAllActions(); return true; }
        physicalAnchor.transform.position = Navigation.agent.transform.position;
        physicalAnchor.lookAtTarget = CompanionRuntime.PlayerCamera ? CompanionRuntime.PlayerCamera.transform : null;
        var ticket = Navigation.RequestResponse(physicalAnchor, gesture, 3.5f, BehaviorPriority.Physical);
        if (ticket != null && !ticket.IsDone) CompanionMemory.Current.RecordInteraction(gesture == "momo" || gesture == "beimomo" || gesture == "happy");
        return true;
    }
    public BehaviorTicket<NavPoint> Execute(PachesResponse plan)
    {
        if (plan.orchestration != "langchain.respond.v1") { LastPlan = "Rejected: missing LangChain plan"; return null; }
        if (!string.IsNullOrEmpty(plan.gesture) && !Navigation.SupportsGesture(plan.gesture))
        { LastPlan = "Rejected: unavailable gesture"; return null; }
        NavPoint target = stationary;
        if (!string.IsNullOrEmpty(plan.destination) && (!points.TryGetValue(plan.destination, out target) || !target))
        { LastPlan = "Rejected: stale point"; return null; }
        if (target == stationary)
        {
            target.followsPlayer = Navigation.InConversation && !Navigation.ConversationDismissed;
            target.transform.position = Navigation.agent.transform.position;
            target.lookAtTarget = CompanionRuntime.PlayerCamera ? CompanionRuntime.PlayerCamera.transform : null;
        }
        LastPlan = plan.emotion + " / " + plan.voice_style + " / " + plan.gesture + " -> " + target.pointName;
        return Navigation.RequestResponse(target, plan.gesture, plan.duration);
    }
    private void Update()
    {
        if (!Navigation) return;
        if (Expressions)
        {
            Expressions.SetMood(CompanionMemory.Current.Data.emotion);
            Expressions.SetPresentation(Navigation.IsPerformingAction ? Navigation.ActiveGesture : "",
                Navigation.Current != null && Navigation.Current.Priority >= BehaviorPriority.Physical,
                voice && voice.Current != null && voice.Current.State == SpeechState.Playing);
        }
        var camera = CompanionRuntime.PlayerCamera;
        if (camera && Navigation.agent && Time.realtimeSinceStartupAsDouble >= nextPlayerPointUpdate)
        {
            nextPlayerPointUpdate = Time.realtimeSinceStartupAsDouble + 0.3;
            if (Navigation.TryConversationPath(false, out _, out var position))
                foreach (var point in playerPoints) if (point)
                { point.transform.position = position; point.lookAtTarget = camera.transform; point.followsPlayer = true; }
        }
    }
}
