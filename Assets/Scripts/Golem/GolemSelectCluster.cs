using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("MyTasks/Golem")]
[TaskDescription("Choisir un groupe accessible selon sa taille, le temps de trajet et la stabilite de la destination.")]
public class GolemSelectCluster : Action
{
    GolemMovement movement;
    public override void OnAwake() { movement = GetComponent<GolemMovement>(); }
    public override TaskStatus OnUpdate() => movement != null ? movement.SelectArea() : TaskStatus.Failure;
}
