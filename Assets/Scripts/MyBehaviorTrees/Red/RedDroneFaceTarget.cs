using UnityEngine;
using UnityEngine.AI;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Tâche de fond : garde le nez du drone tourné vers le point d'interception de sa cible, même pendant les déplacements " +
                 "et les esquives (tir en mouvement). Rotation par slerp autour de Y (coef 4), comme My Slerp Rotate Around Y. Toujours Running.")]
public class RedDroneFaceTarget : Action
{
	public SharedTransform target;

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
		if (!manager) return TaskStatus.Running;

		m_Agent.updateRotation = false;

		Vector3 lookPoint;
		if (target.Value) lookPoint = manager.GetDroneAimPoint(transform, target.Value);
		else if (m_Agent.velocity.sqrMagnitude > 1f) lookPoint = transform.position + m_Agent.velocity;
		else return TaskStatus.Running;

		Vector3 dir = Vector3.ProjectOnPlane(lookPoint - transform.position, Vector3.up);
		if (dir.sqrMagnitude < 0.0001f) return TaskStatus.Running;

		Quaternion wanted = Quaternion.LookRotation(dir.normalized);
		// Même rotation que My Slerp Rotate Around Y (Slerp Coef 4, Annexe A)
		transform.rotation = Quaternion.Slerp(transform.rotation, wanted, Time.deltaTime * manager.Tuning.DroneSlerpCoef);
		return TaskStatus.Running;
	}

	public override void OnReset() => target = null;
}
