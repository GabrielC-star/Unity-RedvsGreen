using UnityEngine;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;

[TaskCategory("RedTasks")]
[TaskDescription("Vérifie de nouveau que la cible est vivante, à portée, visible et pas déjà condamnée par les tirs en vol. " +
                 "Tourne vers le point d'interception (anticipation du déplacement d'un drone vert) et tire la salve de deux " +
                 "missiles dès que le drone est aligné (5°) et que l'arme est prête. Démarre alors le rechargement.")]
public class RedDroneShoot : Action
{
	public SharedTransform target;

	IArmyElement m_Element;
	Drone m_Drone;
	RedDroneMotor m_Motor;
	float m_StartTime;

	public override void OnAwake()
	{
		m_Element = RedTaskUtility.GetArmyElement(transform);
		m_Drone = GetComponent<Drone>();
		m_Motor = new RedDroneMotor(transform);
	}

	public override void OnStart() => m_StartTime = Time.time;

	public override TaskStatus OnUpdate()
	{
		ArmyManagerRed manager = RedTaskUtility.GetManager(m_Element);
		if (!manager || !m_Drone || !target.Value) return TaskStatus.Failure;
		RedTuning tuning = manager.Tuning;

		if (manager.IsDoomed(target.Value)) { manager.Count("shot_skipped_doomed"); return TaskStatus.Failure; }

		Vector3 aim = manager.GetDroneAimPoint(transform, target.Value);
		if (RedTaskUtility.HorizontalDistance(aim, transform.position) > manager.MaxFireRange(target.Value)) return TaskStatus.Failure;
		if (!manager.HasLineOfFire(transform, target.Value, aim))
		{
			manager.ReportBlockedLineOfFire(transform, target.Value);
			return TaskStatus.Failure;
		}

		float angle = m_Motor.FaceTowards(aim, tuning);
		if (angle <= tuning.DroneArrivalAngle && manager.IsWeaponReady(transform))
		{
			m_Drone.Shoot();
			manager.RegisterDroneSalvo(transform, target.Value);
			manager.StartReload(transform, isDrone: true);
			return TaskStatus.Success;
		}

		return Time.time - m_StartTime > tuning.ShootTimeout ? TaskStatus.Failure : TaskStatus.Running;
	}

	public override void OnReset() => target = null;
}
