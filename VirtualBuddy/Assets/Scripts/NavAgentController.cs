using UnityEngine;
using UnityEngine.AI;

public class NavAgentController : MonoBehaviour
{
    public NavMeshAgent agent;
    public Animator animator;
    private void Update()
    {
        if (animator && agent && agent.enabled && agent.isOnNavMesh)
            animator.SetFloat("speed", agent.velocity.magnitude);
    }
    public void MoveTo(Vector3 destination)
    {
        if (agent && agent.enabled && agent.isOnNavMesh) agent.SetDestination(destination);
    }
    public void MoveTo(NavPoint point) { if (point) MoveTo(point.transform.position); }
}
