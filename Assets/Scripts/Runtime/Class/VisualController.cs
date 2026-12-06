using System;
using System.Collections;
using UnityEngine;
using WBG.TechArt;

public class VisualController : MonoBehaviour
{
    Renderer _renderer;
    Color _color = Color.white;
    public float _damage, _dissolve, _flash;
    bool _highlighted;



    void OnEnable()
    {
        _renderer = GetComponent<Renderer>();
        _flash = 0f;
        _dissolve = 1f;
        Apply();
    }

    public void SetColor(Color c) { _color = c; Apply(); }
    public void SetDamage(float d) { _damage = Mathf.Clamp01(d); print(_damage); Apply(); }
    public void SetDissolve(float duration)
    {

        StartCoroutine(Tween(_dissolve, 0, duration, x => _dissolve = x));
    }
    public void SetHighlighted(bool h) { _highlighted = h; Apply(); }
    public void SetFlash(float duration)
    {
        StartCoroutine(Tween(1, 0, duration, x => _flash = x));
    }

    public void SetRandomColor()
    {
        _color = new Color(UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value);
        print($"SetRandomColor: {_color}");
        Apply();
    }

    void Apply()
    {
        RSUV.Set(_renderer, RSUV.Begin().Color(_color, 4).Norm(_damage, 6)
                      .Norm(_dissolve, 6).Bool(_highlighted).Norm(_flash, 7));
    }

    IEnumerator Tween(float from, float to, float duration, Action<float> set)
    {
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            set(Mathf.Lerp(from, to, t / duration));
            yield return null;
            Apply();
        }
        set(to);
        Apply();
    }
}