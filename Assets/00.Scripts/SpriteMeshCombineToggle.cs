using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class SpriteMeshCombineToggle : MonoBehaviour
{
    [Tooltip("플레이 모드에서 켜면 씬의 스프라이트를 메시 하나로 그립니다. 끄면 원래 스프라이트 렌더러로 돌아갑니다.")]
    [SerializeField] bool combine;

    SpriteRenderer[] sources;
    bool[] wasEnabled;
    MeshRenderer combinedRenderer;
    Mesh mesh;
    bool showingCombined;

    void Awake()
    {
        sources = FindObjectsByType<SpriteRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        wasEnabled = new bool[sources.Length];
        for (int i = 0; i < sources.Length; i++)
            wasEnabled[i] = sources[i].enabled;

        var child = new GameObject("CombinedMesh");
        child.transform.SetParent(transform, false);

        var filter = child.AddComponent<MeshFilter>();
        combinedRenderer = child.AddComponent<MeshRenderer>();
        combinedRenderer.shadowCastingMode = ShadowCastingMode.Off;
        combinedRenderer.receiveShadows = false;
        combinedRenderer.lightProbeUsage = LightProbeUsage.Off;
        combinedRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

        mesh = new Mesh { name = "CombinedSprites" };
        filter.sharedMesh = mesh;
        child.SetActive(false);
    }

    void Update()
    {
        if (combine == showingCombined)
            return;

        if (combine)
            ShowCombined();
        else
            ShowOriginal();
    }

    void ShowCombined()
    {
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var colors = new List<Color>();
        var triangles = new List<int>();
        Texture2D texture = null;
        int used = 0;

        for (int s = 0; s < sources.Length; s++)
        {
            var spriteRenderer = sources[s];
            if (!wasEnabled[s] || spriteRenderer.sprite == null)
                continue;

            if (spriteRenderer.drawMode != SpriteDrawMode.Simple)
            {
                Debug.LogWarning($"{spriteRenderer.name} 은 Simple이 아니라 합치지 않습니다.", spriteRenderer);
                continue;
            }

            var sprite = spriteRenderer.sprite;
            if (texture == null)
                texture = sprite.texture;
            else if (sprite.texture != texture)
            {
                Debug.LogWarning($"텍스처가 달라 합치지 않습니다. {texture.name} / {sprite.texture.name}", this);
                combine = false;
                return;
            }

            var sourceVertices = sprite.vertices;
            var sourceUv = sprite.uv;
            var sourceTriangles = sprite.triangles;
            int baseVertex = vertices.Count;
            var color = spriteRenderer.color;
            var meshTransform = combinedRenderer.transform;

            for (int i = 0; i < sourceVertices.Length; i++)
            {
                var point = sourceVertices[i];
                if (spriteRenderer.flipX)
                    point.x = -point.x;
                if (spriteRenderer.flipY)
                    point.y = -point.y;

                var world = spriteRenderer.transform.TransformPoint(point);
                vertices.Add(meshTransform.InverseTransformPoint(world));
                uvs.Add(sourceUv[i]);
                colors.Add(color);
            }

            for (int i = 0; i < sourceTriangles.Length; i++)
                triangles.Add(baseVertex + sourceTriangles[i]);

            used++;
        }

        if (texture == null || used == 0)
        {
            Debug.LogWarning("합칠 스프라이트가 없습니다.", this);
            combine = false;
            return;
        }

        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();

        var shader = Shader.Find("Hidden/SpriteMeshCombineUnlit");
        if (shader == null)
        {
            Debug.LogError("Hidden/SpriteMeshCombineUnlit 셰이더를 찾지 못했습니다.", this);
            combine = false;
            return;
        }

        if (combinedRenderer.sharedMaterial == null || combinedRenderer.sharedMaterial.shader != shader)
            combinedRenderer.sharedMaterial = new Material(shader) { name = "CombinedSprites" };

        combinedRenderer.sharedMaterial.mainTexture = texture;
        combinedRenderer.sortingLayerID = sources[0].sortingLayerID;
        combinedRenderer.sortingOrder = sources[0].sortingOrder;

        for (int i = 0; i < sources.Length; i++)
        {
            if (wasEnabled[i])
                sources[i].enabled = false;
        }

        combinedRenderer.gameObject.SetActive(true);
        showingCombined = true;
        Debug.Log($"합침 {used}개, 텍스처 {texture.name}, 버텍스 {vertices.Count}, 삼각형 {triangles.Count / 3}", this);
    }

    void ShowOriginal()
    {
        if (combinedRenderer != null)
            combinedRenderer.gameObject.SetActive(false);

        for (int i = 0; i < sources.Length; i++)
            sources[i].enabled = wasEnabled[i];

        showingCombined = false;
        Debug.Log("원본 스프라이트 렌더러", this);
    }
}
