using System;
using System.Collections;
using UnityEngine;

public class SniperEnemyController : EnemyRobotController
{
    private enum State { Start, Idle, Attack, Fallback }

    [Header("Start")]
    [SerializeField] private float startDelay = 1f;

    [Header("Attack")]
    [SerializeField] private Transform muzzle;
    [SerializeField] private float shotOriginHeight = 1.2f;
    [SerializeField] private float aimHeight = 1f;
    [SerializeField] private float aimLockTime = 0.35f;
    [SerializeField] private LayerMask hitMask = ~0;

    [Header("Fallback")]
    [SerializeField] private float fallbackTriggerDistance = 6f;
    [SerializeField] private float fallbackSafeDistance = 9f;
    [SerializeField] private float fallbackMaxDuration = 3f;
    [SerializeField] private float fallbackCooldown = 5f;
    [SerializeField] private float fleeStepDistance = 4f;

    protected override RobotType EnemyType => RobotType.Sniper;

    private State state;
    private float stateStartTime;
    private float lastAttackEndTime = float.NegativeInfinity;
    private float fallbackCooldownEndTime;

    private float attackStartTime;
    private bool aimLocked;
    private Vector3 lockedAimPoint;

    private void OnValidate()
    {
        fallbackSafeDistance = Mathf.Max(fallbackSafeDistance, fallbackTriggerDistance + 0.5f);
    }

    protected override void OnEnable()
    {
        base.OnEnable();

        state = State.Start;
        stateStartTime = Time.time;
        fallbackCooldownEndTime = 0f;
    }

    protected override void Update()
    {
        base.Update();

        if (PlayerTarget == null || Profile == null) return;

        switch (state)
        {
            case State.Start:
                UpdateStart();
                break;

            case State.Idle:
                UpdateIdle();
                break;

            case State.Attack:
                UpdateAttack();
                break;

            case State.Fallback:
                UpdateFallback();
                break;
        }
    }

    private void UpdateStart()
    {
        if (Time.time - stateStartTime >= startDelay)
            state = State.Idle;
    }

    private void UpdateIdle()
    {
        StopMoving();

        bool fallbackInCooldown = Time.time < fallbackCooldownEndTime;

        if (!fallbackInCooldown && DistanceToPlayer() <= fallbackTriggerDistance)
        {
            EnterFallback();
            return;
        }

        if (Time.time - lastAttackEndTime >= Profile.recoveryTime && TickAttackDelay())
            EnterAttack();
    }

    private void EnterAttack()
    {
        state = State.Attack;
        attackStartTime = Time.time;
        aimLocked = false;
        Debug.Log("CARICO ATTACCO SNIPER");
        animator.SetInteger("AttackState", 1);

        ResetAttackDelay();
        StopMoving();
    }

    private void UpdateAttack()
    {
        float chargeTime = Profile.windupTime;
        float elapsed = Time.time - attackStartTime;

        if (!aimLocked && elapsed >= chargeTime - aimLockTime)
        {
            lockedAimPoint = GetAimPoint();
            aimLocked = true;
        }

        if (elapsed < chargeTime) return;

        FireShot();

        lastAttackEndTime = Time.time;
        state = State.Idle;
    }

    private Vector3 GetAimPoint()
    {
        return PlayerTarget.position + Vector3.up * aimHeight;
    }

    private void FireShot()
    {
        Debug.Log("SPARO SNIPER");
        animator.SetInteger("AttackState", 2);

        Vector3 origin = muzzle != null
            ? muzzle.position
            : transform.position + Vector3.up * shotOriginHeight;

        Vector3 target = aimLocked ? lockedAimPoint : GetAimPoint();
        Vector3 direction = (target - origin).normalized;
        float range = Profile.attackRange;

        Vector3 end = origin + direction * range;

        RaycastHit[] hits = Physics.RaycastAll(origin, direction, range, hitMask, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider.transform.IsChildOf(transform)) continue;

            end = hit.point;

            IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
            damageable?.TakeDamage(Profile.damage, direction, Profile.knockbackDistance, gameObject);
            break;
        }

        StartCoroutine(ResetAttackAnimation());

        Debug.DrawLine(origin, end, Color.red, 0.15f);
    }

    private IEnumerator ResetAttackAnimation()
    {
        yield return new WaitForSeconds(0.15f);
        animator.SetInteger("AttackState", 0);
    }

    private void EnterFallback()
    {
        state = State.Fallback;
        stateStartTime = Time.time;

        ResetAttackDelay();
    }

    private void UpdateFallback()
    {
        // Sì: ci siamo allontanati abbastanza, torno in IDLE senza cooldown.
        if (DistanceToPlayer() >= fallbackSafeDistance)
        {
            state = State.Idle;
            return;
        }

        // Sì: tempo scaduto, Cooldown Fallback e torno in IDLE.
        if (Time.time - stateStartTime >= fallbackMaxDuration)
        {
            fallbackCooldownEndTime = Time.time + fallbackCooldown;
            state = State.Idle;
            return;
        }

        // No: continuo ad allontanarmi dal PG.
        MoveAwayFromPlayer(fleeStepDistance);
    }

    private float DistanceToPlayer()
    {
        Vector3 toPlayer = PlayerTarget.position - transform.position;
        toPlayer.y = 0f;
        return toPlayer.magnitude;
    }

    protected override void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.85f, 0f);
        Gizmos.DrawWireSphere(transform.position, fallbackTriggerDistance);

        Gizmos.color = new Color(0.2f, 0.9f, 0.3f);
        Gizmos.DrawWireSphere(transform.position, fallbackSafeDistance);
    }
}
