using System;

// Clock-driven policy, independent of Unity navigation and animation.
public enum CompanionRestDecision { None, RestHere, StartNextWalk }
public sealed class CompanionActivityCycle
{
    private bool talking, restAfterDeparture;
    private double conversationUntil, restDue = double.PositiveInfinity;
    public bool Resting { get; private set; }
    public bool IsConversation(double now) => talking || now < conversationUntil;
    public void EndConversation()
    {
        talking = false; conversationUntil = double.NegativeInfinity;
        restAfterDeparture = false;
    }
    public void SetConversation(bool active, double now, double holdSeconds)
    {
        if (active) restAfterDeparture = false;
        else if (talking) conversationUntil = now + Math.Max(0, holdSeconds);
        talking = active;
    }
    public void ScheduleRest(double now, double interval)
    { restDue = now + Math.Max(0.1, interval); restAfterDeparture = false; }
    public CompanionRestDecision DecideRest(double now, bool autonomous, bool performing, bool departed)
    {
        if (IsConversation(now) || Resting || !autonomous) return CompanionRestDecision.None;
        if (restAfterDeparture)
            return !performing && departed ? CompanionRestDecision.RestHere : CompanionRestDecision.None;
        if (now < restDue) return CompanionRestDecision.None;
        if (performing) { restAfterDeparture = true; return CompanionRestDecision.StartNextWalk; }
        return CompanionRestDecision.RestHere;
    }
    public void BeginRest() { Resting = true; restAfterDeparture = false; restDue = double.PositiveInfinity; }
    public void EndRest(double now, double interval) { Resting = false; ScheduleRest(now, interval); }
}
