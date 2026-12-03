using UnityEngine;

public class ExpressionStateBehaviour : StateMachineBehaviour
{
    [SerializeField] private Material expressionMaterial;
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        var expressions = animator.GetComponent<CharacterExpressionManager>();
        if (expressions) { expressions.SetAnimationExpression(expressionMaterial); return; }
        var renderer = animator.GetComponentInChildren<SkinnedMeshRenderer>();
        if (renderer && expressionMaterial) renderer.sharedMaterial = expressionMaterial;
    }
}
