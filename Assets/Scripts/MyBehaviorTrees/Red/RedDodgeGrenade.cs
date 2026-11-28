using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Réaction ponctuelle à une grenade : fuit vers un point du NavMesh hors de toutes les zones d'impact, replanifie " +
                 "si une nouvelle grenade arrive, et garde la visée sur sa cible. Le rechargement n'est pas remis à zéro " +
                 "(il est suivi par le chef d'état-major). Succès dès que le danger est passé.")]
public class RedDodgeGrenade : Action
{
	public SharedTransform target;

	IArmyElement m_Element;
	RedDroneMotor m_Motor;
	float m_NextReplanTime;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		m_Motor = new RedDroneMotor(transform);
	}

	public override void OnStart()
	{
		m_NextReplanTime = 0f;
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (manager) m_Motor.Configure(manager.Tuning);
	}

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Failure;
		if (!manager.IsInGrenadeDanger(transform)) return TaskStatus.Success;

		if (Time.time >= m_NextReplanTime)
		{
			m_NextReplanTime = Time.time + manager.Tuning.EvadeReplanPeriod;
			if (!manager.ComputeGrenadeEscapePoint(transform, m_Motor.Velocity, out Vector3 destination)) return TaskStatus.Failure;
			m_Motor.GoToExact(destination);
		}

		// Préparer la visée pendant la fuite
		if (target.Value) m_Motor.FaceTowards(manager.GetDroneAimPoint(transform, target.Value), manager.Tuning);
		return TaskStatus.Running;
	}

	public override void OnReset() => target = null;
}
