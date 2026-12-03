using System;
using System.Collections.Generic;

public enum BehaviorPriority { Autonomous = 0, Conversation = 30, Attention = 40, Physical = 60, User = 100 }
public enum BehaviorState { Queued, Running, Completed, Cancelled, TimedOut, Rejected }

public sealed class BehaviorTicket<T> where T : class
{
    public long Id { get; internal set; }
    public T Target { get; internal set; }
    public BehaviorPriority Priority { get; internal set; }
    public BehaviorState State { get; internal set; }
    public double ExpiresAt { get; internal set; }
    public double Deadline { get; internal set; }
    internal double Duration;
    public bool IsDone => State != BehaviorState.Queued && State != BehaviorState.Running;
}

// Pure scheduling policy, independent of Animator/NavMesh and tested without a scene.
public sealed class BehaviorScheduler<T> where T : class
{
    private readonly List<BehaviorTicket<T>> queue = new List<BehaviorTicket<T>>();
    private long nextId;
    public BehaviorTicket<T> Current { get; private set; }
    public int PendingCount => queue.Count;
    public int Capacity { get; set; } = 8;

    public BehaviorTicket<T> Submit(T target, BehaviorPriority priority, double now, double queueLifetime, double duration, bool allowQueue = true)
    {
        Tick(now);
        var ticket = new BehaviorTicket<T> { Id = ++nextId, Target = target, Priority = priority,
            State = BehaviorState.Queued, ExpiresAt = now + Math.Max(0.1, queueLifetime), Duration = Math.Max(0.1, duration) };
        if (target == null) ticket.State = BehaviorState.Rejected;
        else if (Current == null) Start(ticket, now);
        else if (priority > Current.Priority)
        { Current.State = BehaviorState.Cancelled; Start(ticket, now); }
        else if (!allowQueue || queue.Count >= Capacity) ticket.State = BehaviorState.Rejected;
        else queue.Add(ticket);
        return ticket;
    }
    private void Start(BehaviorTicket<T> ticket, double now)
    { ticket.State = BehaviorState.Running; ticket.Deadline = now + ticket.Duration; Current = ticket; }
    public void Tick(double now)
    {
        if (Current != null && now >= Current.Deadline)
        { Current.State = BehaviorState.TimedOut; Current = null; }
        for (int i = queue.Count - 1; i >= 0; i--)
            if (now >= queue[i].ExpiresAt) { queue[i].State = BehaviorState.TimedOut; queue.RemoveAt(i); }
        if (Current != null || queue.Count == 0) return;
        int best = 0;
        for (int i = 1; i < queue.Count; i++)
            if (queue[i].Priority > queue[best].Priority) best = i;
        var next = queue[best]; queue.RemoveAt(best); Start(next, now);
    }
    public void Finish(long id, BehaviorState state, double now)
    {
        if (state == BehaviorState.Running || state == BehaviorState.Queued) throw new ArgumentException("Expected a terminal state.");
        if (Current != null && Current.Id == id) { Current.State = state; Current = null; }
        else
            for (int i = queue.Count - 1; i >= 0; i--)
                if (queue[i].Id == id) { queue[i].State = state; queue.RemoveAt(i); }
        Tick(now);
    }
    public void CancelThrough(BehaviorPriority priority, double now)
    {
        if (Current != null && Current.Priority <= priority) { Current.State = BehaviorState.Cancelled; Current = null; }
        for (int i = queue.Count - 1; i >= 0; i--)
            if (queue[i].Priority <= priority) { queue[i].State = BehaviorState.Cancelled; queue.RemoveAt(i); }
        Tick(now);
    }
    public void CancelAll(double now) { CancelThrough(BehaviorPriority.User, now); }
}
