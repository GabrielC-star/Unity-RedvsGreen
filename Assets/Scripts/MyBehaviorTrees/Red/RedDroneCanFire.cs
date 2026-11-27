using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Vrai si le drone peut tirer utilement : aligné sur le point d'interception (angle d'arrivée de 5°), à portée, " +
                 "ligne de tir dégagée, et cible pas déjà condamnée par les projectiles en vol (anti-gaspillage).")]
public class RedDroneCanFire : Conditional
{
	public SharedTransform target;
	IArmyElement m_Element;

	public override void OnAwake() => m_Element = RedTaskUtility.GetArmyElement(transform);

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager || !target.Value) return TaskStatus.Failure;

		Vector3 aim = manager.GetDroneAimPoint(transform, target.Value);
		Vector3 toAim = Vector3.ProjectOnPlane(aim - transform.position, Vector3.up);
		Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);

		if (toAim.magnitude > manager.MaxFireRange(target.Value)) return TaskStatus.Failure;
		if (Vector3.Angle(forward, toAim) > manager.Tuning.DroneArrivalAngle) return TaskStatus.Failure;
		if (manager.IsDoomed(target.Value)) { manager.Count("shot_skipped_doomed"); return TaskStatus.Failure; }
		if (!manager.HasLineOfFire(transform, target.Value, aim)) { manager.Count("shot_blocked"); return TaskStatus.Failure; }

		return TaskStatus.Success;
	}

	public override void OnReset() => target = null;
}
