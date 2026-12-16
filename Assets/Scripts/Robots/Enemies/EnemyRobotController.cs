using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;
using Random = UnityEngine.Random;

[RequireComponent(typeof(NavMeshAgent))]
public abstract class EnemyRobotController : MonoBehaviour, IDamageable
{
    protected enum JumpKind { Side, Back }

    private enum State { Start, Chase, Attack, Jump, Fallback }

    [Serializable]
    private struct JumpDelayOption
    {
        public float weight;
        public Vector2 delayRange;
    }

    [Header("References")]
    [SerializeField] protected RobotPlayerController player;
    [SerializeField] private RobotsList robotsList;
    [SerializeField] private MeleeHitbox meleeHitbox;
    [SerializeField] private MeleeAttackAnimation meleeAnimation;

    [Header("Start")]
    [SerializeField] private float startDelay = 1f;

    [Header("Movement")]
    [SerializeField] private float speedScale = 1f;
    [SerializeField] private float rotationSpeed = 720f;
    [SerializeField] private float repathInterval = 0.25f;
    [SerializeField, Range(0.3f, 1f)] private float approachRadiusFactor = 0.8f;
    [SerializeField] private int slotSamples = 12;
    [SerializeField] private float slotSpacing = 1f;
    [SerializeField] private float navSampleDistance = 1f;
    [SerializeField] private float gravity = -20f;

    [Header("Jump")]
    [SerializeField] private float jumpCooldown = 3f;
    [SerializeField] private float failedJumpRetryDelay = 0.5f;
    [SerializeField] private float jumpHeight = 1.2f;
    [FormerlySerializedAs("jumpDelays")]
    [SerializeField] private JumpDelayOption[] sideJumpDelays = DefaultJumpDelays();
    [SerializeField] private JumpDelayOption[] backJumpDelays = DefaultJumpDelays();

    public Vector3 ClaimedPoint { get; private set; }
    public float CurrentHitPoints => currentHitPoints;

    protected abstract RobotType EnemyType { get; }
    protected abstract bool TryGetRequiredJump(out JumpKind jump);

    private static readonly List<EnemyRobotController> ActiveEnemies = new List<EnemyRobotController>();

    private NavMeshAgent agent;
    private RobotProfile profile;
    private State state;
    private float stateStartTime;
    private float lastAttackEndTime = float.NegativeInfinity;
    private float lastJumpTime = float.NegativeInfinity;
    private float nextRepathTime;
    private float currentHitPoints;

    private static JumpDelayOption[] DefaultJumpDelays()
    {
        return new[]
        {
            new JumpDelayOption { weight = 30f, delayRange = new Vector2(0f, 0.15f) },
            new JumpDelayOption { weight = 40f, delayRange = new Vector2(0.3f, 0.5f) },
            new JumpDelayOption { weight = 30f, delayRange = new Vector2(0.65f, 0.85f) }
        };
    }

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        agent.updateRotation = false;

        if (player == null) player = FindFirstObjectByType<RobotPlayerController>();
        if (meleeHitbox == null) meleeHitbox = GetComponentInChildren<MeleeHitbox>();
        if (meleeAnimation == null) meleeAnimation = GetComponentInChildren<MeleeAttackAnimation>();

        profile = robotsList != null ? robotsList.GetProfile(EnemyType) : null;
        if (profile == null || meleeHitbox == null || meleeAnimation == null)
        {
            Debug.LogError($"[{GetType().Name}] Servono RobotsList con il profilo {EnemyType}, MeleeHitbox e MeleeAttackAnimation.", this);
            enabled = false;
            return;
        }

        agent.speed = profile.moveSpeed * speedScale;
        currentHitPoints = profile.maxHitPoints;
        ClaimedPoint = transform.position;
    }

    private void OnEnable()
    {
        ActiveEnemies.Add(this);
        state = State.Start;
        stateStartTime = Time.time;

        meleeAnimation.HitboxEnabled += HandleHitboxEnabled;
        meleeAnimation.HitboxDisabled += HandleHitboxDisabled;
        meleeAnimation.Aborted += HandleAttackAborted;
    }

    private void OnDisable()
    {
        ActiveEnemies.Remove(this);

        if (meleeAnimation == null) return;
        meleeAnimation.HitboxEnabled -= HandleHitboxEnabled;
        meleeAnimation.HitboxDisabled -= HandleHitboxDisabled;
        meleeAnimation.Aborted -= HandleAttackAborted;
    }

    private void Update()
    {
        if (player == null) return;

        FacePlayer();

        switch (state)
        {
            case State.Start: UpdateStart(); break;
            case State.Chase: UpdateChase(); break;
        }
    }

    #region Start

    private void UpdateStart()
    {
        if (Time.time - stateStartTime >= startDelay) state = State.Chase;
    }

    #endregion
    #region Chase

    private void UpdateChase()
    {
        if (TryGetRequiredJump(out JumpKind jump) && Time.time - lastJumpTime >= jumpCooldown)
        {
            EnterJump(jump);
            return;
        }

        if (IsPlayerInAttackRange())
        {
            StopMoving();
            if (Time.time - lastAttackEndTime >= profile.recoveryTime) StartAttack();
            return;
        }

        MoveToFreePoint();
    }

    protected bool IsInsidePlayerAttackRange()
    {
        Vector3 toEnemy = transform.position - player.transform.position;
        toEnemy.y = 0f;
        return toEnemy.magnitude <= player.CurrentProfile.attackRange;
    }

    private bool IsPlayerInAttackRange()
    {
        Vector3 toPlayer = player.transform.position - transform.position;
        toPlayer.y = 0f;
        return toPlayer.magnitude <= profile.attackRange;
    }

    private void MoveToFreePoint()
    {
        if (Time.time < nextRepathTime) return;
        nextRepathTime = Time.time + repathInterval;

        Vector3 center = player.transform.position;
        float radius = profile.attackRange * approachRadiusFactor;

        Vector3 best = center;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < slotSamples; i++)
        {
            float angle = i * Mathf.PI * 2f / slotSamples;
            Vector3 candidate = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, navSampleDistance, NavMesh.AllAreas)) continue;
            if (IsClaimedByOthers(hit.position)) continue;

            float distance = (hit.position - transform.position).sqrMagnitude;
            if (distance < bestDistance)
            {
                best = hit.position;
                bestDistance = distance;
            }
        }

        ClaimedPoint = best;

        if (agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            agent.isStopped = false;
            agent.SetDestination(best);
        }
    }

    private bool IsClaimedByOthers(Vector3 point)
    {
        foreach (EnemyRobotController other in ActiveEnemies)
        {
            if (other == this) continue;
            if ((other.ClaimedPoint - point).sqrMagnitude < slotSpacing * slotSpacing) return true;
        }
        return false;
    }

    private void StopMoving()
    {
        if (agent.isActiveAndEnabled && agent.isOnNavMesh) agent.isStopped = true;
        ClaimedPoint = transform.position;
    }

    private void FacePlayer()
    {
        Vector3 direction = player.transform.position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return;

        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction), rotationSpeed * Time.deltaTime);
    }

    #endregion
    #region Attack

    private void StartAttack()
    {
        state = State.Attack;
        meleeHitbox.Configure(gameObject, profile.damage, profile.knockbackDistance, profile.attackKind == AttackKind.MeleeArea);
        meleeAnimation.PlayAttack();
    }

    private void HandleHitboxEnabled()
    {
        if (state != State.Attack) return;
        meleeHitbox.Activate();
    }

    private void HandleHitboxDisabled()
    {
        if (state != State.Attack) return;
        FinishAttack();
    }

    private void HandleAttackAborted()
    {
        if (state != State.Attack) return;
        FinishAttack();
    }

    private void FinishAttack()
    {
        meleeHitbox.Deactivate();
        lastAttackEndTime = Time.time;
        state = State.Chase;
    }

    #endregion
    #region Jump

    private void EnterJump(JumpKind kind)
    {
        state = State.Jump;
        StopMoving();
        StartCoroutine(JumpRoutine(kind));
    }

    private IEnumerator JumpRoutine(JumpKind kind)
    {
        yield return new WaitForSeconds(PickJumpDelay(kind == JumpKind.Back ? backJumpDelays : sideJumpDelays));

        float duration = JumpDuration();
        float nominalDistance = JumpTraveled(duration);
        if (!TryFindJumpTarget(kind, nominalDistance, out Vector3 target))
        {
            lastJumpTime = Time.time - jumpCooldown + failedJumpRetryDelay;
            state = State.Chase;
            yield break;
        }

        Vector3 start = transform.position;
        ClaimedPoint = target;
        agent.enabled = false;

        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float u = t / duration;
            float progress = nominalDistance > 0.0001f ? Mathf.Clamp01(JumpTraveled(t) / nominalDistance) : u;
            Vector3 position = Vector3.Lerp(start, target, progress);
            position.y += 4f * jumpHeight * u * (1f - u);
            transform.position = position;
            yield return null;
        }

        transform.position = target;
        agent.enabled = true;
        agent.Warp(target);

        lastJumpTime = Time.time;
        state = State.Chase;
    }

    private float JumpDuration()
    {
        return 2f * Mathf.Sqrt(2f * jumpHeight / Mathf.Max(0.01f, Mathf.Abs(gravity)));
    }

    private float JumpTraveled(float t)
    {
        float baseSpeed = profile.moveSpeed * speedScale;
        float launchDuration = Mathf.Max(0.01f, profile.jumpLaunchDuration);
        float launchTime = Mathf.Min(t, launchDuration);
        float launchPart = launchTime - launchTime * launchTime / (2f * launchDuration);
        float extra = profile.jumpLaunchMultiplier - profile.jumpMoveMultiplier;

        return baseSpeed * (profile.jumpMoveMultiplier * t + extra * launchPart);
    }

    private float PickJumpDelay(JumpDelayOption[] options)
    {
        float total = 0f;
        foreach (JumpDelayOption option in options) total += option.weight;

        float roll = Random.value * total;
        foreach (JumpDelayOption option in options)
        {
            if (roll <= option.weight) return Random.Range(option.delayRange.x, option.delayRange.y);
            roll -= option.weight;
        }

        return 0f;
    }

    // Salto indietro: lontano dal PG se c'è spazio, altrimenti laterale. Salto laterale: da un lato o dall'altro.
    private bool TryFindJumpTarget(JumpKind kind, float distance, out Vector3 target)
    {
        Vector3 toPlayer = player.transform.position - transform.position;
        toPlayer.y = 0f;
        Vector3 forward = toPlayer.sqrMagnitude > 0.0001f ? toPlayer.normalized : transform.forward;
        Vector3 lateral = Vector3.Cross(Vector3.up, forward);

        if (kind == JumpKind.Back && TrySampleJumpPoint(transform.position - forward * distance, out target)) return true;

        float side = Random.value < 0.5f ? 1f : -1f;
        for (int i = 0; i < 2; i++)
        {
            if (TrySampleJumpPoint(transform.position + lateral * side * distance, out target)) return true;
            side = -side;
        }

        target = default;
        return false;
    }

    private bool TrySampleJumpPoint(Vector3 candidate, out Vector3 target)
    {
        if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, navSampleDistance, NavMesh.AllAreas) &&
            !NavMesh.Raycast(transform.position, hit.position, out _, NavMesh.AllAreas) &&
            !IsClaimedByOthers(hit.position))
        {
            target = hit.position;
            return true;
        }

        target = default;
        return false;
    }

    #endregion
    #region Damage

    public void TakeDamage(float amount, Vector3 knockbackDirection, float knockbackDistance, GameObject source)
    {
        currentHitPoints -= amount;
        if (currentHitPoints <= 0f) Destroy(gameObject);
    }

    #endregion
}
