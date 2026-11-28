using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Demande une cible au chef d'état-major. Phase tourelles : une tourelle accessible (temps de trajet, PV encore " +
                 "utiles, alliés déjà présents). Sinon, phase drones : un drone vert. Échec s'il n'y a aucune cible.")]
public class SelectBestEnemyRed : Action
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
