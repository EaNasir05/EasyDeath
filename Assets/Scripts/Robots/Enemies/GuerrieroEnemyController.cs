public class GuerrieroEnemyController : EnemyRobotController
{
    protected override RobotType EnemyType => RobotType.Guerriero;

    protected override bool TryGetRequiredJump(out JumpKind jump)
    {
        switch (player.CurrentRobotType)
        {
            case RobotType.Fuciliere:
            case RobotType.Guerriero:
                jump = JumpKind.Side;
                return player.CurrentAttackState == AttackState.Windup;

            case RobotType.Picchiatore:
                jump = JumpKind.Back;
                return IsInsidePlayerAttackRange();

            default:
                jump = JumpKind.Side;
                return false;
        }
    }
}
