using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Vrai si une grenade verte en vol va tomber près du drone (point d'impact prédit par le chef d'état-major). " +
                 "Placée sous une Sequence en abort LowerPriority, elle interrompt l'attaque dès qu'un impact menace le drone.")]
public class RedGrenadeDanger : Conditional
{
	IArmyElement m_Element;

	public override void OnAwake() => m_Element = RedTaskUtility.GetArmyElement(transform);

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		return manager && manager.IsInGrenadeDanger(transform) ? TaskStatus.Success : TaskStatus.Failure;
	}
}
