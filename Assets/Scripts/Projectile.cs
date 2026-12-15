using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class Projectile : MonoBehaviour
{
    private Vector3 direction;
    private float damage;
    private float knockbackDistance;
    private GameObject source;
    private bool hasHit;

    public void Launch(Vector3 direction, float speed, float damage, float knockbackDistance, float lifetime, GameObject source)
    {
        this.direction = direction;
        this.damage = damage;
        this.knockbackDistance = knockbackDistance;
        this.source = source;

        Rigidbody body = GetComponent<Rigidbody>();
        body.useGravity = false;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.linearVelocity = direction * speed;

        Collider[] ownColliders = GetComponentsInChildren<Collider>();
        foreach (Collider sourceCollider in source.GetComponentsInChildren<Collider>())
        {
            foreach (Collider ownCollider in ownColliders)
                Physics.IgnoreCollision(ownCollider, sourceCollider);
        }

        Destroy(gameObject, lifetime);
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (hasHit) return;
        hasHit = true;

        IDamageable damageable = collision.collider.GetComponentInParent<IDamageable>();
        damageable?.TakeDamage(damage, direction, knockbackDistance, source);

        Destroy(gameObject);
    }
}