using UnityEngine;

public class FoodDetection : MonoBehaviour
{
    private NavPointSystem navigation;
    public NavPoint navItem;
    public float triggerCooldown = 1f;
    private float lastTriggerTime = -999f;
    private void Awake() { navigation = FindObjectOfType<NavPointSystem>(); }
    private void OnTriggerStay(Collider other)
    {
        if (!navigation || !other.CompareTag("Player") || Time.time - lastTriggerTime < triggerCooldown) return;
        navigation.RequestPoint(navItem, BehaviorPriority.Attention, false);
        lastTriggerTime = Time.time;
    }
}
