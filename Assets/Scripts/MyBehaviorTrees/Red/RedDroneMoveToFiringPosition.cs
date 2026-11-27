using UnityEngine;
using UnityEngine.AI;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Rejoint la position de tir calculée par le chef d'état-major (sur place, à distance préférée, ou au contact d'une tourelle). " +
                 "Succès une fois arrivé ou si la cible attribuée change ; échec si la cible disparaît ou après le délai maximal.")]
public class RedDroneMoveToFiringPosition : Action
{
	public SharedTransform target;

	IArmyElement m_Element;
	NavMeshAgent m_Agent;
	float m_StartTime;
	bool m_HasDestination;
	Vector3 m_Destination;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		m_Agent = GetComponent<NavMeshAgent>();
	}

	public override void OnStart()
	{
		m_StartTime = Time.time;
		m_HasDestination = false;
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (manager) RedTaskUtility.ConfigureAgent(m_Agent, manager.Tuning);
	}

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager || !target.Value) return TaskStatus.Failure;

		RedTuning tuning = manager.Tuning;
		if (Time.time - m_StartTime > tuning.MoveToFiringPositionTimeout) return TaskStatus.Failure;
		if (manager.GetDroneTarget(transform) != target.Value) return TaskStatus.Success; // nouvelle cible : on relance la boucle

		if (!manager.GetFiringPosition(transform, target.Value, out Vector3 firePosition)) return TaskStatus.Failure;

		if (!m_HasDestination || Vector3.Distance(firePosition, m_Destination) > 0.5f)
		{
			m_HasDestination = true;
			m_Destination = firePosition;

			// Déjà sur place (tir depuis la position actuelle) : on s'arrête
			if (RedTaskUtility.HorizontalDistance(transform.position, firePosition) < 1.5f) m_Agent.ResetPath();
			else
			{
				m_Agent.isStopped = false;
				m_Agent.SetDestination(RedTaskUtility.ExtendDestination(transform.position, firePosition, tuning.DroneArriveDistance));
			}
		}

		if (RedTaskUtility.HasArrived(m_Agent, tuning.DroneArriveDistance)) return TaskStatus.Success;

		return TaskStatus.Running;
	}

	public override void OnReset() => target = null;
}
