using UnityEngine;
using UnityEngine.AI;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Vrai si une grenade ennemie va tomber près du drone, ou si un missile ennemi arrive sur lui alors qu'il est presque à l'arrêt. " +
                 "Utilisée avec un abort LowerPriority pour interrompre l'attaque.")]
public class RedDroneIsThreatened : Conditional
{
	IArmyElement m_Element;
	NavMeshAgent m_Agent;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		m_Agent = GetComponent<NavMeshAgent>();
	}

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Failure;
		return manager.IsDroneThreatened(transform, m_Agent.velocity.magnitude) ? TaskStatus.Success : TaskStatus.Failure;
	}
}
