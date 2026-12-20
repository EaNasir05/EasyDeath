
using UnityEngine;

public class WarriorEnemyController : EnemyRobotController
{
    private enum State { Start, Chase, Attack, SideJump, BackJump }

    [Header("Start")]
    [SerializeField] private float startDelay = 1f;

    [Header("Jump")]
    [SerializeField] private float jumpCooldown = 3f;
    [SerializeField] private float failedJumpRetryDelay = 0.5f;
    [SerializeField] private float jumpHeight = 1.2f;
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float jumpNavSampleDistance = 1f;

    [SerializeField] private JumpDelayOption[] sideJumpDelays;
    [SerializeField] private JumpDelayOption[] backJumpDelays;

    protected override RobotType EnemyType => RobotType.Warrior;

    private State state;
    private float stateStartTime;
    private float lastJumpTime = float.NegativeInfinity;
    private JumpKind currentJumpKind;

    protected override void Awake()
    {
        base.Awake();

        if (sideJumpDelays == null || sideJumpDelays.Length == 0)
            sideJumpDelays = DefaultJumpDelays();

        if (backJumpDelays == null || backJumpDelays.Length == 0)
            backJumpDelays = DefaultJumpDelays();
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

            case State.SideJump:
            case State.BackJump:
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

    /*private void UpdateChase()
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
    }*/

    private void UpdateChase()
    {
        bool inRange = IsPlayerInEnemyAttackRange();

        if (TryGetRequiredJump(out JumpKind jump) &&
            Time.time - lastJumpTime >= jumpCooldown)
        {
            EnterJump(jump);
            return;
        }

        if (inRange)
        {
            StopMoving();

            if (CanStartMeleeAttack)
            {
                bool started = BeginMeleeAttack();

                if (started)
                    state = State.Attack;
            }

            return;
        }

        MoveToFreePoint();
    }

    private bool TryGetRequiredJump(out JumpKind jump)
    {
        switch (player.CurrentRobotType)
        {
            case RobotType.Sniper:
            case RobotType.Warrior:
                jump = JumpKind.Side;
                return player.CurrentAttackState == AttackState.Windup;

            case RobotType.Fighter:
                jump = JumpKind.Back;
                return IsInsidePlayerAttackRange();

            default:
                jump = JumpKind.Side;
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
        currentJumpKind = kind;

        state = kind == JumpKind.Back
            ? State.BackJump
            : State.SideJump;

        StopMoving();

        JumpDelayOption[] delays = kind == JumpKind.Back
            ? backJumpDelays
            : sideJumpDelays;

        StartJump(
            kind,
            delays,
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
