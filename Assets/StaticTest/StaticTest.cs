using UnityEngine;

public class StaticTest : MonoBehaviour
{
    public static StaticTest staticTest;

    private void Awake()
    {
        Debug.Log(
            $"[Awake] is null: {staticTest is null} | " +
            $"Unity null: {staticTest == null} | " +
            $"ReferenceEquals: {ReferenceEquals(staticTest, null)}"
        );
    }

    [Button]
    public void Select()
    {
        staticTest = this;

        Debug.Log("[Select] Static에 현재 오브젝트 저장");
        PrintStaticState();
    }

    [Button]
    public void Check()
    {
        Debug.Log("========== CHECK ==========");
        PrintStaticState();

        if (staticTest != null)
        {
            Debug.Log("staticTest가 살아 있음!");
            staticTest.gameObject.SetActive(false);
        }
        else
        {
            Debug.Log("staticTest가 Unity 기준 null임!");
        }
    }

    private void PrintStaticState()
    {
        Debug.Log($"C# is null: {staticTest is null}");
        Debug.Log($"Unity == null: {staticTest == null}");
        Debug.Log($"ReferenceEquals: {ReferenceEquals(staticTest, null)}");
        Debug.Log($"InstanceID: {(staticTest == null ? -1 : staticTest.GetInstanceID())}");
    }
}