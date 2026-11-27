using UnityEngine;
using UnityEngine.AI;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Esquive intelligente : fuit vers le point choisi par le chef d'état-major (hors de toutes les zones d'impact, " +
                 "atteignable en ligne droite). Replanifie périodiquement. Succès quand la menace a disparu.")]
public class RedDroneEvade : Action
{
	IArmyElement m_Element;
	NavMeshAgent m_Agent;
	float m_NextReplanTime;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		m_Agent = GetComponent<NavMeshAgent>();
	}

	public override void OnStart()
	{
		m_NextReplanTime = 0f;
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (manager) RedTaskUtility.ConfigureAgent(m_Agent, manager.Tuning);
	}

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Failure;

		if (!manager.IsDroneThreatened(transform, m_Agent.velocity.magnitude)) return TaskStatus.Success;

		if (Time.time >= m_NextReplanTime)
		{
			m_NextReplanTime = Time.time + manager.Tuning.EvadeReplanPeriod;
			if (!manager.ComputeEvasionPoint(transform, m_Agent.velocity, out Vector3 destination)) return TaskStatus.Failure;
			m_Agent.isStopped = false;
			m_Agent.SetDestination(destination);
		}
		return TaskStatus.Running;
	}
}
