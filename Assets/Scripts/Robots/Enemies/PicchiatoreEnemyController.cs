using UnityEngine;

public class PicchiatoreEnemyController : EnemyRobotController
{
    [Header("Detection")]
    [SerializeField] private float playerFacingTolerance = 45f;

    protected override RobotType EnemyType => RobotType.Picchiatore;

    protected override bool TryGetRequiredJump(out JumpKind jump)
    {
        jump = JumpKind.Side;
        AttackState playerAttackState = player.CurrentAttackState;

        switch (player.CurrentRobotType)
        {
            case RobotType.Fuciliere:
            case RobotType.Guerriero:
                return playerAttackState == AttackState.Windup;

            case RobotType.Picchiatore:
                if (playerAttackState != AttackState.Ready || !IsInsidePlayerAttackRange()) return false;

                Vector3 toEnemy = transform.position - player.transform.position;
                toEnemy.y = 0f;
                return Vector3.Angle(player.transform.forward, toEnemy) <= playerFacingTolerance;

            default:
                return false;
        }
    }
}
