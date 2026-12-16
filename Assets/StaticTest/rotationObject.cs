using UnityEngine;

public class rotationObject : MonoBehaviour
{
    public float speed = 100f;
    // Update is called once per frame
    void Update()
    {
        transform.Rotate(transform.forward *  -speed *Time.deltaTime);
    }
}
