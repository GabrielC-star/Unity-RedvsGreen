using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Fait tourner le mortier vers le point choisi en réservant l'impact, recalcule le meilleur point juste avant le " +
                 "lancement, corrige la rotation si ce point a beaucoup changé, vérifie que le tir est encore utile, puis tire " +
                 "et démarre le rechargement.")]
public class RedArtilleryFire : Action
{
	public SharedTransform target;
	public SharedVector3 aimPoint;

	IArmyElement m_Element;
	Turret m_Turret;
	bool m_HasRotated;
	int m_Corrections;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		m_Turret = GetComponent<Turret>();
	}

	public override void OnStart()
	{
		m_Corrections = 0;
		RotateTowards(aimPoint.Value);
	}

	void RotateTowards(Vector3 point)
	{
		m_HasRotated = false;

		// Estimation de la durée de rotation (le calcul exact est interne à Turret), pour la réservation
		Vector3 dir = Vector3.ProjectOnPlane(point - m_Turret.m_TurretHead.position, Vector3.up);
		Vector3 headForward = Vector3.ProjectOnPlane(m_Turret.m_TurretHead.forward, Vector3.up);
		float duration = Vector3.Angle(headForward, dir) / Mathf.Max(1f, m_Turret.m_RotationSpeed);

		RedTaskUtility.GetManager(m_Element)?.ReserveGrenade(transform, point, duration);
		m_Turret.RotateTowards(point, () => m_HasRotated = true);
	}

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Failure;
		if (!m_HasRotated) return TaskStatus.Running;

		// Juste avant le lancement : le meilleur point a pu changer (cible morte, drone déplacé, grenades arrivées)
		if (!manager.GetTurretFireSolution(transform, out Transform bestTarget, out Vector3 bestPoint))
		{
			manager.CancelGrenadeReservation(transform);
			return TaskStatus.Failure;
		}
		bool pointMoved = Vector3.Distance(bestPoint, aimPoint.Value) > manager.Tuning.AimCorrectionThreshold;
		target.Value = bestTarget;
		aimPoint.Value = bestPoint;

		if (pointMoved && m_Corrections < manager.Tuning.MaxAimCorrections)
		{
			m_Corrections++;
			manager.Count("aim_corrected");
			RotateTowards(bestPoint);
			return TaskStatus.Running;
		}

		if (!manager.IsGrenadeShotStillUseful(transform, bestTarget, bestPoint))
		{
			manager.Count("grenade_cancelled");
			manager.CancelGrenadeReservation(transform);
			return TaskStatus.Failure;
		}

		// La grenade tombe exactement sur le point passé au moment du tir
		m_Turret.Shoot(bestPoint);
		manager.RegisterGrenadeShot(transform, bestPoint);
		manager.StartReload(transform, isDrone: false);
		return TaskStatus.Success;
	}

	public override void OnReset()
	{
		target = null;
		aimPoint = null;
	}
}
