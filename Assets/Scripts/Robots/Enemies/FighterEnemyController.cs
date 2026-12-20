
using UnityEngine;

public class FighterEnemyController : EnemyRobotController
{
    private enum State { Start, Chase, Attack, Jump }

    [Header("Start")]
    [SerializeField] private float startDelay = 1f;

    [Header("Detection")]
    [SerializeField] private float playerFacingTolerance = 45f;

    [Header("Jump")]
    [SerializeField] private float jumpCooldown = 3f;
    [SerializeField] private float failedJumpRetryDelay = 0.5f;
    [SerializeField] private float jumpHeight = 1.2f;
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float jumpNavSampleDistance = 1f;
    [SerializeField] private JumpDelayOption[] sideJumpDelays;

    protected override RobotType EnemyType => RobotType.Fighter;

    private State state;
    private float stateStartTime;
    private float lastJumpTime = float.NegativeInfinity;

    protected override void Awake()
    {
        base.Awake();

        if (sideJumpDelays == null || sideJumpDelays.Length == 0)
            sideJumpDelays = DefaultJumpDelays();
    }

    protected override void OnEnable()
    {
        base.OnEnable();

        state = State.Start;
        stateStartTime = Time.time;

        MeleeAttackFinished += HandleMeleeAttackFinished;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        MeleeAttackFinished -= HandleMeleeAttackFinished;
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

            case State.Chase:
                UpdateChase();
                break;

            case State.Attack:
                if (!IsMeleeAttackActive)
                    RecoverFromAttack();
                break;

            case State.Jump:
                if (!IsJumping)
                    state = State.Chase;
                break;
        }
    }

    private void RecoverFromAttack()
    {
        state = State.Chase;
    }

    private void UpdateStart()
    {
        if (Time.time - stateStartTime >= startDelay)
            state = State.Chase;
    }

    private void UpdateChase()
    {
        if (TryGetRequiredJump(out JumpKind jump) &&
            Time.time - lastJumpTime >= jumpCooldown)
        {
            EnterJump(jump);
            return;
        }

        if (IsPlayerInEnemyAttackRange())
        {
            StopMoving();

            if (CanStartMeleeAttack)
                EnterAttack();

            return;
        }

        MoveToFreePoint();
    }

    private bool TryGetRequiredJump(out JumpKind jump)
    {
        jump = JumpKind.Side;

        AttackState playerAttackState = player.CurrentAttackState;

        switch (player.CurrentRobotType)
        {
            case RobotType.Sniper:
            case RobotType.Warrior:
                return playerAttackState == AttackState.Windup;

            case RobotType.Fighter:
                if (playerAttackState != AttackState.Ready ||
                    !IsInsidePlayerAttackRange())
                    return false;

                Vector3 toEnemy = transform.position - PlayerTarget.position;
                toEnemy.y = 0f;

                return Vector3.Angle(
                    PlayerTarget.forward,
                    toEnemy
                ) <= playerFacingTolerance;

            default:
                return false;
        }
    }

    private void EnterAttack()
    {
        if (!BeginMeleeAttack())
            return;

        state = State.Attack;
    }

    private void HandleMeleeAttackFinished()
    {
        if (state != State.Attack) return;

        state = State.Chase;
    }

    private void EnterJump(JumpKind kind)
    {
        state = State.Jump;
        StopMoving();

        StartJump(
            kind,
            sideJumpDelays,
            jumpHeight,
            gravity,
            jumpNavSampleDistance,
            HandleJumpFinished
        );
    }

    private void HandleJumpFinished(bool success)
    {
        if (success)
            lastJumpTime = Time.time;
        else
            lastJumpTime = Time.time - jumpCooldown + failedJumpRetryDelay;

        state = State.Chase;
    }
}
