using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

// 프리팹을 그대로 쌓는다.
public class PlainObjectStack : MonoBehaviour
{
    [SerializeField] private Transform parent;
    [SerializeField] private GameObject prefab;

    private Mesh mesh;
    private bool warned;

    private Transform StackRoot => parent != null ? parent : transform;

    [Button]
    public void Create()
    {
        CreateMany(1);
    }

    [Button]
    public void Create10()
    {
        CreateMany(10);
    }

    [Button]
    public void Create100()
    {
        CreateMany(100);
    }

    private void CreateMany(int amount)
    {
        if (!CachePrefab())
        {
            WarnMissingPrefab();
            return;
        }

#if UNITY_EDITOR
        int undoGroup = Undo.GetCurrentGroup();
#endif

        for (int i = 0; i < amount; i++)
            CreateOne();

#if UNITY_EDITOR
        if (!Application.isPlaying)
            Undo.CollapseUndoOperations(undoGroup);
#endif

        Debug.Log($"[Object] 현재 {CountPlates()}개", this);
    }

    private void CreateOne()
    {
        Transform root = StackRoot;
        Vector3 localPosition = NextLocalPosition(root);
        GameObject plate = InstantiatePlate(root);

        plate.transform.localRotation = prefab.transform.localRotation;
        plate.transform.localScale = prefab.transform.localScale;
        plate.transform.localPosition = localPosition;
    }

    private GameObject InstantiatePlate(Transform root)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            GameObject edited = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Undo.RegisterCreatedObjectUndo(edited, "Create Plate");
            edited.transform.SetParent(root, false);
            return edited;
        }
#endif
        return Instantiate(prefab, root);
    }

    private Vector3 NextLocalPosition(Transform root)
    {
        bool found = false;
        float top = 0f;
        Vector3 place = Vector3.zero;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (!IsPlate(child))
                continue;

            float childTop = TopY(child);
            if (!found || childTop > top)
            {
                found = true;
                top = childTop;
                place = child.localPosition;
            }
        }

        Vector3 scale = prefab.transform.localScale;
        float extent = mesh.bounds.extents.y * Mathf.Abs(scale.y);
        float center = mesh.bounds.center.y * scale.y;

        place.y = found ? top + extent - center : extent - center;
        return place;
    }

    private int CountPlates()
    {
        Transform root = StackRoot;
        int total = 0;

        for (int i = 0; i < root.childCount; i++)
        {
            if (IsPlate(root.GetChild(i)))
                total++;
        }

        return total;
    }

    private bool IsPlate(Transform child)
    {
        MeshFilter filter = child.GetComponentInChildren<MeshFilter>(true);
        return filter != null && filter.sharedMesh == mesh;
    }

    private float TopY(Transform child)
    {
        MeshFilter filter = child.GetComponentInChildren<MeshFilter>(true);
        Transform meshTransform = filter.transform;
        Bounds bounds = filter.sharedMesh.bounds;

        Vector3 worldCenter = meshTransform.TransformPoint(bounds.center);
        Vector3 localCenter = StackRoot.InverseTransformPoint(worldCenter);
        Vector3 worldUp = meshTransform.TransformVector(new Vector3(0f, bounds.extents.y, 0f));
        float extent = Mathf.Abs(StackRoot.InverseTransformVector(worldUp).y);

        return localCenter.y + extent;
    }

    private bool CachePrefab()
    {
        if (prefab == null)
            return false;

        MeshFilter filter = prefab.GetComponentInChildren<MeshFilter>(true);
        if (filter == null || filter.sharedMesh == null)
            return false;

        mesh = filter.sharedMesh;
        return true;
    }

    private void WarnMissingPrefab()
    {
        if (warned)
            return;

        warned = true;
        Debug.LogWarning("MeshFilter가 있는 프리팹이 필요합니다.", this);
    }
}
