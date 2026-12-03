using UnityEngine;

public class FoodConsuming : MonoBehaviour
{
    private NavPointSystem navPointSystem;
    public NavPoint navEat;
    public NavPoint navPlay;
    public float pickupDistance = 1.2f;
    private NavPoint pickupPoint;
    private AudioSource charAudio;
    public AudioClip ChewingAudioClip;
    public AudioClip LaughingAudioClip;
    private void Awake() { navPointSystem = FindObjectOfType<NavPointSystem>(); charAudio = GetComponent<AudioSource>(); }
    private void Update()
    {
        // Also handle stationary objects: pickup must not require a new trigger entry.
        for (int i = SpawnPrefab.SpawnedItems.Count - 1; i >= 0; i--)
        {
            var item = SpawnPrefab.SpawnedItems[i];
            if (!item) { SpawnPrefab.SpawnedItems.RemoveAt(i); continue; }
            if (TryPickup(item)) break;
        }
    }
    private void OnTriggerStay(Collider other)
    {
        if (other.isTrigger) return;
        var item = other.attachedRigidbody ? other.attachedRigidbody.gameObject : other.gameObject;
        if (item.CompareTag("Food") || item.CompareTag("Toy")) TryPickup(item);
    }
    private bool TryPickup(GameObject item)
    {
        if (!item.activeInHierarchy || !navPointSystem) return false;
        navPointSystem.EnsureReferences();
        var actor = navPointSystem.charactertf;
        if (!actor || Vector3.Distance(actor.position + Vector3.up * 0.8f, item.transform.position) > Mathf.Max(0.1f, pickupDistance)) return false;
        if (!navPointSystem.SupportsGesture("happy")) return false;
        if (!pickupPoint)
        {
            var anchor = new GameObject("Paches Pickup Celebration");
            anchor.transform.SetParent(navPointSystem.transform, false);
            pickupPoint = anchor.AddComponent<NavPoint>();
            pickupPoint.pointName = "Pickup";
            pickupPoint.animTriggerName = "happy";
            pickupPoint.waitAfterArrival = 3f;
        }
        pickupPoint.transform.position = navPointSystem.agent.transform.position;
        if (!navPointSystem.TryGoToItem(pickupPoint)) return false;
        bool toy = item.CompareTag("Toy") || (!item.CompareTag("Food") && item.GetComponent<FoodDetection>() == null);
        CompanionMemory.Current.RecordInteraction(toy);
        var presentation = FindObjectOfType<CompanionPresentation>();
        if (presentation) presentation.NotifyInteraction("Paches picked up an item and celebrated");
        if (charAudio && LaughingAudioClip) charAudio.PlayOneShot(LaughingAudioClip);
        // Disable immediately so multiple colliders cannot grant the same item twice.
        item.SetActive(false);
        SpawnPrefab.SpawnedItems.Remove(item);
        Destroy(item);
        return true;
    }
}
