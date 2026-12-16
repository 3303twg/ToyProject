using System;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

// 프리팹 하나를 기준으로 parent 위에 쌓고 GPU 인스턴싱한다.
[ExecuteAlways]
public class PlayerAttachedInstancer : MonoBehaviour
{
    private const int MaxBatch = 1023;

    [SerializeField] private Transform parent;
    [SerializeField] private GameObject prefab;

    private Matrix4x4[] localToParent = Array.Empty<Matrix4x4>();
    private Matrix4x4[] worldMatrices = Array.Empty<Matrix4x4>();
    private Matrix4x4 cachedParentMatrix;
    private Bounds parentSpaceBounds;
    private Bounds worldBounds;
    private bool worldDirty = true;
    private int seenChildCount = -1;
    private bool hasTop;
    private float topY;
    private float columnX;
    private float columnZ;
    private Mesh mesh;
    private Material sourceMaterial;
    private Material drawMaterial;
    private bool ownsMaterial;
    private ShadowCastingMode shadowCasting = ShadowCastingMode.On;
    private bool receiveShadows = true;
    private uint renderingLayerMask = 1;
    private int count;
    private bool warned;

    private Transform StackRoot => parent != null ? parent : transform;

    private void OnEnable()
    {
        seenChildCount = -1;
        worldDirty = true;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
    }

    private void OnDestroy()
    {
        ReleaseDrawMaterial();
    }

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

        if (StackRoot.childCount != seenChildCount)
            RebuildFromHierarchy();

        for (int i = 0; i < amount; i++)
            CreateOne();

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            Undo.CollapseUndoOperations(undoGroup);
            SceneView.RepaintAll();
        }
#endif

        Debug.Log($"[GPU Instancing] 현재 {count}개", this);
    }

    private void CreateOne()
    {
        Transform root = StackRoot;
        Vector3 localPosition = NextLocalPosition();
        GameObject plate = InstantiatePlate(root);

        plate.transform.localRotation = prefab.transform.localRotation;
        plate.transform.localScale = prefab.transform.localScale;
        plate.transform.localPosition = localPosition;

        foreach (MeshRenderer renderer in plate.GetComponentsInChildren<MeshRenderer>(true))
            renderer.forceRenderingOff = true;

        Matrix4x4 local = root.worldToLocalMatrix * plate.transform.localToWorldMatrix;
        AddLocal(local);
        NoteTop(plate.transform);
        seenChildCount = root.childCount;
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (camera == null)
            return;

        if (camera.cameraType != CameraType.Game &&
            camera.cameraType != CameraType.SceneView)
            return;

        if (drawMaterial == null && !CachePrefab())
            return;

        EnsureWorldMatrices();

        if (count == 0)
            return;

        int drawn = 0;

        while (drawn < count)
        {
            int batchCount = Mathf.Min(MaxBatch, count - drawn);

            RenderParams renderParams = new RenderParams(drawMaterial)
            {
                camera = camera,
                worldBounds = worldBounds,
                shadowCastingMode = shadowCasting,
                receiveShadows = receiveShadows,
                layer = StackRoot.gameObject.layer,
                renderingLayerMask = renderingLayerMask
            };

            Graphics.RenderMeshInstanced(
                renderParams,
                mesh,
                0,
                worldMatrices,
                batchCount,
                drawn
            );

            drawn += batchCount;
        }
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

    private Vector3 NextLocalPosition()
    {
        Vector3 scale = prefab.transform.localScale;
        float extent = mesh.bounds.extents.y * Mathf.Abs(scale.y);
        float center = mesh.bounds.center.y * scale.y;
        float y = hasTop ? topY + extent - center : extent - center;
        float x = hasTop ? columnX : 0f;
        float z = hasTop ? columnZ : 0f;
        return new Vector3(x, y, z);
    }

    private void NoteTop(Transform plate)
    {
        float plateTop = TopY(plate);
        if (!hasTop || plateTop > topY)
        {
            topY = plateTop;
            columnX = plate.localPosition.x;
            columnZ = plate.localPosition.z;
            hasTop = true;
        }
    }

    private void EnsureWorldMatrices()
    {
        Transform root = StackRoot;

        if (root.childCount != seenChildCount)
            RebuildFromHierarchy();

        if (count == 0)
            return;

        Matrix4x4 parentMatrix = root.localToWorldMatrix;
        if (!worldDirty && parentMatrix == cachedParentMatrix)
            return;

        cachedParentMatrix = parentMatrix;
        worldDirty = false;
        EnsureCapacity(count);

        for (int i = 0; i < count; i++)
            worldMatrices[i] = parentMatrix * localToParent[i];

        worldBounds = TransformBounds(parentSpaceBounds, parentMatrix);
    }

    private void RebuildFromHierarchy()
    {
        count = 0;
        hasTop = false;
        worldDirty = true;
        Transform root = StackRoot;

        if (!CachePrefab())
        {
            seenChildCount = root.childCount;
            return;
        }

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            MeshFilter filter = child.GetComponentInChildren<MeshFilter>(true);

            if (filter == null || filter.sharedMesh != mesh)
                continue;

            foreach (MeshRenderer renderer in child.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.forceRenderingOff)
                    renderer.forceRenderingOff = true;
            }

            Matrix4x4 local = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            AddLocal(local);
            NoteTop(child);
        }

        seenChildCount = root.childCount;
    }

    private void AddLocal(Matrix4x4 local)
    {
        EnsureCapacity(count + 1);
        localToParent[count] = local;

        Bounds plateBounds = TransformBounds(mesh.bounds, local);
        if (count == 0)
            parentSpaceBounds = plateBounds;
        else
            parentSpaceBounds.Encapsulate(plateBounds);

        count++;
        worldDirty = true;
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
        MeshRenderer renderer = prefab.GetComponentInChildren<MeshRenderer>(true);

        if (filter == null || filter.sharedMesh == null || renderer == null || renderer.sharedMaterial == null)
            return false;

        if (mesh != filter.sharedMesh || sourceMaterial != renderer.sharedMaterial)
        {
            ReleaseDrawMaterial();
            mesh = filter.sharedMesh;
            sourceMaterial = renderer.sharedMaterial;
            PrepareMaterial();
        }
        else if (drawMaterial == null)
        {
            PrepareMaterial();
        }

        shadowCasting = renderer.shadowCastingMode;
        receiveShadows = renderer.receiveShadows;
        renderingLayerMask = renderer.renderingLayerMask;
        return drawMaterial != null;
    }

    private void PrepareMaterial()
    {
        if (sourceMaterial.enableInstancing)
        {
            drawMaterial = sourceMaterial;
            ownsMaterial = false;
            return;
        }

        drawMaterial = new Material(sourceMaterial)
        {
            name = sourceMaterial.name + " (Instanced)",
            enableInstancing = true
        };
        ownsMaterial = true;
    }

    private void ReleaseDrawMaterial()
    {
        if (!ownsMaterial || drawMaterial == null)
            return;

        if (Application.isPlaying)
            Destroy(drawMaterial);
        else
            DestroyImmediate(drawMaterial);

        drawMaterial = null;
        ownsMaterial = false;
    }

    private void EnsureCapacity(int needed)
    {
        if (localToParent.Length >= needed)
            return;

        int newSize = Mathf.Max(needed, Mathf.Max(16, localToParent.Length * 2));
        Array.Resize(ref localToParent, newSize);
        Array.Resize(ref worldMatrices, newSize);
    }

    private void WarnMissingPrefab()
    {
        if (warned)
            return;

        warned = true;
        Debug.LogWarning("MeshFilter와 MeshRenderer가 있는 프리팹이 필요합니다.", this);
    }

    private static Bounds TransformBounds(Bounds localBounds, Matrix4x4 matrix)
    {
        Vector3 center = matrix.MultiplyPoint3x4(localBounds.center);
        Vector3 extents = localBounds.extents;

        Vector3 axisX = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        Vector3 axisY = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        Vector3 axisZ = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));

        extents.x = Mathf.Abs(axisX.x) + Mathf.Abs(axisY.x) + Mathf.Abs(axisZ.x);
        extents.y = Mathf.Abs(axisX.y) + Mathf.Abs(axisY.y) + Mathf.Abs(axisZ.y);
        extents.z = Mathf.Abs(axisX.z) + Mathf.Abs(axisY.z) + Mathf.Abs(axisZ.z);

        return new Bounds(center, extents * 2f);
    }
}
