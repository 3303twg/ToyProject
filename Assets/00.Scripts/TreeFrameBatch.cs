using UnityEngine;
using UnityEngine.Rendering;

public class TreeFrameBatch : MonoBehaviour
{
    [SerializeField] Sprite[] frames;
    [SerializeField] int columns = 6;
    [SerializeField] int rows = 4;
    [SerializeField] float spacing = 1.4f;
    [SerializeField] float framesPerSecond = 6f;
    [Tooltip("켜면 프레임마다 미리 구운 메시 하나만 그립니다. 끄면 나무마다 스프라이트 렌더러가 같은 프레임을 재생합니다.")]
    [SerializeField] bool combined;

    SpriteRenderer[] renderers;
    GameObject[] frameMeshes;
    Vector3[] positions;
    int frameIndex = -1;
    bool showingCombined;

    void Awake()
    {
        if (frames == null || frames.Length == 0)
        {
            Debug.LogError("나무 프레임 스프라이트가 없습니다.", this);
            return;
        }

        BuildPositions();
        BuildRenderers();
        BakeMeshes();
    }

    void Start()
    {
        if (frames == null || frames.Length == 0)
            return;

        frameIndex = 0;
        ApplyFrame();
        ApplyMode();
    }

    void Update()
    {
        if (frames == null || frames.Length == 0)
            return;

        int next = (int)(Time.time * framesPerSecond) % frames.Length;
        if (next < 0)
            next += frames.Length;

        if (next != frameIndex)
        {
            frameIndex = next;
            ApplyFrame();
        }

        if (combined != showingCombined)
            ApplyMode();
    }

    void BuildPositions()
    {
        positions = new Vector3[columns * rows];
        var origin = new Vector3((columns - 1) * spacing * -0.5f, (rows - 1) * spacing * -0.5f, 0f);
        int index = 0;
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < columns; x++)
                positions[index++] = origin + new Vector3(x * spacing, y * spacing, 0f);
        }
    }

    void BuildRenderers()
    {
        renderers = new SpriteRenderer[positions.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            var tree = new GameObject($"Tree {i}");
            tree.transform.SetParent(transform, false);
            tree.transform.localPosition = positions[i];
            var spriteRenderer = tree.AddComponent<SpriteRenderer>();
            spriteRenderer.sprite = frames[0];
            renderers[i] = spriteRenderer;
        }
    }

    void BakeMeshes()
    {
        var shader = Shader.Find("Hidden/SpriteMeshCombineUnlit");
        if (shader == null)
        {
            Debug.LogError("Hidden/SpriteMeshCombineUnlit 셰이더를 찾지 못했습니다.", this);
            return;
        }

        frameMeshes = new GameObject[frames.Length];
        for (int f = 0; f < frames.Length; f++)
        {
            var meshObject = new GameObject($"TreeFrame {f}");
            meshObject.transform.SetParent(transform, false);
            var filter = meshObject.AddComponent<MeshFilter>();
            var meshRenderer = meshObject.AddComponent<MeshRenderer>();
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            meshRenderer.sharedMaterial = new Material(shader) { name = $"TreeFrame {f}" };
            meshRenderer.sharedMaterial.mainTexture = frames[f].texture;
            filter.sharedMesh = BuildFrameMesh(frames[f], f);
            meshObject.SetActive(false);
            frameMeshes[f] = meshObject;
        }
    }

    Mesh BuildFrameMesh(Sprite sprite, int frame)
    {
        var sourceVertices = sprite.vertices;
        var sourceUv = sprite.uv;
        var sourceTriangles = sprite.triangles;
        int vertexCount = sourceVertices.Length;
        int treeCount = positions.Length;

        var vertices = new Vector3[vertexCount * treeCount];
        var uvs = new Vector2[vertexCount * treeCount];
        var triangles = new int[sourceTriangles.Length * treeCount];

        for (int t = 0; t < treeCount; t++)
        {
            int vertexBase = t * vertexCount;
            var position = positions[t];
            for (int i = 0; i < vertexCount; i++)
            {
                var point = sourceVertices[i];
                vertices[vertexBase + i] = position + new Vector3(point.x, point.y, 0f);
                uvs[vertexBase + i] = sourceUv[i];
            }

            int indexBase = t * sourceTriangles.Length;
            for (int i = 0; i < sourceTriangles.Length; i++)
                triangles[indexBase + i] = vertexBase + sourceTriangles[i];
        }

        var mesh = new Mesh { name = $"Trees Frame {frame}" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    void ApplyFrame()
    {
        var sprite = frames[frameIndex];
        for (int i = 0; i < renderers.Length; i++)
            renderers[i].sprite = sprite;

        if (!showingCombined || frameMeshes == null)
            return;

        for (int i = 0; i < frameMeshes.Length; i++)
            frameMeshes[i].SetActive(i == frameIndex);
    }

    void ApplyMode()
    {
        showingCombined = combined;
        for (int i = 0; i < renderers.Length; i++)
            renderers[i].enabled = !showingCombined;

        if (frameMeshes == null)
            return;

        for (int i = 0; i < frameMeshes.Length; i++)
            frameMeshes[i].SetActive(showingCombined && i == frameIndex);

        Debug.Log(showingCombined
            ? $"나무 메시 프레임 {frameIndex}, 나무 {positions.Length}그루를 드로우 1번"
            : $"나무 스프라이트 렌더러 {positions.Length}개", this);
    }
}
