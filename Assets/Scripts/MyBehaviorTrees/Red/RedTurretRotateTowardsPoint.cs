using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Oriente la tourelle vers le point d'impact choisi (vitesse de rotation du composant Turret) et réserve l'impact " +
                 "auprès du chef d'état-major pendant la rotation.")]
public class RedTurretRotateTowardsPoint : Action
{
	public SharedTransform target;
	public SharedVector3 aimPoint;

	Turret m_Turret;
	bool m_HasRotated;

	public override void OnAwake() => m_Turret = GetComponent<Turret>();

	public override void OnStart()
	{
		m_HasRotated = false;

		// Estimation de la durée de rotation (le calcul exact est interne à Turret)
		Vector3 dir = Vector3.ProjectOnPlane(aimPoint.Value - m_Turret.m_TurretHead.position, Vector3.up);
		Vector3 headForward = Vector3.ProjectOnPlane(m_Turret.m_TurretHead.forward, Vector3.up);
		float duration = Vector3.Angle(headForward, dir) / Mathf.Max(1f, m_Turret.m_RotationSpeed);

		RedTaskUtility.GetManager(m_Turret)?.ReserveGrenade(transform, aimPoint.Value, duration);
		m_Turret.RotateTowards(aimPoint.Value, () => m_HasRotated = true);
	}

	public override TaskStatus OnUpdate()
	{
		if (!target.Value) return TaskStatus.Failure;
		return m_HasRotated ? TaskStatus.Success : TaskStatus.Running;
	}

	public override void OnReset()
	{
		target = null;
		aimPoint = null;
	}
}
