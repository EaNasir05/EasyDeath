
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
    private float movementSpeed;

    protected NavMeshAgent Agent { get; private set; }
    protected RobotProfile Profile { get; private set; }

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
        if (Agent == null || !Agent.enabled || !Agent.isOnNavMesh)
            return;

        Agent.isStopped = false;

        Vector3 target = PlayerTarget.position;
        target.y = transform.position.y;

        bool destinationSet = Agent.SetDestination(target);
    }
    
    /*protected void MoveToFreePoint()
    {
        if (player == null || Profile == null || Agent == null) return;
        if (!Agent.isActiveAndEnabled || !Agent.isOnNavMesh) return;
        if (Time.time < nextRepathTime) return;

        nextRepathTime = Time.time + repathInterval;

        Vector3 center = PlayerTarget.position;
        float radius = Profile.attackRange * approachRadiusFactor;

        Vector3 best = default;
        float bestDistance = float.MaxValue;
        bool foundPoint = false;

        for (int pass = 0; pass < 2 && !foundPoint; pass++)
        {
            bestDistance = float.MaxValue;

            for (int i = 0; i < slotSamples; i++)
            {
                float angle = i * Mathf.PI * 2f / Mathf.Max(1, slotSamples);

                Vector3 candidate = center +
                    new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;

                if (!NavMesh.SamplePosition(
                        candidate,
                        out NavMeshHit hit,
                        navSampleDistance,
                        NavMesh.AllAreas))
                    continue;

                if (pass == 0 && IsClaimedByOthers(hit.position))
                    continue;

                if (NavMesh.Raycast(
                        transform.position,
                        hit.position,
                        out _,
                        NavMesh.AllAreas))
                    continue;

                float distance = (hit.position - transform.position).sqrMagnitude;

                if (distance < bestDistance)
                {
                    best = hit.position;
                    bestDistance = distance;
                    foundPoint = true;
                }
            }
        }

        if (!foundPoint)
        {
            StopMoving();
            return;
        }

        ClaimedPoint = best;
        Agent.isStopped = false;

        Agent.SetDestination(best);
    }*/


    protected void StopMoving()
    {
        if (Agent != null && Agent.isActiveAndEnabled && Agent.isOnNavMesh)
            Agent.isStopped = true;

        ClaimedPoint = transform.position;
    }

    protected bool BeginMeleeAttack()
    {
        if (meleeHitbox == null || meleeAnimation == null || meleeAttackActive)
            return false;

        meleeAttackActive = true;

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
        StartCoroutine(JumpRoutine(
            kind,
            delays,
            jumpHeight,
            gravity,
            sampleDistance,
            onCompleted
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
        yield return new WaitForSeconds(PickJumpDelay(delays));

        if (player == null || Agent == null)
        {
            onCompleted?.Invoke(false);
            yield break;
        }

        float duration = 2f * Mathf.Sqrt(
            2f * jumpHeight / Mathf.Max(0.01f, Mathf.Abs(gravity))
        );

        float nominalDistance = JumpTraveled(duration);

        if (!TryFindJumpTarget(kind, nominalDistance, sampleDistance, out Vector3 target))
        {
            onCompleted?.Invoke(false);
            yield break;
        }

        Vector3 start = transform.position;
        ClaimedPoint = target;

        if (animator != null)
        {
            animator.SetTrigger(JumpHash);
            //animator.ResetTrigger(JumpHash);
        }

        Agent.enabled = false;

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

        Agent.enabled = true;

        if (Agent.isOnNavMesh)
            Agent.Warp(target);

        ClaimedPoint = target;
        onCompleted?.Invoke(true);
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
            animator.SetTrigger("Dead");
        }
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
