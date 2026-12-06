using UnityEngine;
using UnityEngine.InputSystem;

public class MouseInteraction : MonoBehaviour
{
    [SerializeField] Camera cam;
    [SerializeField] LayerMask mask = ~0;
    [SerializeField] float maxDistance = 500f;

    IMouse _current;

    void Awake()
    {
        if (cam == null) cam = Camera.main;
    }

    void Update()
    {
        if (cam == null || Mouse.current == null) return;

        IMouse mouseEvent = null;
        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (Physics.Raycast(ray, out RaycastHit hit, maxDistance, mask))
            mouseEvent = hit.collider.GetComponentInParent<IMouse>();

        if (mouseEvent != _current)
        {
            _current?.Unhover();
            _current = mouseEvent;
            _current?.Hover();
        }

        if (_current != null && Mouse.current.leftButton.wasPressedThisFrame)
            _current.Click();
    }

    void OnDisable()
    {
        _current?.Unhover();
        _current = null;
    }
}
