using UnityEngine;

/// <summary>
/// Calculs balistiques et géométriques utilisés par le chef d'état-major rouge.
/// Tout est déduit des caractéristiques publiques des projectiles (Annexe A) et des
/// positions/vitesses observées : aucune intention ennemie n'est lue.
/// </summary>
public static class RedBallistics
{
	/// <summary>Temps de vol d'un missile pour parcourir <paramref name="distance"/> (départ à la vitesse du drone, accélération jusqu'à la vitesse max).</summary>
	public static float MissileFlightTime(float distance, RedTuning t)
	{
		float a = t.MissileAcceleration;
		float v0 = t.MissileStartSpeed;
		float vMax = t.MissileMaxSpeed;

		float accelDuration = Mathf.Max(0f, (vMax - v0) / a);
		float accelDistance = v0 * accelDuration + 0.5f * a * accelDuration * accelDuration;

		if (distance <= accelDistance)
			return (-v0 + Mathf.Sqrt(v0 * v0 + 2f * a * distance)) / a;

		return accelDuration + (distance - accelDistance) / vMax;
	}

	/// <summary>Distance maximale parcourue par un missile avant sa destruction (durée de vie).</summary>
	public static float MissileMaxRange(RedTuning t)
	{
		float a = t.MissileAcceleration;
		float v0 = t.MissileStartSpeed;
		float accelDuration = Mathf.Max(0f, (t.MissileMaxSpeed - v0) / a);
		float accelDistance = v0 * accelDuration + 0.5f * a * accelDuration * accelDuration;
		return accelDistance + (t.MissileLifeDuration - accelDuration) * t.MissileMaxSpeed;
	}

	/// <summary>
	/// Point d'interception (plan horizontal) d'une cible de vitesse constante par un missile tiré depuis <paramref name="shooterPos"/>.
	/// </summary>
	public static Vector3 MissileInterceptPoint(Vector3 shooterPos, Vector3 targetPos, Vector3 targetVelocity, RedTuning t, out float flightTime)
	{
		Vector3 horizontalVelocity = Vector3.ProjectOnPlane(targetVelocity, Vector3.up);
		Vector3 aim = targetPos;
		flightTime = 0f;

		// Quelques itérations de point fixe suffisent : la cible est bien plus lente que le missile.
		for (int i = 0; i < 4; i++)
		{
			float distance = Vector3.ProjectOnPlane(aim - shooterPos, Vector3.up).magnitude;
			flightTime = MissileFlightTime(distance, t);
			aim = targetPos + horizontalVelocity * flightTime;
		}
		return aim;
	}

	/// <summary>Point d'impact d'une grenade à partir de sa position, sa vitesse et le temps de vol restant (trajectoire balistique).</summary>
	public static Vector3 GrenadeImpactPoint(Vector3 position, Vector3 velocity, float remainingTime)
	{
		return position + velocity * remainingTime + 0.5f * Physics.gravity * remainingTime * remainingTime;
	}

	/// <summary>
	/// Vrai si le terrain entre <paramref name="from"/> et <paramref name="to"/> ne présente aucune marche
	/// plus haute que <paramref name="maxStep"/> (le missile suit le relief et franchit les petites marches).
	/// </summary>
	public static bool TerrainIsCrossable(Vector3 from, Vector3 to, float maxStep, float sampleStep = 1f)
	{
		TerrainManager terrain = TerrainManager.Instance;
		if (!terrain) return true;

		Vector3 delta = Vector3.ProjectOnPlane(to - from, Vector3.up);
		int nSamples = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / sampleStep));

		Vector3 groundPos = Vector3.zero, normal = Vector3.zero;
		float previousHeight = float.NaN;
		for (int i = 0; i <= nSamples; i++)
		{
			Vector3 p = from + delta * (i / (float)nSamples);
			if (!terrain.GetVerticallyAlignedPositionOnTerrain(p, ref groundPos, ref normal)) return false; // sortie de la carte
			if (!float.IsNaN(previousHeight) && Mathf.Abs(groundPos.y - previousHeight) > maxStep) return false;
			previousHeight = groundPos.y;
		}
		return true;
	}

	/// <summary>
	/// Ligne de tir « épaisse » : un SphereCast horizontal vers la cible. Les alliés (même tag) sont traversés
	/// par nos missiles, les unités ennemies sont des cibles acceptables, tout autre objet bloque le tir.
	/// </summary>
	public static bool HasLineOfFire(Vector3 origin, Transform shooter, Vector3 aimPoint, Transform target, string ownTag, RedTuning t, int obstacleMask)
	{
		Vector3 toAim = Vector3.ProjectOnPlane(aimPoint - origin, Vector3.up);
		float distance = toAim.magnitude;
		if (distance < 0.01f) return true;

		Vector3 dir = toAim / distance;
		RaycastHit[] hits = Physics.SphereCastAll(origin, t.LineOfFireRadius, dir, distance, obstacleMask, QueryTriggerInteraction.Ignore);
		foreach (RaycastHit hit in hits)
		{
			Transform hitTransform = hit.collider.transform;
			if (shooter && hitTransform.IsChildOf(shooter)) continue; // shooter peut être null (analyse d'une position vide)
			if (target && hitTransform.IsChildOf(target)) continue;
			if (hit.collider.CompareTag(ownTag)) continue; // les missiles traversent les alliés

			ArmyElement element = hit.collider.GetComponentInParent<ArmyElement>();
			if (element && !element.CompareTag(ownTag) && hit.collider.CompareTag(element.tag)) continue; // un autre ennemi : il prendra le coup

			return false;
		}

		return TerrainIsCrossable(origin, aimPoint, t.MaxMissileStep);
	}
}
