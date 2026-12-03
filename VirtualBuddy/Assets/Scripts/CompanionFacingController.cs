using UnityEngine;
using UnityEngine.AI;

// Owns actor yaw so conversation attention, point orientation and NavMesh cannot fight.
public class CompanionFacingController : MonoBehaviour
{
    public float turnSpeed = 240f;
    public bool IsFacingPlayer => conversation && player;
    private Transform character, player, pointTarget;
    private NavMeshAgent agent;
    private bool conversation, originalAgentRotation;

    public void Configure(Transform actor, NavMeshAgent navigation)
    {
        character = actor ? actor : transform;
        if (agent == navigation) return;
        if (agent) agent.updateRotation = originalAgentRotation;
        agent = navigation;
        if (agent) originalAgentRotation = agent.updateRotation;
    }
    public void SetConversationTarget(Transform target, bool active)
    { player = target; conversation = active && target; UpdateRotationOwner(); }
    public void SetPointTarget(Transform target) { pointTarget = target; UpdateRotationOwner(); }
    public void ClearPointTarget(Transform target)
    { if (pointTarget == target) pointTarget = null; UpdateRotationOwner(); }
    private void UpdateRotationOwner()
    { if (agent) agent.updateRotation = (IsFacingPlayer || pointTarget) ? false : originalAgentRotation; }
    public bool IsAligned(Transform target, float tolerance = 2f)
    {
        if (!character || !target) return true;
        Vector3 direction = target.position - character.position; direction.y = 0;
        return direction.sqrMagnitude < 0.001f || Quaternion.Angle(character.rotation, Quaternion.LookRotation(direction)) <= tolerance;
    }
    private void LateUpdate()
    {
        Transform target = IsFacingPlayer ? player : pointTarget;
        UpdateRotationOwner();
        if (!character || !target) return;
        Vector3 direction = target.position - character.position; direction.y = 0;
        if (direction.sqrMagnitude < 0.001f) return;
        character.rotation = Quaternion.RotateTowards(character.rotation, Quaternion.LookRotation(direction), Mathf.Max(1, turnSpeed) * Time.deltaTime);
    }
    private void OnDisable() { if (agent) agent.updateRotation = originalAgentRotation; }
}
