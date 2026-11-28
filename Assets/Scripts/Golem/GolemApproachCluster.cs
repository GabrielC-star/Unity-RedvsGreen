using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("MyTasks/Golem")]
[TaskDescription("Approcher les regroupements en actualisant leur position.")]
public class GolemApproachCluster : Action
{
    GolemMovement movement;
    public override void OnAwake() { movement = GetComponent<GolemMovement>(); }
    public override TaskStatus OnUpdate() => movement != null ? movement.ApproachArea() : TaskStatus.Failure;
    public override void OnEnd() { if (movement != null) movement.Stop(); }
}
