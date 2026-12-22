using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Random = UnityEngine.Random;

public enum AttackState { Ready, Windup, Active, Recovery }

public interface IDamageable
{
    public void TakeDamage(float amount, Vector3 knockbackDirection, float knockbackDistance, GameObject source);
}

public class RobotPlayerController : MonoBehaviour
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

    public RobotType CurrentRobotType => currentRobotType;
    public RobotProfile CurrentProfile => currentProfile;
    public AttackState CurrentAttackState => attackState;
    public bool IsAiming => isAiming;
    public float PlanarSpeed => planarVelocity.magnitude;
    public event Action<RobotType> RobotTypeChanged;
    public event Action<bool> AimChanged;
    public event Action OnPlayerDeath;
    public event Action<Transform> OnPlayerRespawn;

    private CharacterController controller;
    private RobotProfile currentProfile;
    private Transform robotTransform;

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

    private void Awake()
    {
        profiles = robotsList.robots;
        currentProfile = robotsList.GetProfile(currentRobotType);
        ResetFlyState();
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

        if (meleeAnimation != null)
        {
            meleeAnimation.HitboxEnabled += HandleMeleeHitboxEnabled;
            meleeAnimation.HitboxDisabled += HandleMeleeHitboxDisabled;
            meleeAnimation.AttackEnded += HandleMeleeAttackEnded;
            meleeAnimation.Aborted += HandleMeleeAborted;
        }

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

        if (meleeAnimation != null)
        {
            meleeAnimation.HitboxEnabled -= HandleMeleeHitboxEnabled;
            meleeAnimation.HitboxDisabled -= HandleMeleeHitboxDisabled;
            meleeAnimation.AttackEnded -= HandleMeleeAttackEnded;
            meleeAnimation.Aborted -= HandleMeleeAborted;
        }

        if (playerInput != null) playerInput.onControlsChanged -= HandleControlsChanged;

        CancelAttack();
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
    private void HandleAttackInput() => TryAttack();
    private void HandleAimInput(bool aiming) => SetAiming(aiming);
    private void HandleCrouchInput(bool pressed) => crouchHeld = pressed;

    private void HandleJumpInput(bool pressed)
    {
        jumpHeld = pressed;
        if (pressed) TryJump();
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
        //Vector2 input = usingGamepad ? moveInput : SnapToEightDirections(moveInput);
        Vector2 input = moveInput;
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
            float altitudeInput = (jumpHeld ? 1f : 0f) - (crouchHeld ? 1f : 0f);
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

        float sensitivity = usingGamepad
            ? lookSensitivityGamepad * Time.deltaTime
            : lookSensitivityMouse;

        if (isAiming)
            sensitivity *= aimLookSensitivityMultiplier;

        yaw += lookInput.x * sensitivity;
        pitch = Mathf.Clamp(pitch - lookInput.y * sensitivity, minPitch, maxPitch);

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
}