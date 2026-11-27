using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Demande au chef d'état-major la cible attribuée à ce drone (tir concentré, anti-overkill, attaque de proximité).")]
public class RedDroneRequestTarget : Action
{
	public SharedTransform target;
	IArmyElement m_Element;

	public override void OnAwake() => m_Element = RedTaskUtility.GetArmyElement(transform);

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Running; // le chef d'état-major n'a pas encore été injecté

		target.Value = manager.GetDroneTarget(transform);
		return target.Value ? TaskStatus.Success : TaskStatus.Failure;
	}

	public override void OnReset() => target = null;
}
