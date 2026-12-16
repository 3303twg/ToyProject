using UnityEngine;

public class TriangleObject : MonoBehaviour
{
    public float speed = 3f;
    // Update is called once per frame
    void Update()
    {
        transform.Translate(transform.right * speed * Time.deltaTime);
    }
}
