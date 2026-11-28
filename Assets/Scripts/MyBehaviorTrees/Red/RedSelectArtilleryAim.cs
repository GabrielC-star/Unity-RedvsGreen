using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Demande au chef d'état-major un point d'impact, pas seulement un ennemi : ouverture sur une paire de tourelles, " +
                 "puis tourelle inaccessible aux drones, autres tourelles à portée, et drones verts en dernier recours.")]
public class RedSelectArtilleryAim : Action
{
	public SharedTransform target;
	public SharedVector3 aimPoint;
	IArmyElement m_Element;

	public override void OnAwake() => m_Element = RedTaskUtility.GetArmyElement(transform);

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Running;

		if (!manager.GetTurretFireSolution(transform, out Transform t, out Vector3 point)) return TaskStatus.Failure;
		target.Value = t;
		aimPoint.Value = point;
		return TaskStatus.Success;
	}

	public override void OnReset()
	{
		target = null;
		aimPoint = null;
	}
}
