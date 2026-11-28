using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("MyTasks/Golem")]
[TaskDescription("Interrompre l'approche si l'onde est prete et qu'un ennemi est deja a portee, sans traverser les obstacles.")]
public class GolemCanShockwave : Conditional
{
    GolemMovement movement;
    public override void OnAwake() { movement = GetComponent<GolemMovement>(); }
    public override TaskStatus OnUpdate() => movement != null && movement.CanAttackHere()
        ? TaskStatus.Success : TaskStatus.Failure;
}
