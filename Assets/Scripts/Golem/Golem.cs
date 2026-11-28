using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(CapsuleCollider))]
public class Golem : ArmyElement
{
    [Header("Onde de choc")]
    [SerializeField, Min(0.1f)] float m_ShockwaveRadius = 5f;
    [SerializeField, Min(0f)] float m_ShockwaveDamage = 20f;
    [SerializeField, Min(0.1f)] float m_ShockwaveCooldown = 3f;
    [SerializeField, Min(0f)] float m_ShockwavePreparation = 0.6f;
    float nextShockwave;
    public float ShockwaveRadius => m_ShockwaveRadius;
    public float ShockwaveDamage => m_ShockwaveDamage;
    public float ShockwavePreparation => m_ShockwavePreparation;
    public bool CanShockwave => Health > 0f && Time.time >= nextShockwave;
    public int ShockwavesEmitted { get; private set; }
    public int LastHitCount { get; private set; }

    public bool CanHitFrom(Vector3 origin, ArmyElement enemy)
    {
        if (enemy == null || enemy == this || enemy.Health <= 0f || enemy.CompareTag(tag) ||
            !enemy.gameObject.activeInHierarchy ||
            (enemy.transform.position - origin).sqrMagnitude > m_ShockwaveRadius * m_ShockwaveRadius) return false;
        // Solid terrain and walls stop the wave; units do not shield other units.
        Vector3 start = origin + Vector3.up * 0.5f, end = enemy.transform.position + Vector3.up * 0.5f;
        foreach (var hit in Physics.RaycastAll(start, (end - start).normalized, Vector3.Distance(start, end),
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<ArmyElement>() != null ||
                hit.collider.GetComponentInParent<Missile>() != null ||
                hit.collider.GetComponentInParent<Rocket>() != null) continue;
            return false;
        }
        return true;
    }

    public int CountTargets(Vector3 origin, IEnumerable<ArmyElement> candidates)
    {
        int count = 0;
        var seen = new HashSet<ArmyElement>();
        foreach (var enemy in candidates)
            if (enemy != null && seen.Add(enemy) && CanHitFrom(origin, enemy)) count++;
        return count;
    }

    public bool TryShockwave()
    {
        if (!CanShockwave) return false;
        var targets = new List<Health>();
        // One hit per unit, regardless of collider count or the child holding Health.
        foreach (var enemy in FindObjectsByType<ArmyElement>(FindObjectsSortMode.None))
            if (CanHitFrom(transform.position, enemy))
            {
                var health = enemy.GetComponentInChildren<Health>();
                if (health != null && !targets.Contains(health)) targets.Add(health);
            }
        if (targets.Count == 0) return false;
        nextShockwave = Time.time + m_ShockwaveCooldown;
        LastHitCount = targets.Count;
        ShockwavesEmitted++;
        foreach (var health in targets) if (health != null) health.InflictDamage(m_ShockwaveDamage);
        if (Application.isPlaying) GolemShockwaveEffect.Show(transform.position, m_ShockwaveRadius, 0.5f, false);
        return true;
    }
}
