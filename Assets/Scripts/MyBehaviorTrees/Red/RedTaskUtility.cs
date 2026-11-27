using UnityEngine;
using UnityEngine.AI;

/// <summary>Outils communs aux tâches rouges.</summary>
public static class RedTaskUtility
{
	/// <summary>Chef d'état-major rouge de l'unité, ou null tant qu'il n'a pas encore été injecté.</summary>
	public static ArmyManagerRed GetManager(IArmyElement element) => element?.ArmyManager as ArmyManagerRed;

	public static IArmyElement GetArmyElement(Component c) => (IArmyElement)c.GetComponent(typeof(IArmyElement));

	/// <summary>
	/// Configure l'agent avec les caractéristiques de My Seek (Annexe A) : vitesse 10 m/s, vitesse angulaire 180 °/s,
	/// distance d'arrivée 6 m. L'accélération (8 m/s²) reste celle du composant NavMeshAgent.
	/// </summary>
	public static void ConfigureAgent(NavMeshAgent agent, RedTuning tuning)
	{
		agent.speed = tuning.DroneSpeed;
		agent.angularSpeed = tuning.DroneAngularSpeed;
		agent.stoppingDistance = tuning.DroneArriveDistance;
		agent.updateRotation = false; // l'orientation est pilotée par la visée (RedDroneFaceTarget)
		agent.isStopped = false;
	}

	/// <summary>Arrivée au sens de My Seek : distance restante sur le chemin inférieure à la distance d'arrivée.</summary>
	public static bool HasArrived(NavMeshAgent agent, float arriveDistance)
	{
		if (agent.pathPending) return false;
		return !agent.hasPath || agent.remainingDistance <= arriveDistance;
	}

	/// <summary>
	/// L'agent s'arrête à <paramref name="arriveDistance"/> de sa destination : pour qu'il s'arrête sur <paramref name="wanted"/>,
	/// on vise un point situé <paramref name="arriveDistance"/> plus loin dans l'axe du déplacement (direction légèrement
	/// pivotée si le NavMesh s'arrête avant, par exemple au bord d'une terrasse).
	/// </summary>
	public static Vector3 ExtendDestination(Vector3 from, Vector3 wanted, float arriveDistance)
	{
		Vector3 axis = Vector3.ProjectOnPlane(wanted - from, Vector3.up);
		if (axis.sqrMagnitude < 0.01f) return wanted;
		axis.Normalize();

		Vector3 best = wanted;
		float bestLength = 0f;
		foreach (float angle in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f })
		{
			Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * axis;
			Vector3 end = wanted + dir * arriveDistance;
			if (!NavMesh.Raycast(wanted, end, out NavMeshHit hit, NavMesh.AllAreas)) return end;
			float length = Vector3.Distance(wanted, hit.position);
			if (length > bestLength) { bestLength = length; best = hit.position; }
		}
		return best;
	}

	public static float HorizontalDistance(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;
}
