using UnityEngine;
[DefaultExecutionOrder(200)]
public class CharacterExpressionManager : MonoBehaviour
{
    [System.Serializable] public class ExpressionMapping { public string stateName; public Material material; }
    public ExpressionMapping[] expressionMappings;
    public Renderer FaceRenderer { get; private set; }
    public int FaceMaterialIndex { get; private set; }
    public string CurrentEmotion { get; private set; } = "calm";
    private CompanionPresentationProfile profile;
    private Material animationFace, gestureFace;
    private bool physical, speaking;
    public void Configure(CompanionPresentationProfile value, Animator animator)
    {
        profile = value;
        if (!profile || !animator) return;
        foreach (var renderer in animator.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) if (profile.IsFace(materials[i]))
            { FaceRenderer = renderer; FaceMaterialIndex = i; return; }
        }
        Debug.LogWarning("No original face material slot found on Paches.");
    }
    public void SetMood(string emotion) { CurrentEmotion = CompanionMemory.ValidateEmotion(emotion); }
    public void SetPresentation(string gesture, bool physicalPriority, bool isSpeaking)
    { gestureFace = profile ? profile.Gesture(gesture) : null; physical = physicalPriority; speaking = isSpeaking; }
    public void SetAnimationExpression(Material material) { animationFace = material; }
    public bool TrySetExpression(string stateName)
    {
        if (profile && CompanionMemory.ValidateEmotion(stateName) == stateName) { SetMood(stateName); return true; }
        if (expressionMappings != null) foreach (var mapping in expressionMappings)
            if (mapping != null && mapping.stateName == stateName && mapping.material)
            { animationFace = mapping.material; return true; }
        return false;
    }
    public void SetExpression(string stateName) { TrySetExpression(stateName); }
    private void LateUpdate()
    {
        if (!FaceRenderer || !profile) return;
        Material mood = profile.Emotion(CurrentEmotion);
        Material selected = physical && gestureFace ? gestureFace : speaking ? mood : gestureFace ? gestureFace :
            CurrentEmotion != "calm" ? mood : animationFace ? animationFace : mood;
        if (!selected) return;
        var materials = FaceRenderer.sharedMaterials;
        if (FaceMaterialIndex < materials.Length && materials[FaceMaterialIndex] != selected)
        { materials[FaceMaterialIndex] = selected; FaceRenderer.sharedMaterials = materials; }
    }
}
