using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Collider), typeof(Rigidbody))]
public class MeleeHitbox : MonoBehaviour
{
    [Tooltip("Layer dei bersagli: Enemy per la hitbox del PG, Player per quella dei nemici.")]
    [SerializeField] private LayerMask targetLayers = ~0;

    private Collider area;
    private readonly HashSet<IDamageable> alreadyHit = new HashSet<IDamageable>();
    private GameObject source;
    private float damage;
    private float knockbackDistance;
    private bool hitAllTargets;

    private void Awake()
    {
        area = GetComponent<Collider>();
        area.isTrigger = true;
        area.enabled = false;

        Rigidbody body = GetComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
    }

    public void Configure(GameObject source, float damage, float knockbackDistance, bool hitAllTargets)
    {
        this.source = source;
        this.damage = damage;
        this.knockbackDistance = knockbackDistance;
        this.hitAllTargets = hitAllTargets;
    }

    public void SetTargetLayers(LayerMask layers)
    {
        targetLayers = layers;
    }

    public void Activate()
    {
        alreadyHit.Clear();
        area.enabled = true;
    }

    public void Deactivate()
    {
        area.enabled = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        if ((targetLayers.value & (1 << other.gameObject.layer)) == 0) return;
        if (source != null && other.transform.IsChildOf(source.transform)) return;

        IDamageable damageable = other.GetComponentInParent<IDamageable>();
        if (damageable == null || alreadyHit.Contains(damageable)) return;
        if (!hitAllTargets && alreadyHit.Count > 0) return;

        alreadyHit.Add(damageable);

        Vector3 direction = source != null ? other.transform.position - source.transform.position : transform.forward;
        direction.y = 0f;
        direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : transform.forward;

        damageable.TakeDamage(damage, direction, knockbackDistance, source);
    }
}