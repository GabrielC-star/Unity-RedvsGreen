using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Tire une salve de deux missiles et la signale au chef d'état-major (dégâts attendus pour l'anti-overkill).")]
public class RedDroneShoot : Action
{
	public SharedTransform target;
	Drone m_Drone;

	public override void OnAwake() => m_Drone = GetComponent<Drone>();

	public override TaskStatus OnUpdate()
	{
		if (!m_Drone) return TaskStatus.Failure;

		m_Drone.Shoot();
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Drone);
		if (manager && target.Value) manager.RegisterDroneSalvo(transform, target.Value);
		return TaskStatus.Success;
	}

	public override void OnReset() => target = null;
}
