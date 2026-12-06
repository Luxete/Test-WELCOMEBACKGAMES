using UnityEngine;
using UnityEngine.Events;

public class Health : MonoBehaviour, IDamageable
{
    [field: SerializeField] public float CurrentHealth { get; private set; } = 100f;
    [field: SerializeField] public float MaxHealth { get; private set; } = 100f;
    public UnityEvent<float> OnHealthChanged;
    public UnityEvent OnDeath;

    [ContextMenu("Take 10 Damage")]
    void DebugDamage() => TakeDamage(10f);

    public void TakeDamage(float damage)
    {
        CurrentHealth -= damage;
        CurrentHealth = Mathf.Clamp(CurrentHealth, 0f, MaxHealth);
        OnHealthChanged?.Invoke(CurrentHealth / MaxHealth);

        if (CurrentHealth <= 0f)
        {
            OnDeath?.Invoke();
        }
    }

    public void Reset()
    {
        CurrentHealth = MaxHealth;
    }
}
