using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using Random = UnityEngine.Random;

public enum AttackState { Ready, Windup, Active, Recovery }

public interface IDamageable
{
    public void TakeDamage(float amount, Vector3 knockbackDirection, float knockbackDistance, GameObject source);
}

public class RobotPlayerController : MonoBehaviour, IDamageable
{
    [Header("References")]
    [SerializeField] private InputHandler inputHandler;
    [SerializeField] private PlayerInput playerInput;
    [SerializeField] private Transform cameraPivot;
    private Camera aimCamera;
    [SerializeField] private Transform muzzle;
    [SerializeField] private MeleeHitbox meleeHitbox;
    [SerializeField] private MeleeAttackAnimation meleeAnimation;
    [SerializeField] private Animator animator;
    [Tooltip("Linea del colpo mostrata durante la carica dell'attacco ranged. Se vuoto viene cercata tra i figli o creata.")]
    [SerializeField] private ShotLineVfx shotLine;
    private readonly int SpeedHash = Animator.StringToHash("Speed");

    [Header("Robot")]
    [SerializeField] private RobotType currentRobotType = RobotType.Fighter;
    [SerializeField] private RobotsList robotsList;
    private List<RobotProfile> profiles;

    [Header("Movement")]
    [SerializeField] private float speedScale = 1f;
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float jumpHeight = 1.2f;
    [SerializeField] private float rotationSpeed = 1080f;
    [SerializeField] private LayerMask groundMask = ~0;
    [SerializeField] private float flyVerticalSpeed = 4f;

    [Header("Camera")]
    [SerializeField] private float lookSensitivityMouse = 0.12f;
    [SerializeField] private float lookSensitivityGamepad = 180f;
    [SerializeField] private float minPitch = -30f;
    [SerializeField] private float maxPitch = 60f;
    [SerializeField, Range(0.1f, 1f)] private float aimLookSensitivityMultiplier = 0.6f;

    [Header("Combat")]
    [SerializeField] private LayerMask hitMask = ~0;
    [SerializeField] private float attackOriginHeight = 1f;

    [Header("Lives")]
    [SerializeField] private int maxLives = 3;

    [Header("Possession")]
    [Tooltip("Camera Cinemachine che segue il PG: durante il cambio di PG si sposta verso il nuovo cameraPivot.")]
    [SerializeField] private CinemachineCamera cinemachineCamera;
    [SerializeField] private float cameraTransitionDuration = 1f;
    [SerializeField] private string playerLayerName = "Player";
    [SerializeField] private string playerTag = "Player";
    [SerializeField] private string enemyLayerName = "Enemy";
    [SerializeField] private string enemyTag = "Enemy";
    [Tooltip("Padre dei robot rilasciati dal PG. Vuoto = radice della scena.")]
    [SerializeField] private Transform enemiesRoot;

    public RobotType CurrentRobotType => currentRobotType;
    public RobotProfile CurrentProfile => currentProfile;
    public AttackState CurrentAttackState => attackState;
    public bool IsAiming => isAiming;
    public float PlanarSpeed => planarVelocity.magnitude;
    public int CurrentLives => currentLives;
    public int MaxLives => maxLives;
    public float CurrentHitPoints => currentHitPoints;
    public float MaxHitPoints => maxHitPoints;
    public bool IsTransitioning => isTransitioning;
    public event Action<RobotType> RobotTypeChanged;
    public event Action<bool> AimChanged;
    public event Action<int, int> LivesChanged;
    public event Action<float, float> HitPointsChanged;
    public event Action OnPlayerDeath;
    public event Action<Transform> OnPlayerRespawn;

    private CharacterController controller;
    private RobotProfile currentProfile;
    private Transform robotTransform;
    private EnemyRobotController currentRobot;

    private Vector2 moveInput;
    private Vector2 lookInput;
    private Vector3 planarVelocity;
    private float verticalVelocity;
    private float yaw;
    private float pitch;
    private bool usingGamepad;
    private bool isAiming;
    private bool jumpHeld;
    private bool crouchHeld;
    private bool isJumping;
    private Vector3 lastMoveDirection;
    private Vector3 launchVelocity;
    private float launchTimer;
    private float currentFlyHeight;
    private float lastGroundY;

    private AttackState attackState = AttackState.Ready;
    private Coroutine attackRoutine;
    private bool chargingShot;

    private int currentLives;
    private float maxHitPoints;
    private float currentHitPoints;
    private bool inputBlocked;
    private bool isTransitioning;
    private bool isGameOver;
    private Transform cameraTransitionTarget;
    private int playerLayer = -1;
    private int enemyLayer = -1;

    private void Awake()
    {
        profiles = robotsList.robots;
        currentProfile = robotsList.GetProfile(currentRobotType);
        ResetFlyState();
        CacheLayers();
        currentRobot = GetComponentInChildren<EnemyRobotController>(true);
        if (meleeHitbox == null) meleeHitbox = GetComponentInChildren<MeleeHitbox>();
        if (meleeAnimation == null) meleeAnimation = GetComponentInChildren<MeleeAttackAnimation>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (shotLine == null) shotLine = GetComponentInChildren<ShotLineVfx>(true);
        if (shotLine == null) shotLine = ShotLineVfx.CreateDefault(transform);
        yaw = cameraPivot != null ? cameraPivot.eulerAngles.y : transform.eulerAngles.y;
        if (cameraPivot != null)
        {
            pitch = cameraPivot.localEulerAngles.x;
            if (pitch > 180f) pitch -= 360f;
        }
    }

    private void Start()
    {
        controller = GetComponentInChildren<CharacterController>();

        if (controller != null)
            robotTransform = controller.transform;

        if (aimCamera == null)
            aimCamera = Camera.main;

        InitializePlayerStats();
    }

    private void OnEnable()
    {
        if (inputHandler != null)
        {
            inputHandler.OnMoveInput += HandleMoveInput;
            inputHandler.OnLookInput += HandleLookInput;
            inputHandler.OnAttackInput += HandleAttackInput;
            inputHandler.OnAimInput += HandleAimInput;
            inputHandler.OnJumpInput += HandleJumpInput;
            inputHandler.OnCrouchInput += HandleCrouchInput;
        }

        SubscribeMeleeEvents();

        if (playerInput != null)
        {
            playerInput.onControlsChanged += HandleControlsChanged;
            HandleControlsChanged(playerInput);
        }
    }

    private void OnDisable()
    {
        if (inputHandler != null)
        {
            inputHandler.OnMoveInput -= HandleMoveInput;
            inputHandler.OnLookInput -= HandleLookInput;
            inputHandler.OnAttackInput -= HandleAttackInput;
            inputHandler.OnAimInput -= HandleAimInput;
            inputHandler.OnJumpInput -= HandleJumpInput;
            inputHandler.OnCrouchInput -= HandleCrouchInput;
        }

        UnsubscribeMeleeEvents();

        if (playerInput != null) playerInput.onControlsChanged -= HandleControlsChanged;

        CancelAttack();
    }

    private void SubscribeMeleeEvents()
    {
        if (meleeAnimation == null) return;

        UnsubscribeMeleeEvents();

        meleeAnimation.HitboxEnabled += HandleMeleeHitboxEnabled;
        meleeAnimation.HitboxDisabled += HandleMeleeHitboxDisabled;
        meleeAnimation.AttackEnded += HandleMeleeAttackEnded;
        meleeAnimation.Aborted += HandleMeleeAborted;
    }

    private void UnsubscribeMeleeEvents()
    {
        if (meleeAnimation == null) return;

        meleeAnimation.HitboxEnabled -= HandleMeleeHitboxEnabled;
        meleeAnimation.HitboxDisabled -= HandleMeleeHitboxDisabled;
        meleeAnimation.AttackEnded -= HandleMeleeAttackEnded;
        meleeAnimation.Aborted -= HandleMeleeAborted;
    }

    #region Change Robot

    public void SetRobotType(RobotType type)
    {
        CancelAttack();
        ChangeAiming(false);
        planarVelocity = Vector3.zero;
        verticalVelocity = Mathf.Min(verticalVelocity, 0f);
        isJumping = false;
        launchTimer = 0f;

        currentRobotType = type;
        currentProfile = robotsList.GetProfile(type);
        ResetFlyState();
        RobotTypeChanged?.Invoke(type);
    }

    private Transform BodyTransform => robotTransform != null ? robotTransform : transform;

    private void ResetFlyState()
    {
        currentFlyHeight = currentProfile.flyHeight;
        lastGroundY = BodyTransform.position.y;
    }

    #endregion
    #region Input

    private void HandleMoveInput(Vector2 value) => moveInput = value;
    private void HandleLookInput(Vector2 value) => lookInput = value;

    private void HandleAttackInput()
    {
        if (inputBlocked) return;
        TryAttack();
    }

    private void HandleAimInput(bool aiming)
    {
        if (inputBlocked) aiming = false;
        SetAiming(aiming);
    }

    private void HandleCrouchInput(bool pressed) => crouchHeld = pressed;

    private void HandleJumpInput(bool pressed)
    {
        jumpHeld = pressed;
        if (pressed && !inputBlocked) TryJump();
    }

    private void HandleControlsChanged(PlayerInput input)
    {
        usingGamepad = input.currentControlScheme != null && input.currentControlScheme.Contains("Gamepad");
    }

    public void SetUsingGamepad(bool value) => usingGamepad = value;

    #endregion
    #region Movement

    private void Update()
    {
        HandleMovement();
        HandleRotation();
        UpdateMeleeRecovery();
    }

    // Attacchi in mischia: come per i nemici, il recovery si misura dalla fine dell'attacco (EndAttack).
    // Con attackRoutine attivo il recovery è quello a coroutine dei robot a distanza.
    private void UpdateMeleeRecovery()
    {
        if (attackState != AttackState.Recovery || attackRoutine != null) return;

        if (meleeAnimation == null || meleeAnimation.CanAttack(currentProfile.recoveryTime))
            attackState = AttackState.Ready;
    }

    private void LateUpdate()
    {
        HandleLook();
        UpdateChargeLine();
    }

    private void HandleMovement()
    {
        // Con i comandi bloccati il PG non riceve input, ma continua a subire la gravità.
        Vector2 input = inputBlocked ? Vector2.zero : moveInput;
        animator.SetFloat(SpeedHash, Math.Abs(input.x) + Math.Abs(input.y));

        Vector3 direction = Quaternion.Euler(0f, yaw, 0f) * new Vector3(input.x, 0f, input.y);
        direction = Vector3.ClampMagnitude(direction, 1f);
        lastMoveDirection = direction;

        float speed = currentProfile.moveSpeed * speedScale * GetAttackMoveMultiplier();
        if (isJumping)
        {
            Vector3 airVelocity = direction * speed * currentProfile.jumpMoveMultiplier;
            launchTimer = Mathf.Max(0f, launchTimer - Time.deltaTime);
            float launchBlend = launchTimer / Mathf.Max(0.01f, currentProfile.jumpLaunchDuration);
            planarVelocity = Vector3.Lerp(airVelocity, launchVelocity, launchBlend);
        }
        else
        {
            planarVelocity = direction * speed;
        }

        if (currentProfile.canFly)
        {
            float altitudeInput = inputBlocked ? 0f : (jumpHeld ? 1f : 0f) - (crouchHeld ? 1f : 0f);
            currentFlyHeight = Mathf.Clamp(
                currentFlyHeight + altitudeInput * currentProfile.flyClimbSpeed * Time.deltaTime,
                currentProfile.flyMinHeight,
                currentProfile.flyMaxHeight);

            verticalVelocity = CalculateFlyVerticalVelocity();
        }
        else
        {
            if (controller.isGrounded && verticalVelocity < 0f)
            {
                verticalVelocity = -2f;
                if (isJumping)
                {
                    isJumping = false;
                    animator.ResetTrigger("Jump");
                }
                launchTimer = 0f;
            }
            verticalVelocity += gravity * Time.deltaTime;
        }

        controller.Move((planarVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);
    }

    private float GetAttackMoveMultiplier()
    {
        switch (attackState)
        {
            case AttackState.Windup: return currentProfile.windupMoveMultiplier;
            case AttackState.Active: return currentProfile.activeMoveMultiplier;
            default: return 1f;
        }
    }

    private static Vector2 SnapToEightDirections(Vector2 input)
    {
        if (input.sqrMagnitude < 0.04f) return Vector2.zero;

        float angle = Mathf.Atan2(input.x, input.y) * Mathf.Rad2Deg;
        angle = Mathf.Round(angle / 45f) * 45f;
        float rad = angle * Mathf.Deg2Rad;
        return new Vector2(Mathf.Sin(rad), Mathf.Cos(rad));
    }

    private float CalculateFlyVerticalVelocity()
    {
        Vector3 bodyPosition = BodyTransform.position;
        Vector3 origin = bodyPosition + Vector3.up * (currentFlyHeight + 1f);

        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, currentFlyHeight + 30f, groundMask, QueryTriggerInteraction.Ignore))
            lastGroundY = hit.point.y;

        float targetY = lastGroundY + currentFlyHeight;
        return Mathf.Clamp((targetY - bodyPosition.y) * 5f, -flyVerticalSpeed, flyVerticalSpeed);
    }

    private void HandleRotation()
    {
        if (robotTransform == null) return;

        Quaternion target = Quaternion.Euler(0f, yaw, 0f);

        robotTransform.rotation = Quaternion.RotateTowards(
            robotTransform.rotation,
            target,
            rotationSpeed * Time.deltaTime
        );
    }

    private void HandleLook()
    {
        if (cameraPivot == null) return;

        Vector2 look = inputBlocked ? Vector2.zero : lookInput;

        float sensitivity = usingGamepad
            ? lookSensitivityGamepad * Time.deltaTime
            : lookSensitivityMouse;

        if (isAiming)
            sensitivity *= aimLookSensitivityMultiplier;

        yaw += look.x * sensitivity;
        pitch = Mathf.Clamp(pitch - look.y * sensitivity, minPitch, maxPitch);

        cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    #endregion
    #region Abilities

    private void TryJump()
    {
        if (!currentProfile.canJump || !controller.isGrounded) return;
        verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        isJumping = true;
        animator.SetTrigger("Jump");

        if (lastMoveDirection.sqrMagnitude > 0.01f)
        {
            launchVelocity = lastMoveDirection.normalized * currentProfile.moveSpeed * speedScale * currentProfile.jumpLaunchMultiplier;
            launchTimer = currentProfile.jumpLaunchDuration;
        }
        else
        {
            launchTimer = 0f;
        }
    }

    private void SetAiming(bool value)
    {
        ChangeAiming(value && currentProfile.canAim);
    }

    private void ChangeAiming(bool value)
    {
        if (isAiming == value) return;

        //SFX di inizio/fine mira
        isAiming = value;
        AimChanged?.Invoke(value);
    }

    #endregion
    #region Attack

    private void TryAttack()
    {
        if (attackState != AttackState.Ready) return;
        if (currentProfile.attackKind == AttackKind.None) return;

        if (currentProfile.attackKind == AttackKind.MeleeSingle || currentProfile.attackKind == AttackKind.MeleeArea)
        {
            StartMeleeAttack(currentProfile);
            return;
        }
        attackRoutine = StartCoroutine(AttackRoutine(currentProfile));
    }

    private IEnumerator AttackRoutine(RobotProfile profile)
    {
        if (profile.windupTime > 0f)
        {
            if (currentProfile.type == RobotType.Sniper)
            {
                animator.SetInteger("AttackState", 1);
            }
            attackState = AttackState.Windup;

            // Durante la carica la linea del colpo viene aggiornata ogni frame (UpdateChargeLine).
            chargingShot = profile.attackKind == AttackKind.ChargedRanged;
            yield return new WaitForSeconds(profile.windupTime);
            chargingShot = false;
        }

        switch (profile.attackKind)
        {
            case AttackKind.ChargedRanged:
                PerformRanged(profile, 0f);
                break;

            case AttackKind.BurstRanged:
                attackState = AttackState.Active;
                float interval = 1f / Mathf.Max(0.01f, profile.fireRate);
                float elapsed = 0f;
                while (elapsed < profile.burstDuration)
                {
                    FireProjectile(profile);
                    yield return new WaitForSeconds(interval);
                    elapsed += interval;
                }
                break;
        }

        attackState = AttackState.Recovery;
        attackRoutine = StartCoroutine(RecoveryRoutine(profile.recoveryTime));
    }

    private void CancelAttack()
    {
        if (attackRoutine != null) StopCoroutine(attackRoutine);
        attackRoutine = null;
        attackState = AttackState.Ready;

        chargingShot = false;
        if (shotLine != null) shotLine.Hide();

        if (meleeAnimation != null) meleeAnimation.Cancel();
        if (meleeHitbox != null) meleeHitbox.Deactivate();
    }

    private void StartMeleeAttack(RobotProfile profile)
    {
        if (meleeHitbox == null || meleeAnimation == null)
        {
            Debug.LogWarning("[RobotPlayerController] Mancano MeleeHitbox o MeleeAttackAnimation: attacco in mischia non eseguibile.", this);
            return;
        }

        if (!meleeAnimation.CanAttack(profile.recoveryTime)) return;

        attackState = AttackState.Windup;
        meleeHitbox.Configure(gameObject, profile.damage, profile.knockbackDistance, profile.attackKind == AttackKind.MeleeArea);
        meleeAnimation.PlayAttack();
    }

    private void HandleMeleeHitboxEnabled()
    {
        if (attackState != AttackState.Windup) return;

        attackState = AttackState.Active;
        meleeHitbox.Activate();
    }

    private void HandleMeleeHitboxDisabled()
    {
        if (attackState != AttackState.Active) return;

        meleeHitbox.Deactivate();
    }

    private void HandleMeleeAttackEnded()
    {
        if (attackState != AttackState.Active) return;

        attackState = AttackState.Recovery;
    }

    private void HandleMeleeAborted()
    {
        if (meleeHitbox != null) meleeHitbox.Deactivate();

        attackState = AttackState.Recovery;
    }

    private IEnumerator RecoveryRoutine(float duration)
    {
        yield return new WaitForSeconds(duration);

        attackState = AttackState.Ready;
        attackRoutine = null;
    }

    private Vector3 GetShotOrigin()
    {
        return muzzle != null ? muzzle.position : BodyTransform.position + Vector3.up * attackOriginHeight + BodyTransform.forward * 0.5f;
    }

    private Vector3 GetShotDirection(RobotProfile profile, Vector3 origin, float spreadAngle)
    {
        Vector3 direction = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

        if (aimCamera != null)
        {
            Ray cameraRay = aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            Vector3 aimPoint = Physics.Raycast(cameraRay, out RaycastHit cameraHit, profile.attackRange, hitMask, QueryTriggerInteraction.Ignore)
                ? cameraHit.point
                : cameraRay.GetPoint(profile.attackRange);
            direction = (aimPoint - origin).normalized;
        }

        if (spreadAngle > 0f)
        {
            Vector2 offset = Random.insideUnitCircle * Mathf.Tan(spreadAngle * 0.5f * Mathf.Deg2Rad);
            direction = (Quaternion.LookRotation(direction) * new Vector3(offset.x, offset.y, 1f)).normalized;
        }

        return direction;
    }

    // Punto in cui terminerebbe il raycast dell'attacco ranged: si ferma sul primo layer colpito da hitMask.
    private void GetShotLine(RobotProfile profile, out Vector3 origin, out Vector3 end)
    {
        origin = GetShotOrigin();
        Vector3 direction = GetShotDirection(profile, origin, 0f);

        end = origin + direction * profile.attackRange;
        if (Physics.Raycast(origin, direction, out RaycastHit hit, profile.attackRange, hitMask, QueryTriggerInteraction.Ignore))
            end = hit.point;
    }

    // In LateUpdate, dopo l'aggiornamento della visuale, così la linea segue la mira del frame corrente.
    private void UpdateChargeLine()
    {
        if (!chargingShot || shotLine == null) return;

        GetShotLine(currentProfile, out Vector3 origin, out Vector3 end);
        shotLine.Show(origin, end);
    }

    private IEnumerator UpdateAttackAnimation()
    {
        animator.SetInteger("AttackState", 2);
        yield return new WaitForSeconds(0.15f);
        animator.SetInteger("AttackState", 0);
    }

    private void PerformRanged(RobotProfile profile, float spreadAngle)
    {
        if (currentProfile.type == RobotType.Sniper)
        {
            StartCoroutine(UpdateAttackAnimation());
        }

        Vector3 origin = GetShotOrigin();
        Vector3 direction = GetShotDirection(profile, origin, spreadAngle);

        Vector3 end = origin + direction * profile.attackRange;
        if (Physics.Raycast(origin, direction, out RaycastHit hit, profile.attackRange, hitMask, QueryTriggerInteraction.Ignore))
        {
            end = hit.point;
            IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
            damageable?.TakeDamage(profile.damage, direction, profile.knockbackDistance, gameObject);
        }

        if (shotLine != null) shotLine.Fire(origin, end);

        Debug.DrawLine(origin, end, Color.red, 0.15f);
    }

    private void FireProjectile(RobotProfile profile)
    {
        Vector3 origin = GetShotOrigin();
        Vector3 direction = GetShotDirection(profile, origin, profile.spreadAngle);
        Quaternion rotation = Quaternion.LookRotation(direction);

        GameObject instance = profile.projectilePrefab != null
            ? Instantiate(profile.projectilePrefab, origin, rotation)
            : CreateDefaultProjectile(origin, rotation);

        if (!instance.TryGetComponent(out Projectile projectile)) projectile = instance.AddComponent<Projectile>();

        float lifetime = profile.attackRange / Mathf.Max(0.01f, profile.projectileSpeed);
        projectile.Launch(direction, profile.projectileSpeed, profile.damage, profile.knockbackDistance, lifetime, gameObject);
    }

    private static GameObject CreateDefaultProjectile(Vector3 position, Quaternion rotation)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.transform.SetPositionAndRotation(position, rotation);
        sphere.transform.localScale = Vector3.one * 0.15f;
        return sphere;
    }

    #endregion
    #region Hit points and lives

    private void InitializePlayerStats()
    {
        currentLives = maxLives;
        LivesChanged?.Invoke(currentLives, maxLives);

        if (currentRobot != null)
            ApplyRobotParameters(currentRobot.PlayerParameters);

        RestoreHitPoints();
    }

    // Punti ferita del PG = punti ferita del profilo del robot x moltiplicatore del robot.
    private void RestoreHitPoints()
    {
        float multiplier = currentRobot != null ? currentRobot.PlayerParameters.hitPointsMultiplier : 1f;

        maxHitPoints = currentProfile.maxHitPoints * multiplier;
        currentHitPoints = maxHitPoints;
        HitPointsChanged?.Invoke(currentHitPoints, maxHitPoints);
    }

    private void ApplyRobotParameters(PlayerRobotParameters parameters)
    {
        speedScale = parameters.speedScale;
        jumpHeight = parameters.jumpHeight;
        flyVerticalSpeed = parameters.flyVerticalSpeed;
        attackOriginHeight = parameters.attackOriginHeight;
        aimLookSensitivityMultiplier = parameters.aimLookSensitivityMultiplier;
    }

    // Il danno al PG arriva qui tramite l'EnemyRobotController del robot controllato.
    // source è il GameObject di chi ha colpito: il suo robot diventerà il nuovo PG.
    public void TakeDamage(float amount, Vector3 knockbackDirection, float knockbackDistance, GameObject source)
    {
        if (isTransitioning || isGameOver) return;

        currentHitPoints = Mathf.Max(0f, currentHitPoints - amount);
        HitPointsChanged?.Invoke(currentHitPoints, maxHitPoints);

        if (currentHitPoints > 0f) return;

        LoseLife(source);
    }

    private void LoseLife(GameObject killer)
    {
        isTransitioning = true;
        inputBlocked = true;

        currentLives = Mathf.Max(0, currentLives - 1);
        LivesChanged?.Invoke(currentLives, maxLives);
        Debug.Log($"[Player] Vita persa. Vite rimaste: {currentLives}/{maxLives}");

        // Va scelto prima di OnPlayerDeath: da quel momento i nemici si fermano e escono dall'elenco degli attivi.
        EnemyRobotController next = currentLives > 0 ? ResolveNextRobot(killer) : null;

        CancelAttack();
        ChangeAiming(false);

        OnPlayerDeath?.Invoke();

        if (currentLives <= 0)
        {
            isGameOver = true;
            Debug.Log("[Player] GAME OVER");
            return;
        }

        if (next == null || currentRobot == null)
        {
            // Nessun robot a cui passare il controllo: si resta nel robot attuale con i punti ferita ripristinati.
            Debug.LogWarning("[Player] Nessun nemico disponibile per il cambio di PG.", this);
            RestoreHitPoints();
            isTransitioning = false;
            inputBlocked = false;
            OnPlayerRespawn?.Invoke(BodyTransform);
            return;
        }

        StartCoroutine(PossessRoutine(next));
    }

    private EnemyRobotController ResolveNextRobot(GameObject killer)
    {
        EnemyRobotController attacker = killer != null ? killer.GetComponentInParent<EnemyRobotController>() : null;

        if (attacker != null && attacker != currentRobot && !attacker.IsDead && !attacker.IsPlayerControlled)
            return attacker;

        return EnemyRobotController.FindNearest(BodyTransform.position, currentRobot);
    }

    #endregion
    #region Possession

    private IEnumerator PossessRoutine(EnemyRobotController next)
    {
        // Un frame di attesa: il danno è stato inflitto dentro un callback fisico, non conviene cambiare gerarchia lì.
        yield return null;

        Vector3 cameraStartPosition = cameraPivot != null ? cameraPivot.position : BodyTransform.position;
        Quaternion cameraStartRotation = cameraPivot != null ? cameraPivot.rotation : BodyTransform.rotation;

        EnemyRobotController previous = currentRobot;

        ReleaseRobot(previous);
        TakeControlOf(next);

        yield return CameraTransition(cameraStartPosition, cameraStartRotation, cameraPivot);

        isTransitioning = false;
        inputBlocked = false;

        // Solo ora i nemici ricevono il nuovo bersaglio e riprendono a funzionare.
        OnPlayerRespawn?.Invoke(robotTransform);
    }

    // Il vecchio PG torna un nemico: layer, tag, hitbox e componenti da nemico. I suoi punti ferita non sono cambiati.
    private void ReleaseRobot(EnemyRobotController robot)
    {
        UnsubscribeMeleeEvents();

        SetLayerAndTag(robot.gameObject, enemyLayer, enemyTag);
        robot.transform.SetParent(enemiesRoot, true);

        if (robot.Hitbox != null)
            robot.Hitbox.SetTargetLayers(LayerMaskOf(playerLayer));

        robot.BecomeEnemy();
    }

    // Il nuovo PG: layer, tag, figlio di PLAYER, riferimenti, tipo di robot e statistiche.
    private void TakeControlOf(EnemyRobotController robot)
    {
        robot.BecomePlayerRobot();

        SetLayerAndTag(robot.gameObject, playerLayer, playerTag);
        robot.transform.SetParent(transform, true);

        if (robot.Hitbox != null)
            robot.Hitbox.SetTargetLayers(LayerMaskOf(enemyLayer));

        currentRobot = robot;
        robotTransform = robot.transform;
        controller = robot.CharacterController;
        cameraPivot = robot.CameraPivot;
        muzzle = robot.Muzzle;
        meleeHitbox = robot.Hitbox;
        meleeAnimation = robot.MeleeAnim;
        animator = robot.RobotAnimator;
        shotLine = robot.ShotLine;
        SubscribeMeleeEvents();

        jumpHeld = false;
        crouchHeld = false;

        ApplyRobotParameters(robot.PlayerParameters);
        SetRobotType(robot.Kind);
        RestoreHitPoints();

        yaw = robotTransform.eulerAngles.y;
        if (cameraPivot != null)
        {
            pitch = cameraPivot.localEulerAngles.x;
            if (pitch > 180f) pitch -= 360f;
        }
    }

    private IEnumerator CameraTransition(Vector3 fromPosition, Quaternion fromRotation, Transform toPivot)
    {
        float duration = Mathf.Max(0f, cameraTransitionDuration);

        if (cinemachineCamera == null || toPivot == null)
        {
            if (duration > 0f) yield return new WaitForSeconds(duration);
            yield break;
        }

        if (cameraTransitionTarget == null)
        {
            cameraTransitionTarget = new GameObject("CameraTransitionTarget").transform;
            cameraTransitionTarget.SetParent(transform, false);
        }

        cameraTransitionTarget.SetPositionAndRotation(fromPosition, fromRotation);
        SetCameraTrackingTarget(cameraTransitionTarget);

        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = Mathf.SmoothStep(0f, 1f, t / duration);

            cameraTransitionTarget.SetPositionAndRotation(
                Vector3.Lerp(fromPosition, toPivot.position, k),
                Quaternion.Slerp(fromRotation, toPivot.rotation, k));

            yield return null;
        }

        SetCameraTrackingTarget(toPivot);
    }

    private void SetCameraTrackingTarget(Transform target)
    {
        CameraTarget cameraTarget = cinemachineCamera.Target;
        cameraTarget.TrackingTarget = target;
        cinemachineCamera.Target = cameraTarget;
    }

    private void CacheLayers()
    {
        playerLayer = LayerMask.NameToLayer(playerLayerName);
        enemyLayer = LayerMask.NameToLayer(enemyLayerName);

        if (playerLayer < 0 || enemyLayer < 0)
            Debug.LogWarning($"[RobotPlayerController] Layer '{playerLayerName}' o '{enemyLayerName}' non trovato: il cambio di PG non cambierà i layer.", this);
    }

    private static LayerMask LayerMaskOf(int layer)
    {
        return layer >= 0 ? 1 << layer : 0;
    }

    private void SetLayerAndTag(GameObject robot, int layer, string tag)
    {
        if (layer >= 0) robot.layer = layer;

        try
        {
            robot.tag = tag;
        }
        catch (UnityException)
        {
            Debug.LogWarning($"[RobotPlayerController] Il tag '{tag}' non esiste nel progetto.", this);
        }
    }

    #endregion
}