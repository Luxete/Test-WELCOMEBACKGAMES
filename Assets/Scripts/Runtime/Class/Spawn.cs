using UnityEngine;
using UnityEngine.Events;

public class Spawn : MonoBehaviour
{
    public UnityEvent OnSpawn;


    public void OnEnable()
    {
        OnSpawn?.Invoke();
    }
}
