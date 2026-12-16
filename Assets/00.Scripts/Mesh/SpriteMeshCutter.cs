
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(SpriteRenderer))]
public class SpriteMeshCutter : MonoBehaviour
{
    private struct VertexData
    {
        public Vector3 pos;
        public Vector2 uv;
        public Color color;

        public VertexData(Vector3 p, Vector2 u, Color c)
        {
            pos = p;
            uv = u;
            color = c;
        }

        public static VertexData Lerp(VertexData a, VertexData b, float t)
        {
            //Vector3.LerpUnclamped(a,b,t)
            // => a에서 b까지 t비율에 대한 값이 얼만지
            // ex a=0 b=100 t=0.1f => 100에대한 10퍼센트에 대한 10
            return new VertexData(Vector3.LerpUnclamped(a.pos, b.pos, t), Vector2.LerpUnclamped(a.uv, b.uv, t),Color.LerpUnclamped(a.color, b.color, t)
            );
        }
    }

    /// <summary>
    /// 아주 작은 양수 두값이 얼마나 비슷한지에 대한 허용 오차
    /// </summary>
    private const float EPSILON = 0.00001f;

    private SpriteRenderer spriteRenderer;

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
    }

    // worldA, worldB : 월드 좌표 기준 절단선의 두 점
    public bool Cut(Vector2 worldA, Vector2 worldB)
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();

        if (spriteRenderer.sprite == null)
            return false;

        if (!spriteRenderer.enabled)
            return false;

        // 월드 좌표 -> 로컬 좌표
        Vector2 a = transform.InverseTransformPoint(worldA);
        Vector2 b = transform.InverseTransformPoint(worldB);

        Vector2 direction = b - a;

        //노말라이즈를 하지 않았기 때문에 아직 벡터에 대한 크기가 들어있음 
        //그거로 너무 붙어서 마우스를 때는경우를 거르는 용도
        if (direction.sqrMagnitude < EPSILON * EPSILON)
            return false;


        //스프라이트 렌더러는 메쉬정보가 없고
        //스프라이트 자체가 들고있기때문에 이거로 들고옴(내부적으로는 메쉬로 렌더링 되기때문임)
        Sprite sprite = spriteRenderer.sprite;

        //정점 가져오기
        Vector2[] sourceVertices = sprite.vertices;
        //uv가져오기
        Vector2[] sourceUVs = sprite.uv;
        //ushort(음수없는 shrot[인덱스 용도]) 트라이앵글 가져오기
        ushort[] sourceTriangles = sprite.triangles;


        //슬라이스할때 자르는 선 기준으로 버텍스랑 트라이앵글 구분용
        List<VertexData> positiveVertices = new();
        List<int> positiveTriangles = new();

        List<VertexData> negativeVertices = new();
        List<int> negativeTriangles = new();

        //이건 원래 색상 따와야하니까 겸사겸사 받고
        Color tint = spriteRenderer.color;

        // 기존 삼각형을 하나씩 절단
        for (int i = 0; i < sourceTriangles.Length; i += 3)
        {
            int i0 = sourceTriangles[i];
            int i1 = sourceTriangles[i + 1];
            int i2 = sourceTriangles[i + 2];

            VertexData v0 = new(
                sourceVertices[i0], sourceUVs[i0], tint);

            VertexData v1 = new(
                sourceVertices[i1], sourceUVs[i1], tint);

            VertexData v2 = new(
                sourceVertices[i2], sourceUVs[i2], tint);

            List<VertexData> triangle = new()
            {
                v0, v1, v2
            };

            // 절단선의 양쪽으로 클리핑
            // 매개변수 => 삼각형, 절단 시작위치, 방향, 이게 포지티브로쓸건지 말건지 
            List<VertexData> positive = ClipPolygon(triangle, a, direction, true);
            List<VertexData> negative = ClipPolygon(triangle, a, direction, false);

            //삼각형 만들어주기~~
            AddPolygon(positive, positiveVertices, positiveTriangles);
            AddPolygon(negative, negativeVertices, negativeTriangles);
        }

        // 양쪽 모두 결과가 있어야 함
        if (positiveTriangles.Count == 0 ||
            negativeTriangles.Count == 0)
        {
            return false;
        }

        // 메쉬 생성
        Mesh meshA = CreateMesh(positiveVertices, positiveTriangles);
        Mesh meshB = CreateMesh(negativeVertices, negativeTriangles);

        // 메쉬 오브젝트 생성
        CreateMeshObject("Cut_A", meshA);
        CreateMeshObject("Cut_B", meshB);

        // 기존 SpriteRenderer 비활성화
        spriteRenderer.enabled = false;

        return true;
    }

    // Polygon을 절단선 기준으로 클리핑
    /// <summary>
    /// Polygon을 절단선 기준으로 클리핑
    /// </summary>
    /// <param name="polygon">삼각형 </param>
    /// <param name="linePoint">절단 시작점</param>
    /// <param name="lineDirection">절단 방향</param>
    /// <param name="keepPositive"> 포지티브인지 아닌지</param>
    /// <returns></returns>
    private List<VertexData> ClipPolygon(List<VertexData> polygon, Vector2 linePoint, Vector2 lineDirection, bool keepPositive)
    {
        //절단 완료 삼각형 보관용
        List<VertexData> output = new();

        //삼각형 없는 메쉬가 어딨어;; 이딴 방어는 왜하는거야 도대체 뭐 그럴수있지...
        if (polygon.Count == 0)
            return output;

        //모든 삼각형 절단해야하니까 
        for (int i = 0; i < polygon.Count; i++)
        {
            //시작점 
            VertexData current = polygon[i];
            //마지막 인덱스인 2의 next를 0으로 맞춰주기 위함 
            //if(i+1 == 2)
            //  next = polygon[0]이랑 똑같음
            VertexData next = polygon[(i + 1) % polygon.Count];

            //매개변수(절단방향, 절단시작점에서 삼각형 시작점 방향)
            float d1 = Cross(lineDirection, (Vector2)current.pos - linePoint);
            //d1은 커런트 d2가 넥스트
            float d2 = Cross(lineDirection, (Vector2)next.pos - linePoint);

            //keepPositive가 false면 외적값 반전(이유는 몰루)
            if (!keepPositive)
            {
                d1 = -d1;
                d2 = -d2;
            }

            //외적값이 0에 한없이 가깝더라도 PSILON값을 기준으로 안쪽인지 바깥쪽인지 비교 후 bool로 넣기
            bool inside1 = d1 >= -EPSILON;
            bool inside2 = d2 >= -EPSILON;

            //둘다 안쪽인경우
            if (inside1 && inside2)
            {
                //터치할필요없으니 그대로 넣기
                output.Add(next);
            }
            //d1만 안쪽인경우
            //커런트가 안쪽, 넥스트가 바깥일경우
            else if (inside1 && !inside2)
            {
                //d1, d2는 current, next가 절단선 어느 쪽인지 나타내는 외적값
                //그 값이 0이 되는 비율, 변과 절단선이 만나는 지점이다
                float t = d1 / (d1 - d2);
                output.Add(VertexData.Lerp(current, next, t));
            }

            //d2만 안쪽인경우
            //커런트가 바깥쪽, 넥스트가 안쪽경우
            else if (!inside1 && inside2)
            {
                float t = d1 / (d1 - d2);
                output.Add(VertexData.Lerp(current, next, t));
                output.Add(next);
            }
        }

        return output;
    }


    //매개변수(절단방향, 절단시작점에서 삼각형 시작점 방향)
    private float Cross(Vector2 a, Vector2 b)
    {   //2d에서 외적 구하는거고  
        //A에대해서 B가 시계방향인지 반시계방향인지 
        return a.x * b.y - a.y * b.x;
    }

    // 잘린 Polygon을 삼각형들로 변환
    private void AddPolygon(List<VertexData> polygon, List<VertexData> vertices, List<int> triangles)
    {
        if (polygon.Count < 3)
            return;

        int startIndex = vertices.Count;

        vertices.AddRange(polygon);

        // Fan triangulation
        // 부채꼴 삼각측량이라는데?
        for (int i = 1; i < polygon.Count - 1; i++)
        {
            triangles.Add(startIndex);
            triangles.Add(startIndex + i);
            triangles.Add(startIndex + i + 1);
        }
    }

    private Mesh CreateMesh(List<VertexData> vertices, List<int> triangles)
    {
        Mesh mesh = new Mesh();

        mesh.name = "RuntimeCutMesh";

        if (vertices.Count > 65535)
            mesh.indexFormat = IndexFormat.UInt32;

        Vector3[] positions = new Vector3[vertices.Count];
        Vector2[] uvs = new Vector2[vertices.Count];
        Color[] colors = new Color[vertices.Count];

        for (int i = 0; i < vertices.Count; i++)
        {
            positions[i] = vertices[i].pos;
            uvs[i] = vertices[i].uv;
            colors[i] = vertices[i].color;
        }

        mesh.vertices = positions;
        mesh.uv = uvs;
        mesh.colors = colors;
        mesh.SetTriangles(triangles, 0);

        mesh.RecalculateBounds();
        mesh.RecalculateNormals();

        return mesh;
    }

    private void CreateMeshObject(string objectName, Mesh mesh)
    {
        GameObject obj = new GameObject(objectName);

        obj.transform.SetParent(transform, false);
        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.identity;
        obj.transform.localScale = Vector3.one;

        MeshFilter filter = obj.AddComponent<MeshFilter>();
        MeshRenderer renderer = obj.AddComponent<MeshRenderer>();

        filter.sharedMesh = mesh;

        // SpriteRenderer의 텍스처와 머티리얼 복사
        Material sourceMaterial = spriteRenderer.sharedMaterial;

        if (sourceMaterial == null)
        {
            sourceMaterial = new Material(
                Shader.Find("Sprites/Default"));
        }

        Material material = new Material(sourceMaterial);
        material.mainTexture = spriteRenderer.sprite.texture;

        renderer.sharedMaterial = material;

        // Sorting 설정 복사
        renderer.sortingLayerID = spriteRenderer.sortingLayerID;
        renderer.sortingOrder = spriteRenderer.sortingOrder;
    }
}
