
using UnityEngine;

[RequireComponent(typeof(Camera))]
public class ResponsiveCamera : MonoBehaviour
{
    [SerializeField] private Vector2 referenceResolution =
        new Vector2(1080, 2340);

    private Camera cam;
    private float baseSize;

    void Awake()
    {
        cam = GetComponent<Camera>();
        baseSize = cam.orthographicSize;
    }

    void LateUpdate()
    {
        float referenceAspect =
            referenceResolution.x / referenceResolution.y;

        float currentAspect = cam.aspect;

        cam.orthographicSize = baseSize *
            Mathf.Max(1f, referenceAspect / currentAspect);
    }
}
