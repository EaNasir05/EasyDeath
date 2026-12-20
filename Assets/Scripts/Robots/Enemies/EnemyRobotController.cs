
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

[RequireComponent(typeof(NavMeshAgent))]
public abstract class EnemyRobotController : MonoBehaviour, IDamageable
{
    protected enum JumpKind { Side, Back }

    [Serializable]
    protected struct JumpDelayOption
    {
        public float weight;
        public Vector2 delayRange;
    }

    [Header("References")]
    [SerializeField] protected RobotPlayerController player;
    protected Transform PlayerTarget { get; private set; }
    [SerializeField] private RobotsList robotsList;
    [SerializeField] protected MeleeHitbox meleeHitbox;
    [SerializeField] protected MeleeAttackAnimation meleeAnimation;
    [SerializeField] private Animator animator;
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int JumpHash = Animator.StringToHash("Jump");

    [Header("Movement")]
    [SerializeField] private float speedScale = 1f;
    [SerializeField] protected float rotationSpeed = 720f;
    [SerializeField] private float repathInterval = 0.2f;
    [SerializeField, Range(0.3f, 1f)] private float approachRadiusFactor = 0.8f;
    [SerializeField] private int slotSamples = 12;
    [SerializeField] private float slotSpacing = 1f;
    [SerializeField] private float navSampleDistance = 1f;
    [Tooltip("Scrive in console la distanza reale dal PG quando inizia un attacco.")]
    [SerializeField] private bool logAttackRange;
    private float movementSpeed;

    private const float AgentRecoverDistance = 3f;

    protected NavMeshAgent Agent { get; private set; }
    protected RobotProfile Profile { get; private set; }

    protected bool IsMeleeAttackActive => meleeAttackActive;
    protected bool CanStartMeleeAttack =>
        meleeAnimation != null && Profile != null && meleeAnimation.CanAttack(Profile.recoveryTime);
    protected bool IsJumping { get; private set; }

    public Vector3 ClaimedPoint { get; private set; }
    public float CurrentHitPoints => currentHitPoints;

    protected abstract RobotType EnemyType { get; }

    private static readonly List<EnemyRobotController> ActiveEnemies = new();

    private float currentHitPoints;
    private float nextRepathTime = float.NegativeInfinity;
    private bool meleeAttackActive;

    protected virtual void Awake()
    {
        Agent = GetComponent<NavMeshAgent>();
        Agent.updateRotation = false;

        if (player == null)
            player = FindFirstObjectByType<RobotPlayerController>();
        
        if (player != null)
            PlayerTarget = player.transform.GetComponentInChildren<CharacterController>().transform;

        if (meleeHitbox == null)
            meleeHitbox = GetComponentInChildren<MeleeHitbox>();

        if (meleeAnimation == null)
            meleeAnimation = GetComponentInChildren<MeleeAttackAnimation>();
        
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        Profile = robotsList != null ? robotsList.GetProfile(EnemyType) : null;

        if (Profile == null)
        {
            Debug.LogError($"[{GetType().Name}] Profilo {EnemyType} non trovato in RobotsList.", this);
            enabled = false;
            return;
        }

        movementSpeed = Profile.moveSpeed * speedScale;
        Agent.speed = movementSpeed;
        currentHitPoints = Profile.maxHitPoints;
        ClaimedPoint = transform.position;
    }

    protected virtual void OnEnable()
    {
        if (!ActiveEnemies.Contains(this))
            ActiveEnemies.Add(this);

        if (meleeAnimation != null)
        {
            meleeAnimation.HitboxEnabled += HandleHitboxEnabled;
            meleeAnimation.HitboxDisabled += HandleHitboxDisabled;
            meleeAnimation.AttackEnded += HandleAttackEnded;
            meleeAnimation.Aborted += HandleAttackAborted;
        }
    }

    protected virtual void OnDisable()
    {
        ActiveEnemies.Remove(this);

        if (meleeAnimation != null)
        {
            meleeAnimation.HitboxEnabled -= HandleHitboxEnabled;
            meleeAnimation.HitboxDisabled -= HandleHitboxDisabled;
            meleeAnimation.AttackEnded -= HandleAttackEnded;
            meleeAnimation.Aborted -= HandleAttackAborted;
        }

        if (meleeHitbox != null)
            meleeHitbox.Deactivate();

        meleeAttackActive = false;
    }

    protected virtual void Update()
    {
        if (player != null)
            FacePlayer();

        UpdateMovementAnimation();
    }

    private void UpdateMovementAnimation()
    {
        if (animator == null) return;

        float speed = 0f;

        if (Agent != null &&
            Agent.enabled &&
            Agent.isOnNavMesh &&
            movementSpeed > 0.01f)
        {
            speed = Mathf.Clamp01(Agent.velocity.magnitude / movementSpeed);
        }

        animator.SetFloat(SpeedHash, speed);
    }

    protected void UpdatePlayerTarget(Transform newTarget)
    {
        PlayerTarget = newTarget;
    }

    protected void FacePlayer()
    {
        if (player == null) return;

        Vector3 direction = PlayerTarget.position - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude < 0.0001f) return;

        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            Quaternion.LookRotation(direction),
            rotationSpeed * Time.deltaTime
        );
    }

    protected bool IsInsidePlayerAttackRange()
    {
        if (player == null || player.CurrentProfile == null) return false;

        Vector3 direction = transform.position - PlayerTarget.position;
        direction.y = 0f;

        return direction.sqrMagnitude <=
               player.CurrentProfile.attackRange * player.CurrentProfile.attackRange;
    }

    protected bool IsPlayerInEnemyAttackRange()
    {
        if (player == null || Profile == null) return false;

        Vector3 direction = PlayerTarget.position - transform.position;
        direction.y = 0f;

        return direction.sqrMagnitude <= Profile.attackRange * Profile.attackRange;
    }

    protected void MoveToFreePoint()
    {
        if (player == null || Profile == null || PlayerTarget == null) return;
        if (!EnsureAgentOnNavMesh()) return;
        if (Time.time < nextRepathTime) return;

        nextRepathTime = Time.time + repathInterval;

        Vector3 playerPosition = PlayerTarget.position;

        Vector3 away = transform.position - playerPosition;
        away.y = 0f;
        Vector3 baseDirection = away.sqrMagnitude > 0.0001f ? away.normalized : -transform.forward;

        float radius = Mathf.Max(0.1f, Profile.attackRange * approachRadiusFactor);
        float angleStep = 360f / Mathf.Max(1, slotSamples);

        Vector3 destination = default;
        bool found = false;

        // Punto alla distanza d'attacco dal PG, dal lato in cui si trova già il nemico.
        // Se è occupato da un altro nemico o fuori dal NavMesh si ruota attorno al PG.
        for (int i = 0; i < slotSamples && !found; i++)
        {
            float angle = i == 0 ? 0f : ((i + 1) / 2) * angleStep * (i % 2 == 1 ? 1f : -1f);
            Vector3 candidate = playerPosition + Quaternion.Euler(0f, angle, 0f) * baseDirection * radius;

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, navSampleDistance, NavMesh.AllAreas)) continue;
            if (IsClaimedByOthers(hit.position)) continue;

            destination = hit.position;
            found = true;
        }

        Agent.isStopped = false;

        if (!found)
        {
            // Nessun punto libero: vado verso la posizione del PG proiettata sul NavMesh.
            // Se il PG è fuori dal NavMesh tengo l'ultima destinazione invece di restare fermo.
            if (!NavMesh.SamplePosition(playerPosition, out NavMeshHit playerHit, navSampleDistance * 2f, NavMesh.AllAreas))
                return;

            destination = playerHit.position;
        }

        ClaimedPoint = destination;
        Agent.SetDestination(destination);
    }

    protected void StopMoving()
    {
        if (Agent != null && Agent.isActiveAndEnabled && Agent.isOnNavMesh)
        {
            Agent.isStopped = true;
            Agent.velocity = Vector3.zero;
        }

        ClaimedPoint = transform.position;
    }

    private bool EnsureAgentOnNavMesh()
    {
        if (Agent == null || !Agent.isActiveAndEnabled) return false;
        if (Agent.isOnNavMesh) return true;

        if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, AgentRecoverDistance, NavMesh.AllAreas))
            return Agent.Warp(hit.position);

        return false;
    }

    protected bool BeginMeleeAttack()
    {
        if (meleeHitbox == null || meleeAnimation == null || meleeAttackActive)
            return false;

        meleeAttackActive = true;

        if (logAttackRange && PlayerTarget != null)
        {
            Vector3 flat = PlayerTarget.position - transform.position;
            flat.y = 0f;
            Debug.Log($"[{GetType().Name}] Inizio attacco a distanza {flat.magnitude:F2} (range del profilo {Profile.attackRange:F2})", this);
        }

        meleeHitbox.Configure(
            gameObject,
            Profile.damage,
            Profile.knockbackDistance,
            Profile.attackKind == AttackKind.MeleeArea
        );

        meleeAnimation.PlayAttack();
        return true;
    }

    protected event Action MeleeAttackFinished;

    private void HandleHitboxEnabled()
    {
        if (!meleeAttackActive || meleeHitbox == null) return;

        meleeHitbox.Activate();
    }

    private void HandleHitboxDisabled()
    {
        if (!meleeAttackActive) return;

        if (meleeHitbox != null)
            meleeHitbox.Deactivate();
    }

    private void HandleAttackEnded()
    {
        if (!meleeAttackActive) return;

        FinishMeleeAttack();
    }

    private void HandleAttackAborted()
    {
        if (!meleeAttackActive) return;

        FinishMeleeAttack();
    }

    private void FinishMeleeAttack()
    {
        meleeAttackActive = false;

        if (meleeHitbox != null)
            meleeHitbox.Deactivate();

        MeleeAttackFinished?.Invoke();
    }

    protected void StartJump(
        JumpKind kind,
        JumpDelayOption[] delays,
        float jumpHeight,
        float gravity,
        float sampleDistance,
        Action<bool> onCompleted)
    {
        IsJumping = true;

        StartCoroutine(JumpRoutine(
            kind,
            delays,
            jumpHeight,
            gravity,
            sampleDistance,
            success =>
            {
                IsJumping = false;
                onCompleted?.Invoke(success);
            }
        ));
    }

    private IEnumerator JumpRoutine(
        JumpKind kind,
        JumpDelayOption[] delays,
        float jumpHeight,
        float gravity,
        float sampleDistance,
        Action<bool> onCompleted)
    {
        bool success = false;
        bool agentDisabled = false;
        Vector3 target = default;

        try
        {
            yield return new WaitForSeconds(PickJumpDelay(delays));

            if (player == null || Agent == null || PlayerTarget == null)
                yield break;

            float duration = 2f * Mathf.Sqrt(
                2f * jumpHeight / Mathf.Max(0.01f, Mathf.Abs(gravity))
            );

            float nominalDistance = JumpTraveled(duration);

            if (!TryFindJumpTarget(kind, nominalDistance, sampleDistance, out target))
                yield break;

            Vector3 start = transform.position;
            ClaimedPoint = target;

            if (animator != null)
                animator.SetTrigger(JumpHash);

            Agent.enabled = false;
            agentDisabled = true;

            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float u = Mathf.Clamp01(t / duration);

                float progress = nominalDistance > 0.0001f
                    ? Mathf.Clamp01(JumpTraveled(t) / nominalDistance)
                    : u;

                Vector3 position = Vector3.Lerp(start, target, progress);
                position.y += 4f * jumpHeight * u * (1f - u);

                transform.position = position;
                yield return null;
            }

            transform.position = target;
            ClaimedPoint = target;
            success = true;
        }
        finally
        {
            // Eseguito sempre, anche se la coroutine viene interrotta: l'agente non deve restare spento
            // né fuori dal NavMesh, altrimenti il nemico resterebbe fermo per tutta la partita.
            if (agentDisabled && Agent != null)
            {
                Agent.enabled = true;

                if (Agent.isActiveAndEnabled)
                {
                    Vector3 landing = success ? target : transform.position;

                    if (!Agent.Warp(landing) &&
                        NavMesh.SamplePosition(transform.position, out NavMeshHit hit, AgentRecoverDistance, NavMesh.AllAreas))
                    {
                        Agent.Warp(hit.position);
                    }
                }
            }

            onCompleted?.Invoke(success);
        }
    }

    private float JumpTraveled(float time)
    {
        float baseSpeed = movementSpeed;
        float launchDuration = Mathf.Max(0.01f, Profile.jumpLaunchDuration);
        float launchTime = Mathf.Min(time, launchDuration);

        float launchPart = launchTime -
            launchTime * launchTime / (2f * launchDuration);

        float extra = Profile.jumpLaunchMultiplier -
                      Profile.jumpMoveMultiplier;

        return baseSpeed *
               (Profile.jumpMoveMultiplier * time + extra * launchPart);
    }

    private float PickJumpDelay(JumpDelayOption[] options)
    {
        if (options == null || options.Length == 0)
            return 0f;

        float total = 0f;

        foreach (JumpDelayOption option in options)
            total += Mathf.Max(0f, option.weight);

        if (total <= 0f)
            return 0f;

        float roll = Random.value * total;

        foreach (JumpDelayOption option in options)
        {
            float weight = Mathf.Max(0f, option.weight);

            if (roll <= weight)
                return Random.Range(option.delayRange.x, option.delayRange.y);

            roll -= weight;
        }

        return 0f;
    }

    private bool TryFindJumpTarget(
        JumpKind kind,
        float distance,
        float sampleDistance,
        out Vector3 target)
    {
        Vector3 toPlayer = PlayerTarget.position - transform.position;
        toPlayer.y = 0f;

        Vector3 forward = toPlayer.sqrMagnitude > 0.0001f
            ? toPlayer.normalized
            : transform.forward;

        Vector3 lateral = Vector3.Cross(Vector3.up, forward);

        if (kind == JumpKind.Back &&
            TrySampleJumpPoint(transform.position - forward * distance,
                sampleDistance, out target))
            return true;

        float side = Random.value < 0.5f ? 1f : -1f;

        for (int i = 0; i < 2; i++)
        {
            Vector3 candidate = transform.position + lateral * side * distance;

            if (TrySampleJumpPoint(candidate, sampleDistance, out target))
                return true;

            side = -side;
        }

        target = default;
        return false;
    }

    private bool TrySampleJumpPoint(
        Vector3 candidate,
        float sampleDistance,
        out Vector3 target)
    {
        if (NavMesh.SamplePosition(candidate, out NavMeshHit hit,
                sampleDistance, NavMesh.AllAreas) &&
            !NavMesh.Raycast(transform.position, hit.position,
                out _, NavMesh.AllAreas) &&
            !IsClaimedByOthers(hit.position))
        {
            target = hit.position;
            return true;
        }

        target = default;
        return false;
    }

    private bool IsClaimedByOthers(Vector3 point)
    {
        foreach (EnemyRobotController other in ActiveEnemies)
        {
            if (other == this) continue;

            if ((other.ClaimedPoint - point).sqrMagnitude <
                slotSpacing * slotSpacing)
                return true;
        }

        return false;
    }

    public void TakeDamage(
        float amount,
        Vector3 knockbackDirection,
        float knockbackDistance,
        GameObject source)
    {
        currentHitPoints -= amount;

        if (currentHitPoints <= 0f)
        {
            //gameObject.GetComponent<NavMeshAgent>().enabled = false;
            //gameObject.GetComponent<CapsuleCollider>().enabled = false;
            if (animator != null)
                animator.SetTrigger("Dead");
        }
    }

    protected virtual void OnDrawGizmosSelected()
    {
        RobotProfile profile = Profile != null
            ? Profile
            : robotsList != null ? robotsList.GetProfile(EnemyType) : null;

        if (profile == null) return;

        Gizmos.color = new Color(1f, 0.5f, 0f);
        Gizmos.DrawWireSphere(transform.position, profile.attackRange);
    }

    protected static JumpDelayOption[] DefaultJumpDelays()
    {
        return new[]
        {
            new JumpDelayOption
            {
                weight = 30f,
                delayRange = new Vector2(0f, 0.15f)
            },
            new JumpDelayOption
            {
                weight = 40f,
                delayRange = new Vector2(0.3f, 0.5f)
            },
            new JumpDelayOption
            {
                weight = 30f,
                delayRange = new Vector2(0.65f, 0.85f)
            }
        };
    }
}
