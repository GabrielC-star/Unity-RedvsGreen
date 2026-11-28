using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Pilotage d'un drone rouge, partagé par ses tâches : déplacement sur le NavMesh avec les caractéristiques de My Seek
/// (Annexe A) et orientation par slerp comme My Slerp Rotate Around Y. L'orientation est pilotée par la visée, pas par
/// l'agent, pour que le drone puisse préparer son tir pendant qu'il se déplace.
/// </summary>
public class RedDroneMotor
{
	readonly Transform m_Transform;
	readonly NavMeshAgent m_Agent;
	bool m_HasDestination;
	Vector3 m_Destination;

	public RedDroneMotor(Transform transform)
	{
		m_Transform = transform;
		m_Agent = transform.GetComponent<NavMeshAgent>();
	}

	public float Speed => m_Agent.velocity.magnitude;
	public Vector3 Velocity => m_Agent.velocity;

	public void Configure(RedTuning tuning) => RedTaskUtility.ConfigureAgent(m_Agent, tuning);

	/// <summary>Oublie la destination courante (la prochaine demande sera toujours transmise à l'agent).</summary>
	public void Forget() => m_HasDestination = false;

	/// <summary>
	/// Rejoint un point. L'agent s'arrête à 6 m de sa destination (Annexe A) : on vise un point situé 6 m plus loin
	/// dans l'axe du déplacement pour qu'il s'arrête sur le point voulu.
	/// </summary>
	public void GoTo(Vector3 point, RedTuning tuning)
	{
		if (m_HasDestination && Vector3.Distance(point, m_Destination) < 0.5f) return;
		m_HasDestination = true;
		m_Destination = point;

		if (RedTaskUtility.HorizontalDistance(m_Transform.position, point) < 0.5f) { m_Agent.ResetPath(); return; }
		m_Agent.isStopped = false;
		m_Agent.SetDestination(RedTaskUtility.ExtendDestination(m_Transform.position, point, tuning.DroneArriveDistance));
	}

	/// <summary>Rejoint une destination déjà calculée en tenant compte de la distance d'arrivée (esquive, pas défensif).</summary>
	public void GoToExact(Vector3 destination)
	{
		m_HasDestination = true;
		m_Destination = destination;
		m_Agent.isStopped = false;
		m_Agent.SetDestination(destination);
	}

	public bool HasArrived(RedTuning tuning) => RedTaskUtility.HasArrived(m_Agent, tuning.DroneArriveDistance);

	public void Stop()
	{
		m_HasDestination = false;
		if (m_Agent.hasPath) m_Agent.ResetPath();
	}

	/// <summary>Tourne le drone vers un point (slerp, coefficient 4) et renvoie l'angle restant en degrés.</summary>
	public float FaceTowards(Vector3 point, RedTuning tuning)
	{
		m_Agent.updateRotation = false;
		Vector3 dir = Vector3.ProjectOnPlane(point - m_Transform.position, Vector3.up);
		if (dir.sqrMagnitude < 0.0001f) return 0f;

		Quaternion wanted = Quaternion.LookRotation(dir.normalized);
		m_Transform.rotation = Quaternion.Slerp(m_Transform.rotation, wanted, Time.deltaTime * tuning.DroneSlerpCoef);
		return Vector3.Angle(Vector3.ProjectOnPlane(m_Transform.forward, Vector3.up), dir);
	}
}
