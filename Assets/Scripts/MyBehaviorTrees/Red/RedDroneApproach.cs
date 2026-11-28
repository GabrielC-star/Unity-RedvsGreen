using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Poursuit la cible jusqu'à une position de tir : au pied d'une tourelle (sous son rayon minimal) ou assez près " +
                 "d'un drone, avec une ligne de tir dégagée. Prépare la visée en chemin. Si la ligne de tir est bloquée à " +
                 "l'arrivée, cherche une autre position ; si la cible reste impossible à rejoindre, elle est écartée quelques secondes.")]
public class RedDroneApproach : Action
{
	public SharedTransform target;

	IArmyElement m_Element;
	RedDroneMotor m_Motor;
	float m_StartTime;
	bool m_BlockedReported;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		m_Motor = new RedDroneMotor(transform);
	}

	public override void OnStart()
	{
		m_StartTime = Time.time;
		m_BlockedReported = false;
		m_Motor.Forget();
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (manager) m_Motor.Configure(manager.Tuning);
	}

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Failure;
		RedTuning tuning = manager.Tuning;

		// La cible attribuée peut changer en chemin (mort, meilleure option) : on suit le chef d'état-major
		Transform assigned = manager.GetDroneTarget(transform);
		if (!assigned) return TaskStatus.Failure;
		if (assigned != target.Value)
		{
			target.Value = assigned;
			m_StartTime = Time.time;
			m_BlockedReported = false;
			m_Motor.Forget();
		}

		if (manager.IsInShootingPosition(transform, target.Value))
		{
			m_Motor.Stop();
			return TaskStatus.Success;
		}

		if (Time.time - m_StartTime > tuning.ApproachTimeout || !manager.GetFiringPosition(transform, target.Value, out Vector3 firePosition))
		{
			manager.MarkUnreachable(transform, target.Value);
			return TaskStatus.Failure;
		}

		m_Motor.GoTo(firePosition, tuning);

		if (RedTaskUtility.HorizontalDistance(transform.position, firePosition) < 1f)
		{
			// Arrivé à la position mais pas en position de tir (ligne de tir bloquée) : on la signale une fois,
			// le chef d'état-major en propose une autre
			if (!m_BlockedReported)
			{
				m_BlockedReported = true;
				manager.ReportBlockedLineOfFire(transform, target.Value);
			}
		}
		else
		{
			m_BlockedReported = false;
			if (m_Motor.HasArrived(tuning)) m_Motor.Forget(); // arrêté trop tôt : la prochaine demande relance l'agent
		}

		m_Motor.FaceTowards(manager.GetDroneAimPoint(transform, target.Value), tuning); // préparer la visée
		return TaskStatus.Running;
	}

	public override void OnReset() => target = null;
}
