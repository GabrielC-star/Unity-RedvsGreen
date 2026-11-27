using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Tire une grenade. Le point d'impact est réactualisé au moment du tir (la grenade tombe exactement au point visé, " +
                 "4 s plus tard), puis enregistré auprès du chef d'état-major.")]
public class RedTurretShootAtPoint : Action
{
	public SharedTransform target;
	public SharedVector3 aimPoint;
	Turret m_Turret;

	public override void OnAwake() => m_Turret = GetComponent<Turret>();

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Turret);
		if (!manager || !target.Value) return TaskStatus.Failure;

		Vector3 point = manager.RefreshTurretAimPoint(target.Value, aimPoint.Value);
		float distance = Vector3.Distance(transform.position, point);
		if (distance <= manager.Tuning.TurretMinRadius || distance >= manager.Tuning.TurretMaxRadius) return TaskStatus.Failure;

		m_Turret.Shoot(point);
		manager.RegisterGrenadeShot(transform, point);
		return TaskStatus.Success;
	}

	public override void OnReset()
	{
		target = null;
		aimPoint = null;
	}
}
