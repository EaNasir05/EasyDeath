using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using NaughtyAttributes;
using Random = UnityEngine.Random;

public enum AttackState { Ready, Windup, Active, Recovery }

public interface IDamageable
{
    public void TakeDamage(float amount, Vector3 knockbackDirection, float knockbackDistance, GameObject source);
}

public class RobotPlayerController : MonoBehaviour
{
    [Header("Riferimenti")]
    [SerializeField] private InputHandler inputHandler;
    [SerializeField] private PlayerInput playerInput;
    [SerializeField] private Transform cameraPivot;
    private Camera aimCamera;
    [SerializeField] private Transform muzzle;

    [Header("Robot")]
    [SerializeField] private RobotType currentRobotType = RobotType.Picchiatore;
    [SerializeField] private List<RobotProfile> profiles;

    [Header("Movimento")]
    [SerializeField] private float speedScale = 1f;
    [SerializeField] private float gravity = -20f;
    [EnableIf("IsJumpType")]
    [SerializeField] private float jumpHeight = 1.2f;
    [SerializeField] private float rotationSpeed = 1080f;
    [EnableIf("currentRobotType", RobotType.Volante)]
    [SerializeField] private LayerMask groundMask = ~0;
    [EnableIf("currentRobotType", RobotType.Volante)]
    [SerializeField] private float flyVerticalSpeed = 4f;

    [Header("Visuale")]
    [SerializeField] private float lookSensitivityMouse = 0.12f;
    [SerializeField] private float lookSensitivityGamepad = 180f;
    [SerializeField] private float minPitch = -30f;
    [SerializeField] private float maxPitch = 60f;
    [EnableIf("currentRobotType", RobotType.Fuciliere)]
    [SerializeField, Range(0.1f, 1f)] private float aimLookSensitivityMultiplier = 0.6f;

    [Header("Combattimento")]
    [Tooltip("Layer di nemici e ambiente. Escludi il layer del giocatore.")]
    [SerializeField] private LayerMask hitMask = ~0;
    [SerializeField] private float attackOriginHeight = 1f;

    public RobotType CurrentRobotType => currentRobotType;
    public RobotProfile CurrentProfile => currentProfile;
    public AttackState CurrentAttackState => attackState;
    public bool IsAiming => isAiming;
    public float PlanarSpeed => planarVelocity.magnitude;
    public event Action<RobotType> RobotTypeChanged;
    public event Action<bool> AimChanged;

    private CharacterController controller;
    private RobotProfile currentProfile;
    private readonly Dictionary<RobotType, RobotProfile> profileLookup = new Dictionary<RobotType, RobotProfile>();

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
    private float currentFlyHeight;
    private float lastGroundY;

    private AttackState attackState = AttackState.Ready;
    private Coroutine attackRoutine;
    private readonly Collider[] overlapBuffer = new Collider[32];
    private readonly Dictionary<IDamageable, float> meleeTargets = new Dictionary<IDamageable, float>();
    private readonly Dictionary<IDamageable, float> lastRamTime = new Dictionary<IDamageable, float>();

    private bool IsRangedType() => RobotTypeGroups.IsRanged(currentRobotType);
    private bool IsJumpType() => RobotTypeGroups.CanJump(currentRobotType);

    private void Awake()
    {
        if (profiles == null || profiles.Count == 0) profiles = CreateDefaultProfiles();
        profileLookup.Clear();
        foreach (RobotProfile p in profiles) profileLookup[p.type] = p;
        currentProfile = GetProfile(currentRobotType);
        ResetFlyState();
        yaw = cameraPivot != null ? cameraPivot.eulerAngles.y : transform.eulerAngles.y;
    }

    private void Start()
    {
        controller = GetComponentInChildren<CharacterController>();
        if (aimCamera == null) aimCamera = Camera.main;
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

        if (playerInput != null) playerInput.onControlsChanged -= HandleControlsChanged;

        CancelAttack();
    }

    // ------------------------------------------------------------------
    // Cambio robot (da chiamare quando il PG perde un punto vita e prende il controllo del nemico)
    // ------------------------------------------------------------------

    public void SetRobotType(RobotType type)
    {
        CancelAttack();
        ChangeAiming(false);
        planarVelocity = Vector3.zero;
        verticalVelocity = Mathf.Min(verticalVelocity, 0f);
        lastRamTime.Clear();

        currentRobotType = type;
        currentProfile = GetProfile(type);
        ResetFlyState();
        RobotTypeChanged?.Invoke(type);
    }

    private RobotProfile GetProfile(RobotType type)
    {
        if (profileLookup.TryGetValue(type, out RobotProfile profile)) return profile;

        Debug.LogWarning($"[RobotPlayerController] Nessun profilo per {type}: nessuna meccanica implementata.", this);
        return new RobotProfile { type = type, moveSpeed = 1f, attackKind = AttackKind.None };
    }

    private void ResetFlyState()
    {
        currentFlyHeight = currentProfile.flyHeight;
        lastGroundY = transform.position.y;
    }

    // ------------------------------------------------------------------
    // Input
    // ------------------------------------------------------------------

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

    // Per chi non usa PlayerInput: puoi impostare lo schema da fuori.
    public void SetUsingGamepad(bool value) => usingGamepad = value;

    // ------------------------------------------------------------------
    // Update
    // ------------------------------------------------------------------

    private void Update()
    {
        HandleMovement();
        HandleRotation();
    }

    private void LateUpdate()
    {
        HandleLook();
    }

    private void HandleMovement()
    {
        // Gamepad: movimento libero. Mouse e tastiera: 8 direzioni.
        Vector2 input = usingGamepad ? moveInput : SnapToEightDirections(moveInput);

        // Il movimento è relativo alla camera.
        Vector3 direction = Quaternion.Euler(0f, yaw, 0f) * new Vector3(input.x, 0f, input.y);
        direction = Vector3.ClampMagnitude(direction, 1f);

        // Velocità orizzontale
        if (currentProfile.movementMode == MovementMode.Vehicle)
        {
            planarVelocity = UpdateVehicleVelocity(direction, currentProfile);
        }
        else
        {
            float speed = currentProfile.moveSpeed * speedScale * GetAttackMoveMultiplier();
            planarVelocity = direction * speed;
        }

        // Velocità verticale: volo oppure gravità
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
            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
            verticalVelocity += gravity * Time.deltaTime;
        }

        controller.Move((planarVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);

        // Se mi sono scontrato con qualcosa la velocità reale è minore di quella desiderata:
        // il carro non deve "accumulare" velocità contro un muro.
        if (currentProfile.movementMode == MovementMode.Vehicle)
        {
            Vector3 actual = controller.velocity;
            actual.y = 0f;
            if (actual.sqrMagnitude < planarVelocity.sqrMagnitude) planarVelocity = actual;
        }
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

    // Movimento a veicolo (carro): il robot ruota lentamente verso la direzione richiesta,
    // la velocità è un vettore con inerzia. La parte di velocità non allineata al muso (laterale)
    // si smorza lentamente: è questo che produce la derapata. Sterzando si perde anche un po' di velocità.
    private Vector3 UpdateVehicleVelocity(Vector3 inputDir, RobotProfile p)
    {
        float dt = Time.deltaTime;
        float maxSpeed = p.moveSpeed * speedScale;
        float minSpeed = p.vehicleMinSpeed * speedScale;
        bool hasInput = inputDir.sqrMagnitude > 0.01f;

        if (hasInput)
        {
            Vector3 forwardBefore = transform.forward;
            Quaternion target = Quaternion.LookRotation(inputDir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, p.vehicleTurnRate * dt);

            float turned = Vector3.Angle(forwardBefore, transform.forward);
            planarVelocity *= Mathf.Clamp01(1f - p.vehicleTurnSpeedLoss * turned);
        }

        Vector3 forward = transform.forward;
        float forwardSpeed = Vector3.Dot(planarVelocity, forward);
        Vector3 lateral = planarVelocity - forward * forwardSpeed;

        if (hasInput)
        {
            float targetSpeed = maxSpeed * Mathf.Clamp01(inputDir.magnitude);
            forwardSpeed = Mathf.MoveTowards(forwardSpeed, targetSpeed, p.vehicleAcceleration * dt);
            if (forwardSpeed >= 0f && forwardSpeed < minSpeed) forwardSpeed = minSpeed;
        }
        else
        {
            forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, p.vehicleDeceleration * dt);
        }

        lateral = Vector3.MoveTowards(lateral, Vector3.zero, p.vehicleLateralGrip * dt);

        return Vector3.ClampMagnitude(forward * forwardSpeed + lateral, maxSpeed);
    }

    // Volo: mantiene la quota currentFlyHeight sopra il terreno. Sopra un burrone (nessun terreno)
    // la quota è calcolata rispetto all'ultimo terreno incontrato.
    private float CalculateFlyVerticalVelocity()
    {
        Vector3 origin = transform.position + Vector3.up * (currentFlyHeight + 1f);

        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, currentFlyHeight + 30f, groundMask, QueryTriggerInteraction.Ignore))
            lastGroundY = hit.point.y;

        float targetY = lastGroundY + currentFlyHeight;
        return Mathf.Clamp((targetY - transform.position.y) * 5f, -flyVerticalSpeed, flyVerticalSpeed);
    }

    // Il robot non ruota in base al movimento: guarda sempre nella direzione orizzontale della camera.
    // Eccezione: il carro, che ruota da solo in UpdateVehicleVelocity (serve alla derapata).
    private void HandleRotation()
    {
        if (currentProfile.movementMode == MovementMode.Vehicle) return;

        Quaternion target = Quaternion.Euler(0f, yaw, 0f);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, rotationSpeed * Time.deltaTime);
    }

    private void HandleLook()
    {
        if (cameraPivot == null) return;

        float sensitivity = usingGamepad ? lookSensitivityGamepad * Time.deltaTime : lookSensitivityMouse;
        if (isAiming) sensitivity *= aimLookSensitivityMultiplier;
        yaw += lookInput.x * sensitivity;
        pitch = Mathf.Clamp(pitch - lookInput.y * sensitivity, minPitch, maxPitch);

        cameraPivot.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }

    // ------------------------------------------------------------------
    // Abilità
    // ------------------------------------------------------------------

    private void TryJump()
    {
        if (!currentProfile.canJump || !controller.isGrounded) return;
        verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
    }

    private void SetAiming(bool value)
    {
        ChangeAiming(value && currentProfile.canAim);
    }

    private void ChangeAiming(bool value)
    {
        if (isAiming == value) return;

        isAiming = value;
        AimChanged?.Invoke(value);
    }

    // ------------------------------------------------------------------
    // Attacco
    // ------------------------------------------------------------------

    private void TryAttack()
    {
        if (attackState != AttackState.Ready) return;

        // Il carro non ha un attacco attivo: danneggia investendo (vedi OnControllerColliderHit).
        if (currentProfile.attackKind == AttackKind.None || currentProfile.attackKind == AttackKind.Ram) return;

        attackRoutine = StartCoroutine(AttackRoutine(currentProfile));
    }

    private IEnumerator AttackRoutine(RobotProfile profile)
    {
        if (profile.windupTime > 0f)
        {
            attackState = AttackState.Windup;
            yield return new WaitForSeconds(profile.windupTime);
        }

        switch (profile.attackKind)
        {
            case AttackKind.MeleeSingle:
            case AttackKind.MeleeArea:
                PerformMelee(profile);
                break;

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
        yield return new WaitForSeconds(profile.recoveryTime);

        attackState = AttackState.Ready;
        attackRoutine = null;
    }

    private void CancelAttack()
    {
        if (attackRoutine != null) StopCoroutine(attackRoutine);
        attackRoutine = null;
        attackState = AttackState.Ready;
    }

    private void PerformMelee(RobotProfile profile)
    {
        Vector3 origin = transform.position + Vector3.up * attackOriginHeight;
        int count = Physics.OverlapSphereNonAlloc(origin, profile.attackRange, overlapBuffer, hitMask, QueryTriggerInteraction.Ignore);

        meleeTargets.Clear();
        for (int i = 0; i < count; i++)
        {
            Collider col = overlapBuffer[i];
            if (col.transform.IsChildOf(transform)) continue;

            IDamageable damageable = col.GetComponentInParent<IDamageable>();
            if (damageable == null) continue;

            Vector3 toTarget = col.bounds.ClosestPoint(origin) - origin;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.0001f &&
                Vector3.Angle(transform.forward, toTarget) > profile.attackAngle * 0.5f) continue;

            float distance = toTarget.magnitude;
            if (!meleeTargets.TryGetValue(damageable, out float best) || distance < best)
                meleeTargets[damageable] = distance;
        }

        if (meleeTargets.Count == 0) return;

        if (profile.attackKind == AttackKind.MeleeSingle)
        {
            // Attacco preciso: solo il bersaglio più vicino.
            IDamageable closest = null;
            float closestDistance = float.MaxValue;
            foreach (KeyValuePair<IDamageable, float> pair in meleeTargets)
            {
                if (pair.Value < closestDistance)
                {
                    closest = pair.Key;
                    closestDistance = pair.Value;
                }
            }
            closest?.TakeDamage(profile.damage, transform.forward, profile.knockbackDistance, gameObject);
        }
        else
        {
            // Attacco ad area: tutti i bersagli nel cono.
            foreach (IDamageable target in meleeTargets.Keys)
                target.TakeDamage(profile.damage, transform.forward, profile.knockbackDistance, gameObject);
        }
    }

    private Vector3 GetShotOrigin()
    {
        return muzzle != null
            ? muzzle.position
            : transform.position + Vector3.up * attackOriginHeight + transform.forward * 0.5f;
    }

    private Vector3 GetShotDirection(RobotProfile profile, Vector3 origin, float spreadAngle)
    {
        // Senza mira: i robot con faceCameraWhileAttacking (fuciliere, mitragliatore) sparano lungo la direzione
        // orizzontale della camera, senza aspettare che il corpo finisca di ruotare. Gli altri sparano davanti a sé.
        Vector3 direction = profile.faceCameraWhileAttacking
            ? Quaternion.Euler(0f, yaw, 0f) * Vector3.forward
            : transform.forward;

        // Con la mira attiva il colpo segue invece il centro dello schermo (anche in verticale).
        if (isAiming && aimCamera != null)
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

    // Colpo hitscan. spreadAngle = ampiezza del cono di dispersione (0 = preciso).
    private void PerformRanged(RobotProfile profile, float spreadAngle)
    {
        Vector3 origin = GetShotOrigin();
        Vector3 direction = GetShotDirection(profile, origin, spreadAngle);

        Vector3 end = origin + direction * profile.attackRange;
        if (Physics.Raycast(origin, direction, out RaycastHit hit, profile.attackRange, hitMask, QueryTriggerInteraction.Ignore))
        {
            end = hit.point;
            IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
            damageable?.TakeDamage(profile.damage, direction, profile.knockbackDistance, gameObject);
        }

        Debug.DrawLine(origin, end, Color.red, 0.15f);
    }

    // Proiettile fisico: parte dalla bocca di fuoco con la dispersione del profilo.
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

    // Carro: danno e spinta proporzionali alla velocità al momento dell'impatto.
    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        RobotProfile p = currentProfile;
        if (p == null || p.attackKind != AttackKind.Ram) return;
        if ((hitMask.value & (1 << hit.gameObject.layer)) == 0) return;

        // Solo urti frontali (non il terreno, non urti di striscio all'indietro).
        if (hit.normal.y > 0.5f) return;
        Vector3 velocityDir = planarVelocity.normalized;
        if (Vector3.Dot(hit.moveDirection, velocityDir) < 0.5f) return;

        float maxSpeed = Mathf.Max(0.01f, p.moveSpeed * speedScale);
        float ratio = Mathf.Clamp01(planarVelocity.magnitude / maxSpeed);
        if (ratio < p.ramMinSpeedRatio) return;

        IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
        if (damageable == null) return;

        if (lastRamTime.TryGetValue(damageable, out float last) && Time.time - last < p.ramHitInterval) return;

        if (lastRamTime.Count > 64) lastRamTime.Clear(); // evita di accumulare riferimenti a robot distrutti
        lastRamTime[damageable] = Time.time;

        damageable.TakeDamage(p.damage * ratio, velocityDir, p.knockbackDistance * ratio, gameObject);
    }

    // ------------------------------------------------------------------
    // Profili di default (valori del GDD)
    // ------------------------------------------------------------------

    private static List<RobotProfile> CreateDefaultProfiles()
    {
        return new List<RobotProfile>
        {
            new RobotProfile
            {
                type = RobotType.Picchiatore,
                maxHitPoints = 100f, moveSpeed = 1.5f, damage = 50f,
                canJump = true,
                attackKind = AttackKind.MeleeSingle,
                attackRange = 1.5f, attackAngle = 60f,
                windupTime = 0.1f, recoveryTime = 0.35f,
                windupMoveMultiplier = 0.5f
            },
            new RobotProfile
            {
                type = RobotType.Guerriero,
                maxHitPoints = 200f, moveSpeed = 1.25f, damage = 50f,
                canJump = true,
                attackKind = AttackKind.MeleeArea,
                attackRange = 2.25f, attackAngle = 140f,
                windupTime = 0.25f, recoveryTime = 1.0f,
                windupMoveMultiplier = 0.25f
            },
            new RobotProfile
            {
                type = RobotType.Fuciliere,
                maxHitPoints = 200f, moveSpeed = 0.75f, damage = 80f,
                canAim = true,
                attackKind = AttackKind.ChargedRanged,
                attackRange = 60f,
                windupTime = 1.0f, recoveryTime = 3.0f,
                windupMoveMultiplier = 0.5f,
                faceCameraWhileAttacking = true
            },
            new RobotProfile
            {
                // Raffica con alta dispersione, poi lungo cooldown. Mentre spara va a metà velocità.
                type = RobotType.Mitragliatore,
                maxHitPoints = 300f, moveSpeed = 1f, damage = 10f,
                attackKind = AttackKind.BurstRanged,
                attackRange = 40f,
                windupTime = 0f, recoveryTime = 3.0f,
                burstDuration = 1.5f, fireRate = 10f, spreadAngle = 12f,
                activeMoveMultiplier = 0.5f,
                projectileSpeed = 25f,
                faceCameraWhileAttacking = true
            },
            new RobotProfile
            {
                // Movimento a veicolo, attacco passivo per investimento.
                type = RobotType.Carro,
                maxHitPoints = 200f, moveSpeed = 2f, damage = 10f, knockbackDistance = 2f,
                attackKind = AttackKind.Ram,
                movementMode = MovementMode.Vehicle,
                vehicleMinSpeed = 0.25f, vehicleAcceleration = 1.0f, vehicleDeceleration = 1.0f,
                vehicleTurnRate = 120f, vehicleLateralGrip = 1.2f, vehicleTurnSpeedLoss = 0.002f,
                ramHitInterval = 0.6f, ramMinSpeedRatio = 0.15f
            },
            new RobotProfile
            {
                type = RobotType.Volante,
                maxHitPoints = 100f, moveSpeed = 1f, damage = 50f,
                canFly = true, flyHeight = 1.5f, flyMinHeight = 0.5f, flyMaxHeight = 4f, flyClimbSpeed = 2f,
                attackKind = AttackKind.MeleeSingle,
                attackRange = 2f, attackAngle = 80f,
                windupTime = 0.1f, recoveryTime = 0.35f,
                windupMoveMultiplier = 0.5f
            }
        };
    }

    private void OnDrawGizmosSelected()
    {
        RobotProfile p = currentProfile ?? (profiles != null ? profiles.Find(x => x.type == currentRobotType) : null);
        if (p == null) return;
        if (p.attackKind != AttackKind.MeleeSingle && p.attackKind != AttackKind.MeleeArea) return;

        Vector3 origin = transform.position + Vector3.up * attackOriginHeight;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(origin, p.attackRange);
        Gizmos.DrawRay(origin, Quaternion.Euler(0f, p.attackAngle * 0.5f, 0f) * transform.forward * p.attackRange);
        Gizmos.DrawRay(origin, Quaternion.Euler(0f, -p.attackAngle * 0.5f, 0f) * transform.forward * p.attackRange);
    }
}