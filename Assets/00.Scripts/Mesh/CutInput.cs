
using UnityEngine;

public class CutInput : MonoBehaviour
{
    public SpriteMeshCutter cutter;
    public Camera targetCamera;

    private Vector2 startPos;

    private Vector2 GetMouseWorldPosition()
    {
        Vector3 mouse = Input.mousePosition;

        // 카메라와 Sprite 사이의 거리
        mouse.z = Mathf.Abs(
            targetCamera.transform.position.z -
            cutter.transform.position.z
        );

        Vector3 world = targetCamera.ScreenToWorldPoint(mouse);

        return world;
    }

    private void Update()
    {
        if (Input.GetMouseButtonDown(0))
        {
            startPos = GetMouseWorldPosition();

            Debug.Log("Start: " + startPos);
        }

        if (Input.GetMouseButtonUp(0))
        {
            Vector2 endPos = GetMouseWorldPosition();

            Debug.Log("End: " + endPos);

            if (cutter != null)
                cutter.Cut(startPos, endPos);
        }
    }
}
