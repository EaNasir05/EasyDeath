using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;
using Random = UnityEngine.Random;

// Parametri che il PG riceve da questo robot quando se ne impossessa.
[Serializable]
public class PlayerRobotParameters
{
    [Tooltip("Punti ferita del PG = punti ferita del profilo del robot x questo valore.")]
    public float hitPointsMultiplier = 2f;
    public float speedScale = 1f;
    public float jumpHeight = 1.2f;
    public float flyVerticalSpeed = 4f;
    public float attackOriginHeight = 1f;
    [Range(0.1f, 1f)] public float aimLookSensitivityMultiplier = 0.6f;
}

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
    [SerializeField] protected Animator animator;
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int JumpHash = Animator.StringToHash("Jump");
    private static readonly int DeadHash = Animator.StringToHash("Dead");

    [Header("Player Possession")]
    [Tooltip("Riferimenti e parametri che il PG riceve quando prende il controllo di questo robot.")]
    [SerializeField] private Transform cameraPivot;
    [SerializeField] protected Transform muzzle;
    [SerializeField] protected ShotLineVfx shotLine;
    [SerializeField] private PlayerRobotParameters playerParameters = new PlayerRobotParameters();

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

    [Header("Attack")]
    [Tooltip("Attesa casuale, in secondi tra X e Y, prima di avviare ogni attacco (prima del windup).")]
    [SerializeField] private Vector2 attackDelayRange = new Vector2(0.2f, 0.6f);

    [Header("Dodge delays (by robot controlled by the player)")]
    [Tooltip("Attesa prima della schivata contro un fighter: peso e intervallo in secondi.")]
    [FormerlySerializedAs("backJumpDelays")]
    [SerializeField] private JumpDelayOption[] delaysVsFighter;
    [Tooltip("Attesa prima della schivata contro un warrior: peso e intervallo in secondi.")]
    [FormerlySerializedAs("sideJumpDelays")]
    [SerializeField] private JumpDelayOption[] delaysVsWarrior;
    [Tooltip("Attesa prima della schivata contro uno sniper: peso e intervallo in secondi.")]
    [FormerlySerializedAs("sideJumpDelays")]
    [SerializeField] private JumpDelayOption[] delaysVsSniper;

    private bool attackDelayRunning;
    private float attackDelayEndTime;

    private const float AgentRecoverDistance = 3f;

    protected NavMeshAgent Agent { get; private set; }
    protected RobotProfile Profile { get; private set; }

    protected bool IsMeleeAttackActive => meleeAttackActive;
    protected bool CanStartMeleeAttack =>
        meleeAnimation != null && Profile != null && meleeAnimation.CanAttack(Profile.recoveryTime);
    protected bool IsJumping { get; private set; }

    public Vector3 ClaimedPoint { get; private set; }
    public float CurrentHitPoints => currentHitPoints;
    public bool IsDead => isDead;
    public bool IsPlayerControlled => isPlayerControlled;

    // Dati che il PG legge quando se ne impossessa.
    public RobotType Kind => EnemyType;
    public Transform CameraPivot => cameraPivot;
    public Transform Muzzle => muzzle;
    public MeleeHitbox Hitbox => meleeHitbox;
    public MeleeAttackAnimation MeleeAnim => meleeAnimation;
    public Animator RobotAnimator => animator;
    public CharacterController CharacterController => characterController;
    public PlayerRobotParameters PlayerParameters => playerParameters;

    public ShotLineVfx ShotLine
    {
        get
        {
            if (shotLine == null) shotLine = GetComponentInChildren<ShotLineVfx>(true);
            if (shotLine == null) shotLine = ShotLineVfx.CreateDefault(transform);
            return shotLine;
        }
    }

    protected abstract RobotType EnemyType { get; }

    private static readonly List<EnemyRobotController> ActiveEnemies = new();

    private CharacterController characterController;
    private CapsuleCollider capsule;

    private float currentHitPoints;
    private float nextRepathTime = float.NegativeInfinity;
    private bool meleeAttackActive;
    private bool isDead;
    private bool isPlayerControlled;
    private bool pausedByPlayerDeath;

    protected virtual void Awake()
    {
        Agent = GetComponent<NavMeshAgent>();
        Agent.updateRotation = false;

        characterController = GetComponent<CharacterController>();
        capsule = GetComponent<CapsuleCollider>();

        if (delaysVsFighter == null || delaysVsFighter.Length == 0)
            delaysVsFighter = DefaultJumpDelays(0f, 0.15f);

        if (delaysVsWarrior == null || delaysVsWarrior.Length == 0)
            delaysVsWarrior = DefaultJumpDelays(0.1f, 0.5f);

        if (delaysVsSniper == null || delaysVsSniper.Length == 0)
            delaysVsSniper = DefaultJumpDelays(0.2f, 0.6f);

        if (player == null)
            player = FindFirstObjectByType<RobotPlayerController>();

        if (player != null)
        {
            CharacterController playerController = player.transform.GetComponentInChildren<CharacterController>();
            if (playerController != null)
                PlayerTarget = playerController.transform;

            // Il robot che è figlio del PLAYER è il PG: il danno che riceve va al player.
            isPlayerControlled = transform.IsChildOf(player.transform);

            player.OnPlayerDeath += HandlePlayerDeath;
            player.OnPlayerRespawn += HandlePlayerRespawn;
        }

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

    protected virtual void OnDestroy()
    {
        if (player == null) return;

        player.OnPlayerDeath -= HandlePlayerDeath;
        player.OnPlayerRespawn -= HandlePlayerRespawn;
    }

    protected virtual void OnEnable()
    {
        if (!ActiveEnemies.Contains(this))
            ActiveEnemies.Add(this);
        ResetAttackDelay();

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

        // Ferma i salti in corso: il finally della coroutine riporta l'agente sul NavMesh.
        StopAllCoroutines();
        StopMoving();

        if (meleeAnimation != null)
        {
            meleeAnimation.HitboxEnabled -= HandleHitboxEnabled;
            meleeAnimation.HitboxDisabled -= HandleHitboxDisabled;
            meleeAnimation.AttackEnded -= HandleAttackEnded;
            meleeAnimation.Aborted -= HandleAttackAborted;

            meleeAnimation.Cancel();
        }

        if (meleeHitbox != null)
            meleeHitbox.Deactivate();

        meleeAttackActive = false;
        IsJumping = false;
        ResetAttackDelay();

        if (animator != null)
            animator.SetFloat(SpeedHash, 0f);
    }

    protected virtual void Update()
    {
        if (player != null && PlayerTarget != null)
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
        if (player == null || PlayerTarget == null) return;

        Vector3 direction = PlayerTarget.position - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude < 0.0001f) return;

        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            Quaternion.LookRotation(direction),
            rotationSpeed * Time.deltaTime
        );
    }

    protected bool TickAttackDelay()
    {
        if (!attackDelayRunning)
        {
            attackDelayRunning = true;

            float min = Mathf.Max(0f, Mathf.Min(attackDelayRange.x, attackDelayRange.y));
            float max = Mathf.Max(0f, Mathf.Max(attackDelayRange.x, attackDelayRange.y));
            attackDelayEndTime = Time.time + Random.Range(min, max);
        }

        return Time.time >= attackDelayEndTime;
    }

    protected void ResetAttackDelay()
    {
        attackDelayRunning = false;
    }

    protected JumpDelayOption[] GetJumpDelays(RobotType opponent)
    {
        switch (opponent)
        {
            case RobotType.Fighter: return delaysVsFighter;
            case RobotType.Sniper: return delaysVsSniper;
            default: return delaysVsWarrior;
        }
    }

    protected bool IsPlayerInEnemyAttackRange()
    {
        if (player == null || PlayerTarget == null || Profile == null) return false;

        Vector3 direction = PlayerTarget.position - transform.position;
        direction.y = 0f;

        return direction.sqrMagnitude <= Profile.attackRange * Profile.attackRange;
    }

    protected void MoveToFreePoint()
    {
        ResetAttackDelay();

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

    // Si allontana dal PG: sceglie, davanti a sé e ai lati, il punto sul NavMesh più lontano dal PG.
    // Restituisce false se non esiste nessun punto che aumenti la distanza (angolo, muro, burrone).
    protected bool MoveAwayFromPlayer(float stepDistance)
    {
        if (player == null || PlayerTarget == null) return false;
        if (!EnsureAgentOnNavMesh()) return false;
        if (Time.time < nextRepathTime) return true;

        nextRepathTime = Time.time + repathInterval;

        Vector3 playerPosition = PlayerTarget.position;

        Vector3 away = transform.position - playerPosition;
        away.y = 0f;
        Vector3 baseDirection = away.sqrMagnitude > 0.0001f ? away.normalized : transform.forward;

        float currentSqrDistance = (transform.position - playerPosition).sqrMagnitude;
        float bestSqrDistance = currentSqrDistance;
        Vector3 best = default;
        bool found = false;

        for (int i = -3; i <= 3; i++)
        {
            Vector3 candidate = transform.position + Quaternion.Euler(0f, i * 30f, 0f) * baseDirection * stepDistance;

            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, navSampleDistance, NavMesh.AllAreas)) continue;
            if (IsClaimedByOthers(hit.position)) continue;

            float sqrDistance = (hit.position - playerPosition).sqrMagnitude;
            if (sqrDistance <= bestSqrDistance) continue;

            best = hit.position;
            bestSqrDistance = sqrDistance;
            found = true;
        }

        if (!found)
        {
            StopMoving();
            return false;
        }

        ClaimedPoint = best;
        Agent.isStopped = false;
        Agent.SetDestination(best);
        return true;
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
        ResetAttackDelay();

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
        ResetAttackDelay();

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

    // Robot vivo più vicino alla posizione data, tra quelli attivi.
    public static EnemyRobotController FindNearest(Vector3 position, EnemyRobotController exclude = null)
    {
        EnemyRobotController best = null;
        float bestSqrDistance = float.MaxValue;

        foreach (EnemyRobotController enemy in ActiveEnemies)
        {
            if (enemy == exclude || enemy.isDead || enemy.isPlayerControlled) continue;

            float sqrDistance = (enemy.transform.position - position).sqrMagnitude;
            if (sqrDistance >= bestSqrDistance) continue;

            best = enemy;
            bestSqrDistance = sqrDistance;
        }

        return best;
    }

    #region Damage and death

    public void TakeDamage(
        float amount,
        Vector3 knockbackDirection,
        float knockbackDistance,
        GameObject source)
    {
        // Se questo robot è il PG, il danno non lo subisce il robot ma il player.
        if (isPlayerControlled)
        {
            if (player != null)
                player.TakeDamage(amount, knockbackDirection, knockbackDistance, source);

            return;
        }

        if (isDead) return;

        currentHitPoints -= amount;

        if (currentHitPoints <= 0f)
            Die();
    }

    private void Die()
    {
        isDead = true;
        currentHitPoints = 0f;

        // Disabilitare il componente ferma Update (quindi IA e attacchi) e, tramite OnDisable,
        // coroutine, animazione d'attacco e hitbox.
        enabled = false;
        StopMoving();

        if (capsule != null) capsule.enabled = false;
        if (Agent != null) Agent.enabled = false;

        if (animator != null)
            animator.SetTrigger(DeadHash);
    }

    #endregion
    #region Player possession

    // Il PG prende il controllo di questo robot: l'IA si ferma e il robot usa il CharacterController.
    public void BecomePlayerRobot()
    {
        isPlayerControlled = true;
        pausedByPlayerDeath = false;
        PlayerTarget = null;

        enabled = false;

        if (Agent != null) Agent.enabled = false;
        if (capsule != null) capsule.enabled = false;
        if (characterController != null) characterController.enabled = true;
    }

    // Il PG lascia questo robot, che torna a essere un nemico con i punti ferita che aveva prima.
    // L'IA riparte quando il player rinasce (OnPlayerRespawn), non subito.
    public void BecomeEnemy()
    {
        isPlayerControlled = false;
        pausedByPlayerDeath = true;
        PlayerTarget = null;

        if (characterController != null) characterController.enabled = false;
        if (capsule != null) capsule.enabled = true;

        if (Agent != null)
        {
            Agent.enabled = true;
            EnsureAgentOnNavMesh();
        }

        ClaimedPoint = transform.position;
    }

    private void HandlePlayerDeath()
    {
        PlayerTarget = null;

        if (isDead || isPlayerControlled) return;

        pausedByPlayerDeath = true;
        enabled = false;
    }

    private void HandlePlayerRespawn(Transform newTarget)
    {
        if (isPlayerControlled) return;

        PlayerTarget = newTarget;

        if (!pausedByPlayerDeath || isDead) return;

        pausedByPlayerDeath = false;
        enabled = true;
    }

    #endregion

    protected virtual void OnDrawGizmosSelected()
    {
        RobotProfile profile = Profile != null
            ? Profile
            : robotsList != null ? robotsList.GetProfile(EnemyType) : null;

        if (profile == null) return;

        Gizmos.color = new Color(1f, 0.5f, 0f);
        Gizmos.DrawWireSphere(transform.position, profile.attackRange);
    }

    protected static JumpDelayOption[] DefaultJumpDelays(float min, float max)
    {
        float step = (max - min) / 3f;

        return new[]
        {
            new JumpDelayOption { weight = 30f, delayRange = new Vector2(min, min + step) },
            new JumpDelayOption { weight = 40f, delayRange = new Vector2(min + step, min + 2f * step) },
            new JumpDelayOption { weight = 30f, delayRange = new Vector2(min + 2f * step, max) }
        };
    }
}