
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class GPUInstancingManager : MonoBehaviour
{
    public enum SourceMode
    {
        Keep,
        DisableRenderer,
        DestroyGameObject
    }

    [Header("Collection")]
    [SerializeField]
    private SourceMode sourceMode =
        SourceMode.DisableRenderer;

    [SerializeField] private bool includeInactive;
    [SerializeField] private bool dynamicTransform;

    [Header("Rendering")]
    [SerializeField, Range(1, 1023)]
    private int batchSize = 1023;

    [SerializeField] private bool useOriginalShadowSettings = true;
    [SerializeField] private bool receiveShadows = true;

    private const int MAX_BATCH_SIZE = 1023;

    private readonly Dictionary<GroupKey, InstanceGroup> groups =
        new Dictionary<GroupKey, InstanceGroup>();

    private readonly List<SourceRecord> sources =
        new List<SourceRecord>();

    private bool initialized;

    private struct GroupKey : IEquatable<GroupKey>
    {
        public Mesh mesh;
        public Material material;
        public int subMesh;
        public ShadowCastingMode shadowMode;
        public bool receiveShadows;
        public int layer;
        public uint renderingLayerMask;

        public GroupKey(
            Mesh mesh,
            Material material,
            int subMesh,
            MeshRenderer renderer,
            bool useOriginalShadowSettings,
            bool receiveShadows)
        {
            this.mesh = mesh;
            this.material = material;
            this.subMesh = subMesh;

            shadowMode = useOriginalShadowSettings
                ? renderer.shadowCastingMode
                : ShadowCastingMode.On;

            this.receiveShadows = receiveShadows;
            layer = renderer.gameObject.layer;
            renderingLayerMask = renderer.renderingLayerMask;
        }

        public bool Equals(GroupKey other)
        {
            return mesh == other.mesh &&
                   material == other.material &&
                   subMesh == other.subMesh &&
                   shadowMode == other.shadowMode &&
                   receiveShadows == other.receiveShadows &&
                   layer == other.layer &&
                   renderingLayerMask == other.renderingLayerMask;
        }

        public override bool Equals(object obj)
        {
            return obj is GroupKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = mesh.GetInstanceID();
                hash = hash * 397 ^ material.GetInstanceID();
                hash = hash * 397 ^ subMesh;
                hash = hash * 397 ^ (int)shadowMode;
                hash = hash * 397 ^ receiveShadows.GetHashCode();
                hash = hash * 397 ^ layer;
                hash = hash * 397 ^ (int)renderingLayerMask;
                return hash;
            }
        }
    }

    private class SourceRecord
    {
        public Transform transform;
        public Matrix4x4 matrix;
        public Bounds localBounds;
    }

    private class Batch
    {
        public Matrix4x4[] matrices;
        public int count;
        public Bounds bounds;
    }

    private class InstanceGroup
    {
        public Mesh mesh;
        public Material material;
        public int subMesh;

        public ShadowCastingMode shadowMode;
        public bool receiveShadows;
        public int layer;
        public uint renderingLayerMask;

        public readonly List<SourceRecord> instances =
            new List<SourceRecord>();

        public readonly List<Batch> batches =
            new List<Batch>();

        public InstanceGroup(GroupKey key)
        {
            mesh = key.mesh;
            material = key.material;
            subMesh = key.subMesh;
            shadowMode = key.shadowMode;
            receiveShadows = key.receiveShadows;
            layer = key.layer;
            renderingLayerMask = key.renderingLayerMask;
        }

        public void Build(int batchSize)
        {
            batches.Clear();

            int index = 0;

            while (index < instances.Count)
            {
                int count = Mathf.Min(
                    batchSize,
                    instances.Count - index
                );

                Batch batch = new Batch
                {
                    matrices = new Matrix4x4[count],
                    count = count
                };

                for (int i = 0; i < count; i++)
                {
                    batch.matrices[i] = instances[index + i].matrix;
                }

                UpdateBounds(batch, index);

                batches.Add(batch);
                index += count;
            }
        }

        public void UpdateDynamic(int batchSize)
        {
            int sourceIndex = 0;

            foreach (Batch batch in batches)
            {
                for (int i = 0; i < batch.count; i++)
                {
                    SourceRecord source = instances[sourceIndex++];

                    if (source.transform != null)
                    {
                        source.matrix =
                            source.transform.localToWorldMatrix;
                    }

                    batch.matrices[i] = source.matrix;
                }

                UpdateBoundsForBatch(batch);
            }
        }

        private void UpdateBounds(Batch batch, int startIndex)
        {
            bool initialized = false;

            for (int i = 0; i < batch.count; i++)
            {
                SourceRecord source = instances[startIndex + i];

                Bounds bounds = TransformBounds(
                    mesh.bounds,
                    source.matrix
                );

                if (!initialized)
                {
                    batch.bounds = bounds;
                    initialized = true;
                }
                else
                {
                    batch.bounds.Encapsulate(bounds);
                }
            }
        }

        private void UpdateBoundsForBatch(Batch batch)
        {
            bool initialized = false;

            for (int i = 0; i < batch.count; i++)
            {
                Bounds bounds = TransformBounds(
                    mesh.bounds,
                    batch.matrices[i]
                );

                if (!initialized)
                {
                    batch.bounds = bounds;
                    initialized = true;
                }
                else
                {
                    batch.bounds.Encapsulate(bounds);
                }
            }
        }

        private static Bounds TransformBounds(
            Bounds localBounds,
            Matrix4x4 matrix)
        {
            Vector3 center = matrix.MultiplyPoint3x4(
                localBounds.center
            );

            Vector3 extents = localBounds.extents;

            Vector3 axisX = matrix.MultiplyVector(
                new Vector3(extents.x, 0, 0)
            );

            Vector3 axisY = matrix.MultiplyVector(
                new Vector3(0, extents.y, 0)
            );

            Vector3 axisZ = matrix.MultiplyVector(
                new Vector3(0, 0, extents.z)
            );

            extents.x =
                Mathf.Abs(axisX.x) +
                Mathf.Abs(axisY.x) +
                Mathf.Abs(axisZ.x);

            extents.y =
                Mathf.Abs(axisX.y) +
                Mathf.Abs(axisY.y) +
                Mathf.Abs(axisZ.y);

            extents.z =
                Mathf.Abs(axisX.z) +
                Mathf.Abs(axisY.z) +
                Mathf.Abs(axisZ.z);

            return new Bounds(center, extents * 2f);
        }

        public void Draw()
        {
            foreach (Batch batch in batches)
            {
                RenderParams renderParams = new RenderParams(material)
                {
                    worldBounds = batch.bounds,
                    shadowCastingMode = shadowMode,
                    receiveShadows = receiveShadows,
                    layer = layer,
                    renderingLayerMask = renderingLayerMask
                };

                Graphics.RenderMeshInstanced(
                    renderParams,
                    mesh,
                    subMesh,
                    batch.matrices,
                    batch.count
                );
            }
        }
    }

    private void Awake()
    {
        Initialize();
    }

    private void LateUpdate()
    {
        if (!initialized)
            return;

        if (dynamicTransform)
        {
            foreach (InstanceGroup group in groups.Values)
            {
                group.UpdateDynamic(batchSize);
            }
        }

        Render();
    }

    public void Initialize()
    {
        if (initialized)
            return;

        groups.Clear();
        sources.Clear();

        batchSize = Mathf.Clamp(batchSize, 1, MAX_BATCH_SIZE);

        if (!SystemInfo.supportsInstancing)
        {
            Debug.LogWarning(
                "GPU Instancing is not supported on this device."
            );
            return;
        }

        Collect();
        Build();

        initialized = true;

        ApplySourceMode();

        Debug.Log(
            $"GPU Instancing Initialized | " +
            $"Groups: {groups.Count} | " +
            $"Instances: {GetInstanceCount()}"
        );
    }

    private void Collect()
    {
        MeshRenderer[] renderers =
            GetComponentsInChildren<MeshRenderer>(includeInactive);

        foreach (MeshRenderer renderer in renderers)
        {
            if (renderer == null)
                continue;

            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                continue;

            MeshFilter filter = renderer.GetComponent<MeshFilter>();

            if (filter == null || filter.sharedMesh == null)
                continue;

            Mesh mesh = filter.sharedMesh;
            Material[] materials = renderer.sharedMaterials;

            int subMeshCount = Mathf.Min(
                mesh.subMeshCount,
                materials.Length
            );

            for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
            {
                Material material = materials[subMesh];

                if (material == null)
                    continue;

                if (!material.enableInstancing)
                {
                    Debug.LogWarning(
                        $"Instancing enabled on material: {material.name}"
                    );

                    material.enableInstancing = true;
                }

                GroupKey key = new GroupKey(
                    mesh,
                    material,
                    subMesh,
                    renderer,
                    useOriginalShadowSettings,
                    receiveShadows
                );

                if (!groups.TryGetValue(key, out InstanceGroup group))
                {
                    group = new InstanceGroup(key);
                    groups.Add(key, group);
                }

                SourceRecord source = new SourceRecord
                {
                    transform = dynamicTransform
                        ? renderer.transform
                        : null,

                    matrix = renderer.transform.localToWorldMatrix,
                    localBounds = mesh.bounds
                };

                group.instances.Add(source);
            }

            sources.Add(new SourceRecord
            {
                transform = renderer.transform,
                matrix = renderer.transform.localToWorldMatrix
            });
        }
    }

    private void Build()
    {
        foreach (InstanceGroup group in groups.Values)
        {
            group.Build(batchSize);
        }
    }

    private void Render()
    {
        foreach (InstanceGroup group in groups.Values)
        {
            group.Draw();
        }
    }

    private void ApplySourceMode()
    {
        if (sourceMode == SourceMode.Keep)
            return;

        foreach (SourceRecord source in sources)
        {
            if (source.transform == null)
                continue;

            MeshRenderer renderer =
                source.transform.GetComponent<MeshRenderer>();

            if (renderer == null)
                continue;

            if (sourceMode == SourceMode.DisableRenderer)
            {
                renderer.enabled = false;
            }
            else if (sourceMode == SourceMode.DestroyGameObject)
            {
                Destroy(source.transform.gameObject);
            }
        }
    }

    public void Rebuild()
    {
        initialized = false;
        Initialize();
    }

    public int GetInstanceCount()
    {
        int count = 0;

        foreach (InstanceGroup group in groups.Values)
        {
            count += group.instances.Count;
        }

        return count;
    }

    private void OnDestroy()
    {
        if (sourceMode != SourceMode.DisableRenderer)
            return;

        foreach (SourceRecord source in sources)
        {
            if (source.transform == null)
                continue;

            MeshRenderer renderer =
                source.transform.GetComponent<MeshRenderer>();

            if (renderer != null)
                renderer.enabled = true;
        }
    }
}
