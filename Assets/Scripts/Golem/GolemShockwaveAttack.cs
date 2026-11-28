using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("MyTasks/Golem")]
[TaskDescription("Preparer une onde de choc et toucher les ennemis presents autour du golem.")]
public class GolemShockwaveAttack : Action
{
    GolemMovement movement;
    public override void OnAwake() { movement = GetComponent<GolemMovement>(); }
    public override TaskStatus OnUpdate() => movement != null ? movement.PrepareAndStrike() : TaskStatus.Failure;
    public override void OnEnd() { if (movement != null) movement.CancelPreparation(); }
}
