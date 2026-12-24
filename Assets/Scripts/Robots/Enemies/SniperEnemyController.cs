using System;
using System.Collections;
using UnityEngine;

public class SniperEnemyController : EnemyRobotController
{
    private enum State { Start, Idle, Attack, Fallback }

    [Header("Start")]
    [SerializeField] private float startDelay = 1f;

    [Header("Attack")]
    [SerializeField] private float shotOriginHeight = 1.2f;
    [SerializeField] private float aimHeight = 1f;
    [SerializeField] private float aimLockTime = 0.35f;
    [SerializeField] private float feedbackTime = 0.5f;
    [SerializeField] private LayerMask hitMask = ~0;

    [Header("Fallback")]
    [SerializeField] private float fallbackTriggerDistance = 6f;
    [SerializeField] private float fallbackSafeDistance = 9f;
    [SerializeField] private float fallbackMaxDuration = 3f;
    [SerializeField] private float fallbackCooldown = 5f;
    [SerializeField] private float fleeStepDistance = 4f;

    protected override RobotType EnemyType => RobotType.Sniper;

    private const int ShotBufferSize = 16;

    private State state;
    private float stateStartTime;
    private float lastAttackEndTime = float.NegativeInfinity;
    private float fallbackCooldownEndTime;

    private float attackStartTime;
    private bool aimLocked;
    private bool feedbackSent;
    private Vector3 lockedAimPoint;
    private readonly RaycastHit[] shotBuffer = new RaycastHit[ShotBufferSize];

    private void OnValidate()
    {
        fallbackSafeDistance = Mathf.Max(fallbackSafeDistance, fallbackTriggerDistance + 0.5f);
    }

    protected override void Awake()
    {
        base.Awake();
        shotLine = ShotLine;
    }

    protected override void OnEnable()
    {
        base.OnEnable();

        state = State.Start;
        stateStartTime = Time.time;
        fallbackCooldownEndTime = 0f;

        if (shotLine != null) shotLine.Hide();
    }

    protected override void OnDisable()
    {
        base.OnDisable();

        if (shotLine != null) shotLine.Hide();

        if (animator != null)
            animator.SetInteger("AttackState", 0);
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
        feedbackSent = false;
        animator.SetInteger("AttackState", 1);

        //FEEDBACK CARICA ATTACCO

        ResetAttackDelay();
        StopMoving();
    }

    private void UpdateAttack()
    {
        float chargeTime = Profile.windupTime;
        float elapsed = Time.time - attackStartTime;

        if (!feedbackSent && elapsed >= chargeTime - feedbackTime)
        {
            feedbackSent = true;
            //FEEDBACK INIZIO ATTACCO
            if (attackWindupVfx != null)
                attackWindupVfx.SetActive(true);
        }

        if (!aimLocked && elapsed >= chargeTime - aimLockTime)
        {
            lockedAimPoint = GetAimPoint();
            aimLocked = true;
        }

        if (elapsed < chargeTime)
        {
            UpdateShotLine();
            return;
        }

        FireShot();

        lastAttackEndTime = Time.time;
        state = State.Idle;
    }

    private Vector3 GetAimPoint()
    {
        return PlayerTarget.position + Vector3.up * aimHeight;
    }

    private Vector3 GetShotOrigin()
    {
        return muzzle != null
            ? muzzle.position
            : transform.position + Vector3.up * shotOriginHeight;
    }

    private void UpdateShotLine()
    {
        Vector3 origin = GetShotOrigin();
        Vector3 target = aimLocked ? lockedAimPoint : GetAimPoint();
        Vector3 direction = (target - origin).normalized;

        TraceShot(origin, direction, out Vector3 end, out _);
        shotLine.Show(origin, end);
    }

    private bool TraceShot(Vector3 origin, Vector3 direction, out Vector3 end, out RaycastHit closestHit)
    {
        float range = Profile.attackRange;

        end = origin + direction * range;
        closestHit = default;

        int count = Physics.RaycastNonAlloc(origin, direction, shotBuffer, range, hitMask, QueryTriggerInteraction.Ignore);

        bool found = false;
        float closestDistance = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = shotBuffer[i];

            if (hit.collider.transform.IsChildOf(transform)) continue;
            if (hit.distance >= closestDistance) continue;

            closestDistance = hit.distance;
            closestHit = hit;
            end = hit.point;
            found = true;
        }

        return found;
    }

    private void FireShot()
    {
        animator.SetInteger("AttackState", 2);

        Vector3 origin = GetShotOrigin();

        Vector3 target = aimLocked ? lockedAimPoint : GetAimPoint();
        Vector3 direction = (target - origin).normalized;

        if (TraceShot(origin, direction, out Vector3 end, out RaycastHit hit))
        {
            IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
            damageable?.TakeDamage(Profile.damage, direction, Profile.knockbackDistance, gameObject);
        }

        //FEEDBACK COLPO RANGED
        if (attackExeVfx != null)
            attackExeVfx.SetActive(true);
        shotLine.Fire(origin, end);

        StartCoroutine(ResetAttackAnimation());
    }

    private IEnumerator ResetAttackAnimation()
    {
        yield return new WaitForSeconds(0.15f);
        animator.SetInteger("AttackState", 0);
        //FEEDBACK COOLDOWN ATTACCO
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