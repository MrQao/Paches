using UnityEngine;

[CreateAssetMenu(menuName = "Paches/Legacy Presentation Profile")]
public class CompanionPresentationProfile : ScriptableObject
{
    public Material neutral, happy, sad, angry, curious, shy, affectionate, eating, resting;
    public float responseGestureSeconds = 3.5f;
    public Material Emotion(string emotion)
    {
        switch (emotion)
        {
            case "happy": return happy;
            case "sad": return sad;
            case "angry": return angry;
            case "curious": return curious;
            case "shy": return shy;
            case "affectionate": return affectionate;
            default: return neutral;
        }
    }
    public Material Gesture(string trigger)
    {
        switch (trigger)
        {
            case "chifan": return eating;
            case "zuo": return resting;
            case "ku": return sad;
            case "shengqi": return angry;
            case "simimasai": return shy;
            case "maimeng": case "beimomo": case "momo": return affectionate;
            case "huishou": case "happy": return happy;
            default: return null;
        }
    }
    public bool IsFace(Material material)
    {
        if (!material) return false;
        foreach (var known in new[] { neutral, happy, sad, angry, curious, shy, affectionate, eating, resting })
            if (known && (material == known || material.name.Replace(" (Instance)", "") == known.name)) return true;
        return false;
    }
}
