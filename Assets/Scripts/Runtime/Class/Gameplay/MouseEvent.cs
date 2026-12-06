using UnityEngine;
using UnityEngine.Events;

public class MouseEvent : MonoBehaviour, IMouse
{
    public UnityEvent OnHover;
    public UnityEvent OnUnhover;
    public UnityEvent OnClick;

    public void Hover() => OnHover.Invoke();
    public void Unhover() => OnUnhover.Invoke();
    public void Click() => OnClick.Invoke();
}
