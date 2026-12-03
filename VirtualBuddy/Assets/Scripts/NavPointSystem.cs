using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public class NavPointSystem : MonoBehaviour
{
    public NavAgentController agentCtrl;
    public NavMeshAgent agent;
    public List<NavPoint> navFurnitures = new List<NavPoint>();
    public List<NavPoint> navStrollings = new List<NavPoint>();
    public List<NavPoint> navInteractions = new List<NavPoint>();
    public Animator animator;
    public Transform charactertf;
    [Range(0, 10)] public int weightStrolling = 2;
    public bool autonomousEnabled = true;
    public float wanderingDwellSeconds = 10f;
    public float restDurationSeconds = 30f;
    public float restIntervalMin = 60f, restIntervalMax = 90f;
    public float conversationHoldSeconds = 10f;
    public float conversationFollowRange = 4.5f;
    public float conversationFollowDistance = 4f;
    public float conversationFrontDistance = 3f;
    [SerializeField] private int conversationDistanceVersion;
    public event Action ConversationEnded;
    public bool ConversationDismissed { get; private set; }
    public string ConversationDistanceStatus { get; private set; } = "";
    public string restGesture = "zuo";
    public bool InConversation => activity.IsConversation(Now);
    public bool IsResting => activity.Resting;
    public string ActivityMode => InConversation ? "交流" : IsResting ? "歇息" : "游荡";
    public string endTriggerName = "EndAction";
    public string idleStateName = "idle";
    public float arrivalTimeout = 30f;
    public float actionTimeout = 30f;
    public float animationExitTimeout = 5f;
    public float queueTimeout = 20f;
    public float stuckTimeout = 6f;
    public string LastOutcome { get; private set; } = "Idle";
    public BehaviorTicket<NavPoint> Current => scheduler.Current;
    public int PendingCount => scheduler.PendingCount;
    public long CompletedCount { get; private set; }
    public long TimedOutCount { get; private set; }
    private readonly BehaviorScheduler<NavPoint> scheduler = new BehaviorScheduler<NavPoint>();
    private BehaviorTicket<NavPoint> executing;
    private Coroutine action;
    private bool performing;
    private double retryAt, arrivedBy, lastProgress;
    private Vector3 lastPosition;
    private Vector3 departurePosition;
    private NavPoint lastWanderPoint, restPoint;
    private long restTicketId;
    private bool restoreStopped;
    private bool conversationHeldLastFrame, communicationActive;
    private readonly CompanionActivityCycle activity = new CompanionActivityCycle();
    public string ActiveGesture { get; private set; } = "";
    public bool IsPerformingAction => performing;
    private sealed class ResponseOptions { public BehaviorTicket<NavPoint> ticket; public string gesture; public float seconds; }
    private readonly Dictionary<long, ResponseOptions> responses = new Dictionary<long, ResponseOptions>();
    private double nextReplan;
    private Transform conversationPlayer;
    private bool followingConversation, hasPlayerPosition;
    private bool conversationApproachPending;
    private Vector3 previousPlayerPosition;
    private double nextFollowReplan, playerMovingUntil;
    public void SetConversationPlayer(Transform player)
    {
        if (conversationPlayer != player) hasPlayerPosition = false;
        conversationPlayer = player;
    }
    public void EnsureReferences() { ResolveReferences(); }
    public bool IsReachable(NavPoint point) { ResolveReferences(); return TryPath(point, out _); }
    public bool SupportsGesture(string trigger)
    {
        if (!animator) return false;
        foreach (var p in animator.parameters)
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == trigger) return true;
        return false;
    }
    public BehaviorTicket<NavPoint> RequestResponse(NavPoint point, string gesture, float seconds,
        BehaviorPriority priority = BehaviorPriority.Conversation)
    {
        var ticket = RequestPoint(point, priority);
        if (ticket != null && !ticket.IsDone) responses[ticket.Id] = new ResponseOptions {
            ticket = ticket, gesture = gesture, seconds = Mathf.Clamp(seconds, 0.5f, 10) };
        return ticket;
    }
    public CompanionFacingController Facing { get; private set; }
    private static double Now => Time.realtimeSinceStartupAsDouble;

    private void Awake()
    {
        // Old serialized scene/component values override C# field initializers.
        if (conversationDistanceVersion < 1)
        {
            conversationFrontDistance = 3f; conversationFollowDistance = 4f;
            conversationDistanceVersion = 1;
        }
    }
    private void Start() { ResolveReferences(); activity.ScheduleRest(Now, NextRestInterval()); }
    private float NextRestInterval() => UnityEngine.Random.Range(Mathf.Max(1, restIntervalMin), Mathf.Max(restIntervalMin, restIntervalMax, 1));
    public void RequestRestWhenWandering()
    { if (!IsResting) activity.ScheduleRest(Now - 1, 0); }
    public void SetConversationActive(bool active)
    {
        active = active && !ConversationDismissed;
        if (active && !InConversation) conversationApproachPending = true;
        activity.SetConversation(active, Now, conversationHoldSeconds);
        if (active != communicationActive)
            activity.ScheduleRest(Now + (active ? 0 : conversationHoldSeconds), NextRestInterval());
        communicationActive = active;
        if (active)
        {
            if (scheduler.Current != null && scheduler.Current.Priority == BehaviorPriority.Autonomous)
            { scheduler.CancelThrough(BehaviorPriority.Autonomous, Now); Synchronize(); }
        }
        else if (conversationHeldLastFrame && !InConversation)
        {
            // Long response navigation must not extend the ten seconds after speech finishes.
            if (scheduler.Current != null && scheduler.Current.Priority == BehaviorPriority.Conversation)
            { scheduler.Finish(scheduler.Current.Id, BehaviorState.Cancelled, Now); Synchronize(); }
            retryAt = Now;
            ConversationEnded?.Invoke();
        }
        conversationHeldLastFrame = InConversation;
    }
    private void ResolveReferences()
    {
        if (!agentCtrl) agentCtrl = GetComponent<NavAgentController>();
        if (!agent && agentCtrl) agent = agentCtrl.agent;
        if (!agent) agent = GetComponent<NavMeshAgent>();
        if (!animator) animator = GetComponentInChildren<Animator>();
        if (!charactertf) charactertf = transform;
        if (!Facing) Facing = GetComponent<CompanionFacingController>();
        if (!Facing) Facing = gameObject.AddComponent<CompanionFacingController>();
        Facing.Configure(charactertf, agent);
    }
    private void Update()
    {
        scheduler.Tick(Now); Synchronize();
        var expired = new List<long>();
        foreach (var entry in responses) if (entry.Value.ticket.IsDone) expired.Add(entry.Key);
        foreach (long id in expired) responses.Remove(id);
        if (UpdateConversationFollow()) return;
        var restDecision = activity.DecideRest(Now,
            autonomousEnabled && executing != null && executing.Priority == BehaviorPriority.Autonomous,
            performing, agent && Vector3.Distance(agent.transform.position, departurePosition) >= 0.35f);
        if (restDecision == CompanionRestDecision.StartNextWalk)
        {
            scheduler.Finish(executing.Id, BehaviorState.Cancelled, Now); Synchronize();
            GoToNext(); return;
        }
        if (restDecision == CompanionRestDecision.RestHere) { BeginRest(); return; }
        if (executing == null)
        { if (autonomousEnabled && !InConversation && Now >= retryAt) GoToNext(); return; }
        if (!executing.Target || !agent || !agent.enabled || !agent.isOnNavMesh)
        { Finish(BehaviorState.Rejected); return; }
        if (executing.Target.followsPlayer && Now >= nextReplan)
        {
            nextReplan = Now + 0.3;
            if (Vector3.Distance(agent.destination, executing.Target.transform.position) > 0.4f && TryPath(executing.Target, out var updated))
            {
                // A player-relative action must resume walking when its target moves,
                // including after arrival while the response gesture is running.
                if (agent.SetPath(updated))
                {
                    if (performing)
                    {
                        if (action != null) { StopCoroutine(action); action = null; }
                        Facing.ClearPointTarget(executing.Target.lookAtTarget);
                        performing = false; ActiveGesture = ""; Trigger(endTriggerName);
                    }
                    arrivedBy = Now + Mathf.Max(0.1f, arrivalTimeout);
                    lastProgress = Now; lastPosition = agent.transform.position;
                }
            }
        }
        if (performing) return;
        if (Now >= arrivedBy || (!agent.pathPending && agent.hasPath && agent.pathStatus != NavMeshPathStatus.PathComplete))
        { Finish(BehaviorState.TimedOut); return; }
        if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.05f &&
            (!agent.hasPath || agent.velocity.sqrMagnitude < 0.01f))
        { performing = true; action = StartCoroutine(DoPointAction(executing)); return; }
        if (Vector3.Distance(agent.transform.position, lastPosition) > 0.05f)
        { lastPosition = agent.transform.position; lastProgress = Now; }
        else if (Now - lastProgress >= Mathf.Max(0.1f, stuckTimeout)) Finish(BehaviorState.TimedOut);
    }
    private bool UpdateConversationFollow()
    {
        if (conversationPlayer)
        {
            Vector3 movement = conversationPlayer.position - previousPlayerPosition; movement.y = 0;
            if (hasPlayerPosition && movement.magnitude > Mathf.Max(0.001f, Time.deltaTime * 0.1f))
                playerMovingUntil = Now + 0.5;
            previousPlayerPosition = conversationPlayer.position; hasPlayerPosition = true;
        }
        bool available = agent && agent.enabled && agent.isOnNavMesh;
        bool allowed = available && InConversation && !ConversationDismissed && conversationPlayer &&
            (executing == null || executing.Priority <= BehaviorPriority.Attention);
        Vector3 offset = conversationPlayer && agent ? conversationPlayer.position - agent.transform.position : Vector3.zero;
        offset.y = 0;
        if (!allowed)
        {
            if (followingConversation && available)
            {
                agent.ResetPath();
                if (executing != null && TryPath(executing.Target, out var resume)) agent.SetPath(resume);
                arrivedBy = Now + Mathf.Max(0.1f, arrivalTimeout);
                lastProgress = Now; lastPosition = agent.transform.position;
            }
            followingConversation = false;
            return false;
        }
        if (!followingConversation && !conversationApproachPending && offset.magnitude <= Mathf.Max(0.5f, conversationFollowRange)) return false;
        if (!followingConversation)
        {
            followingConversation = true;
            if (action != null) { StopCoroutine(action); action = null; }
            if (Facing && executing != null) Facing.ClearPointTarget(executing.Target ? executing.Target.lookAtTarget : null);
            performing = false; ActiveGesture = ""; Trigger(endTriggerName);
            nextFollowReplan = 0;
        }
        bool moving = !conversationApproachPending && Now < playerMovingUntil;
        if (Now >= nextFollowReplan)
        {
            nextFollowReplan = Now + 0.3;
            if (TryConversationPath(moving, out var path, out var destination, true))
            {
                agent.isStopped = false;
                if (!agent.hasPath || Vector3.Distance(agent.destination, destination) > 0.4f) agent.SetPath(path);
                Vector3 remaining = agent.transform.position - destination; remaining.y = 0;
                if (remaining.magnitude <= agent.stoppingDistance + 0.2f) conversationApproachPending = false;
            }
            else agent.ResetPath();
        }
        LastOutcome = (moving ? "Following behind player / " : "Approaching player front / ") + ConversationDistanceStatus;
        return true;
    }
    private static readonly float[] ConversationAngles = { 0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75 };
    public bool TryConversationPath(bool behind, out NavMeshPath path, out Vector3 destination, bool report = false)
    {
        path = null; destination = Vector3.zero;
        Transform player = conversationPlayer ? conversationPlayer :
            (CompanionRuntime.PlayerCamera ? CompanionRuntime.PlayerCamera.transform : null);
        if (!player || !agent || !agent.enabled || !agent.isOnNavMesh) return false;
        float distance = Mathf.Max(0.5f, behind ? conversationFollowDistance : conversationFrontDistance);
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        // Locate the player's floor, independently of the actor's pivot/floor.
        if (!TryGroundBelow(player.position + Vector3.up * 0.1f, 12f, out var playerFloor))
        {
            if (report) ConversationDistanceStatus = $"面前设置 {conversationFrontDistance:F1}m / 身后设置 {conversationFollowDistance:F1}m：未找到用户脚下地面";
            return false;
        }
        Vector3 origin = player.position; origin.y = playerFloor.y;
        Vector3 forward = Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.ProjectOnPlane(player.up, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        if (behind) forward = -forward;
        float actual = Vector3.ProjectOnPlane(agent.transform.position - origin, Vector3.up).magnitude;
        foreach (float angle in ConversationAngles)
        {
            Vector3 candidate = origin + Quaternion.AngleAxis(angle, Vector3.up) * forward * distance;
            // A stair/ramp target may be above or below the player's current floor.
            if (!TryGroundBelow(candidate + Vector3.up * 1.5f, 8f, out var candidateFloor)) continue;
            candidate.y = candidateFloor.y;
            // Do not snap a distant request back onto an old point near the player.
            if (!NavMesh.SamplePosition(candidate, out var hit, 0.4f, filter)) continue;
            float resolvedDistance = Vector3.ProjectOnPlane(hit.position - origin, Vector3.up).magnitude;
            if (resolvedDistance < distance - 0.4f) continue;
            var candidatePath = new NavMeshPath();
            if (!agent.CalculatePath(hit.position, candidatePath) || candidatePath.status != NavMeshPathStatus.PathComplete) continue;
            path = candidatePath; destination = hit.position;
            if (report) ConversationDistanceStatus = $"面前设置 {conversationFrontDistance:F1}m / 身后设置 {conversationFollowDistance:F1}m / 当前实测 {actual:F1}m / 导航目标 {resolvedDistance:F1}m";
            return true;
        }
        if (report) ConversationDistanceStatus = $"面前设置 {conversationFrontDistance:F1}m / 身后设置 {conversationFollowDistance:F1}m / 当前实测 {actual:F1}m：未找到完整可达路径（检查台阶或楼层导航连接）";
        return false;
    }
    private bool TryGroundBelow(Vector3 start, float depth, out Vector3 ground)
    {
        ground = default;
        var hits = Physics.RaycastAll(start, Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var hit in hits)
        {
            if (hit.normal.y < 0.5f || hit.collider.GetComponentInParent<CharacterController>() ||
                hit.collider.GetComponentInParent<NavMeshAgent>() ||
                (hit.rigidbody && !hit.rigidbody.isKinematic)) continue;
            ground = hit.point; return true;
        }
        return false;
    }
    public void GoToNext()
    {
        retryAt = Now + 1;
        if (!autonomousEnabled || InConversation || IsResting || scheduler.Current != null || scheduler.PendingCount > 0) return;
        var state = CompanionMemory.Current.Data;
        float chance = Mathf.Clamp01(weightStrolling / 10f * Mathf.Lerp(0.5f, 1.5f,
            (state.personality.energy + state.personality.curiosity) * 0.5f));
        var primary = UnityEngine.Random.value < chance ? navStrollings : navFurnitures;
        var secondary = primary == navStrollings ? navFurnitures : navStrollings;
        var point = Pick(primary) ?? Pick(secondary);
        if (point)
        {
            var ticket = RequestPoint(point, BehaviorPriority.Autonomous, false);
            if (ticket != null && !ticket.IsDone)
            {
                lastWanderPoint = point;
                responses[ticket.Id] = new ResponseOptions { ticket = ticket, gesture = point.animTriggerName,
                    seconds = Mathf.Max(0.5f, wanderingDwellSeconds) };
            }
        }
    }
    private NavPoint Pick(List<NavPoint> points)
    {
        if (points == null) return null;
        var valid = points.FindAll(p => p && p != lastWanderPoint && p.gameObject.activeInHierarchy &&
            agent && Vector3.Distance(agent.transform.position, p.transform.position) >= 0.75f && IsReachable(p));
        return valid.Count == 0 ? null : valid[UnityEngine.Random.Range(0, valid.Count)];
    }
    public BehaviorTicket<NavPoint> RequestActionByName(string name, BehaviorPriority priority = BehaviorPriority.Conversation)
    {
        var target = navInteractions == null ? null : navInteractions.Find(p => p && p.pointName == name);
        if (!target) { LastOutcome = "Unknown/unconfigured action: " + name; return null; }
        return RequestPoint(target, priority);
    }
    public void GoToPointByName(string name) { RequestActionByName(name); }
    public void GoToPointByNavPoint(NavPoint point) { RequestPoint(point, BehaviorPriority.User); }
    public void GoToItem(NavPoint point) { TryGoToItem(point); }
    public bool TryGoToItem(NavPoint point)
    {
        // A collision is consumed only if the action can start immediately.
        // Otherwise retain the food/toy so a rejected command cannot silently consume it.
        var ticket = RequestPoint(point, BehaviorPriority.Physical, false);
        return ticket != null && ticket.State == BehaviorState.Running;
    }
    public BehaviorTicket<NavPoint> RequestPoint(NavPoint point, BehaviorPriority priority, bool allowQueue = true)
    { return SubmitPoint(point, priority, allowQueue, 0); }
    private BehaviorTicket<NavPoint> SubmitPoint(NavPoint point, BehaviorPriority priority, bool allowQueue, float minimumActionBudget)
    {
        ResolveReferences();
        if (ConversationDismissed && priority == BehaviorPriority.Conversation) return null;
        if (!point || !point.gameObject.activeInHierarchy || !agent || !agent.enabled || !agent.isOnNavMesh) return null;
        if (scheduler.Current != null && scheduler.Current.Target == point && scheduler.Current.Priority == priority) return null;
        if (!TryPath(point, out _)) { LastOutcome = "Unreachable: " + point.name; return null; }
        double duration = Mathf.Max(0.1f, arrivalTimeout) + Mathf.Max(0.1f, actionTimeout, minimumActionBudget) + Mathf.Max(0.1f, animationExitTimeout) + 2;
        var ticket = scheduler.Submit(point, priority, Now, Mathf.Max(0.1f, queueTimeout), duration, allowQueue);
        Synchronize(); return ticket;
    }
    private bool TryPath(NavPoint point, out NavMeshPath path)
    {
        path = null;
        if (point && point.followsPlayer)
        {
            bool reachable = TryConversationPath(false, out path, out var destination);
            if (reachable) point.transform.position = destination;
            return reachable;
        }
        if (!point || !agent || !agent.enabled || !agent.isOnNavMesh ||
            !NavMesh.SamplePosition(point.transform.position, out var hit, 1.5f, agent.areaMask)) return false;
        path = new NavMeshPath();
        return agent.CalculatePath(hit.position, path) && path.status == NavMeshPathStatus.PathComplete;
    }
    private void Synchronize()
    {
        if (executing == scheduler.Current) return;
        StopExecution();
        // Discard destroyed/unreachable queued targets without blocking later valid work.
        for (int attempt = 0; scheduler.Current != null && attempt < 9; attempt++)
        {
            var ticket = scheduler.Current;
            if (TryPath(ticket.Target, out var path) && agent.SetPath(path))
            {
                executing = ticket; arrivedBy = Now + Mathf.Max(0.1f, arrivalTimeout);
                departurePosition = agent.transform.position;
                lastProgress = Now; lastPosition = agent.transform.position;
                LastOutcome = "Running " + ticket.Target.pointName + " (" + ticket.Priority + ")"; return;
            }
            scheduler.Finish(ticket.Id, BehaviorState.Rejected, Now);
        }
        retryAt = Now + 1;
    }
    private void StopExecution()
    {
        bool wasResting = executing != null && executing.Id == restTicketId;
        if (action != null) { StopCoroutine(action); action = null; }
        if (executing != null) LastOutcome = executing.State.ToString();
        executing = null; performing = false; ActiveGesture = ""; Trigger(endTriggerName);
        if (agent && agent.enabled && agent.isOnNavMesh) agent.ResetPath();
        if (wasResting)
        {
            if (agent && agent.enabled && agent.isOnNavMesh) agent.isStopped = restoreStopped;
            restTicketId = 0; activity.EndRest(Now, NextRestInterval());
        }
    }
    private void BeginRest()
    {
        if (executing == null || executing.Priority != BehaviorPriority.Autonomous) return;
        scheduler.Finish(executing.Id, BehaviorState.Cancelled, Now); Synchronize();
        if (!restPoint)
        {
            var anchor = new GameObject("Paches Rest In Place"); anchor.transform.SetParent(transform, false);
            restPoint = anchor.AddComponent<NavPoint>(); restPoint.pointName = "歇息";
        }
        restPoint.transform.position = agent.transform.position;
        float duration = Mathf.Max(0.5f, restDurationSeconds);
        var ticket = SubmitPoint(restPoint, BehaviorPriority.Autonomous, false, duration);
        if (ticket == null || ticket.IsDone) { activity.ScheduleRest(Now, 5); return; }
        restTicketId = ticket.Id; activity.BeginRest();
        restoreStopped = agent.isStopped; agent.ResetPath(); agent.isStopped = true; agent.velocity = Vector3.zero;
        responses[ticket.Id] = new ResponseOptions { ticket = ticket, seconds = duration,
            gesture = SupportsGesture(restGesture) ? restGesture : "" };
        LastOutcome = "Resting in place";
    }
    private void Finish(BehaviorState state)
    {
        if (executing != null)
        {
            if (state == BehaviorState.Completed) CompletedCount++;
            if (state == BehaviorState.TimedOut) TimedOutCount++;
            scheduler.Finish(executing.Id, state, Now);
        }
        Synchronize(); retryAt = Now + 1;
    }
    private IEnumerator DoPointAction(BehaviorTicket<NavPoint> ticket)
    {
        var point = ticket.Target;
        Facing.SetPointTarget(point.lookAtTarget);
        try
        {
            if (animator && !string.IsNullOrEmpty(endTriggerName)) animator.ResetTrigger(endTriggerName);
            if (point.lookAtTarget)
            {
                double end = Now + 1;
                while (!Facing.IsFacingPlayer && !Facing.IsAligned(point.lookAtTarget) && Now < end) yield return null;
            }
            responses.TryGetValue(ticket.Id, out var response);
            ActiveGesture = response != null ? response.gesture : point.animTriggerName;
            Trigger(ActiveGesture);
            float duration = response != null ? response.seconds : Mathf.Max(0, point.waitAfterArrival);
            float limit = ticket.Id == restTicketId ? duration : Mathf.Max(0.1f, actionTimeout);
            double until = Now + Mathf.Min(duration, limit);
            while (Now < until) yield return null;
            Trigger(endTriggerName);
            double exitBy = Now + Mathf.Max(0.1f, animationExitTimeout);
            while (animator && !animator.GetCurrentAnimatorStateInfo(0).IsName(idleStateName) && Now < exitBy) yield return null;
            bool expired = duration > limit || (animator && !animator.GetCurrentAnimatorStateInfo(0).IsName(idleStateName));
            action = null; Finish(expired ? BehaviorState.TimedOut : BehaviorState.Completed);
        }
        finally { if (Facing) Facing.ClearPointTarget(point ? point.lookAtTarget : null); }
    }
    private void Trigger(string name)
    {
        if (!animator || string.IsNullOrEmpty(name)) return;
        foreach (var parameter in animator.parameters)
            if (parameter.type == AnimatorControllerParameterType.Trigger && parameter.name == name)
            { animator.SetTrigger(name); return; }
    }
    public void Cancel(long id)
    { scheduler.Finish(id, BehaviorState.Cancelled, Now); Synchronize(); }
    public void CancelConversationActions()
    {
        EndConversationFollow();
        scheduler.CancelThrough(BehaviorPriority.Conversation, Now); Synchronize(); retryAt = Now + 2;
    }
    public void CancelAllActions()
    {
        EndConversationFollow();
        scheduler.CancelAll(Now); Synchronize(); retryAt = Now + 2;
    }
    private void EndConversationFollow()
    {
        conversationApproachPending = false;
        activity.EndConversation();
        if (followingConversation && agent && agent.enabled && agent.isOnNavMesh) agent.ResetPath();
        followingConversation = false;
    }
    public void DismissConversation(bool announce = true)
    {
        bool shouldAnnounce = announce && !ConversationDismissed;
        ConversationDismissed = true;
        CancelConversationActions();
        communicationActive = false; conversationHeldLastFrame = false;
        LastOutcome = "Player dismissed conversation follow";
        if (shouldAnnounce) ConversationEnded?.Invoke();
    }
    public void ResumeConversation()
    {
        ConversationDismissed = false;
        conversationApproachPending = true;
        nextFollowReplan = 0;
    }
    private void OnDisable() { CancelAllActions(); }
}
