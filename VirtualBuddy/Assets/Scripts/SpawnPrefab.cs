using UnityEngine;
using System.Collections.Generic;

public class SpawnPrefab : MonoBehaviour
{
    public static readonly List<GameObject> SpawnedItems = new List<GameObject>();
    public Transform spawnPoint;
    public void Spawn(GameObject prefab)
    {
        if (!prefab) return;
        var camera = CompanionRuntime.PlayerCamera;
        if (!(CompanionRuntime.IsDesktopMode && camera) && !spawnPoint)
        {
            Debug.LogWarning("Prefab spawn point is not configured.");
            return;
        }
        foreach (var oldItem in SpawnedItems)
        {
            if (!oldItem) continue;
            oldItem.SetActive(false);
            Destroy(oldItem);
        }
        SpawnedItems.Clear();
        if (CompanionRuntime.IsDesktopMode && camera)
        {
            var item = Instantiate(prefab, camera.transform.position + camera.transform.forward * 1.2f, prefab.transform.rotation);
            AlignItemGeometry(item);
            SpawnedItems.Add(item);
            CompanionRuntime.Instance.HoldSpawnedItem(item);
        }
        else if (spawnPoint)
        {
            var item = Instantiate(prefab, spawnPoint.position, spawnPoint.rotation * prefab.transform.rotation);
            AlignItemGeometry(item);
            SpawnedItems.Add(item);
        }
        else Debug.LogWarning("Prefab spawn point is not configured.");
    }

    public static void AlignItemGeometry(GameObject item)
    {
        var root = item.transform;
        var bounds = new Bounds();
        bool found = false;
        // Mesh bounds exclude smell particles and the large attention triggers.
        foreach (var filter in item.GetComponentsInChildren<MeshFilter>())
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            if (!filter.sharedMesh || !renderer || !renderer.enabled) continue;
            var meshBounds = filter.sharedMesh.bounds;
            var matrix = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            for (int corner = 0; corner < 8; corner++)
            {
                var sign = new Vector3((corner & 1) == 0 ? -1 : 1,
                    (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                var point = matrix.MultiplyPoint3x4(meshBounds.center + Vector3.Scale(meshBounds.extents, sign));
                if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; }
                else bounds.Encapsulate(point);
            }
        }
        if (!found || item.GetComponent<MeshFilter>()) return;
        foreach (Transform child in root) child.localPosition -= bounds.center;
        // Existing grab anchors move with the model; root triggers stay centered.
        foreach (var collider in item.GetComponents<Collider>())
        {
            if (collider.isTrigger) continue;
            if (collider is BoxCollider box) { box.center = Vector3.zero; box.size = bounds.size; }
            else if (collider is SphereCollider sphere)
            { sphere.center = Vector3.zero; sphere.radius = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z); }
            else if (collider is CapsuleCollider capsule)
            {
                capsule.center = Vector3.zero;
                int axis = capsule.direction;
                capsule.radius = Mathf.Max(bounds.extents[(axis + 1) % 3], bounds.extents[(axis + 2) % 3]);
                capsule.height = Mathf.Max(bounds.size[axis], capsule.radius * 2);
            }
        }
        var body = item.GetComponent<Rigidbody>();
        if (body) { body.ResetCenterOfMass(); body.ResetInertiaTensor(); }
    }
}
