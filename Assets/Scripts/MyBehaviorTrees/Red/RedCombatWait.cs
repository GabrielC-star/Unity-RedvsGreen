using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Attente de fin de boucle : dure jusqu'à la fin du rechargement de l'arme (1-2 s pour un drone, 1-3 s pour un " +
                 "mortier, Annexe A). Un drone ne reste pas inactif : si sa cible meurt ou change, il commence à s'approcher de " +
                 "la suivante ; face aux drones verts, il prépare sa visée et peut faire un court pas de côté. Il ne tire jamais plus tôt.")]
public class RedCombatWait : Action
{
	public SharedTransform target;

	IArmyElement m_Element;
	RedDroneMotor m_Motor; // null pour un mortier
	bool m_DefensiveStepDone;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		if (GetComponent<Drone>()) m_Motor = new RedDroneMotor(transform);
	}

	public override void OnStart()
	{
		m_DefensiveStepDone = false;
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (m_Motor != null && manager)
		{
			m_Motor.Configure(manager.Tuning);
			m_Motor.Forget();
		}
	}

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager) return TaskStatus.Failure;
		if (manager.IsWeaponReady(transform)) return TaskStatus.Success;
		if (m_Motor == null) return TaskStatus.Running; // mortier : simple rechargement

		RedTuning tuning = manager.Tuning;

		// Continuité : nouvelle cible pendant le rechargement
		Transform assigned = manager.GetDroneTarget(transform);
		if (assigned && assigned != target.Value)
		{
			target.Value = assigned;
			m_Motor.Forget();
		}
		if (!target.Value) return TaskStatus.Running;

		if (!manager.IsInShootingPosition(transform, target.Value))
		{
			// S'approcher de la cible (ou de la suivante) avant la fin du rechargement
			if (manager.GetFiringPosition(transform, target.Value, out Vector3 firePosition)) m_Motor.GoTo(firePosition, tuning);
		}
		else if (manager.IsDroneTarget(target.Value) && !m_DefensiveStepDone && m_Motor.Speed < 1f
		         && manager.ComputeDefensiveStep(transform, out Vector3 step))
		{
			m_DefensiveStepDone = true;
			m_Motor.GoToExact(step);
		}

		m_Motor.FaceTowards(manager.GetDroneAimPoint(transform, target.Value), tuning); // préparer la visée
		return TaskStatus.Running;
	}

	public override void OnReset() => target = null;
}
