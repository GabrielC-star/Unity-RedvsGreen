using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Ce que le chef d'état-major sait d'une unité (alliée ou ennemie).</summary>
public class RedUnitInfo
{
	public ArmyElement Element;
	public Transform Transform;
	public NavMeshAgent Agent;
	public bool IsDrone;
	public float MaxHealth;

	public Vector3 Position => Transform.position;
	public Vector3 Velocity => Agent ? Agent.velocity : Vector3.zero;
	public float Health => Element.Health;
	public bool IsAlive => Element != null;
}

/// <summary>Grenade en vol et son point d'impact prédit.</summary>
public class RedGrenadeInfo
{
	public Rocket Rocket;
	public float SpawnTime;
	public bool HasPrediction;
	public Vector3 ImpactPoint;
	public float ImpactTime;

	public float TimeToImpact => ImpactTime - Time.time;
}

/// <summary>Missile ennemi en vol.</summary>
public struct RedMissileInfo
{
	public Vector3 Position;
	public Vector3 Direction;
	public float Speed;
}

/// <summary>
/// Perception du champ de bataille : unités, vies, vitesses, projectiles en vol.
/// Le chef d'état-major « voit tout » (sujet) mais ne lit jamais les intentions ennemies
/// (pas de lecture des cibles ou destinations des unités vertes) : uniquement des positions et vitesses.
/// </summary>
public class RedPerception
{
	readonly string m_OwnTag;
	readonly RedTuning m_Tuning;

	public readonly List<RedUnitInfo> EnemyDrones = new List<RedUnitInfo>();
	public readonly List<RedUnitInfo> EnemyTurrets = new List<RedUnitInfo>();
	public readonly List<RedUnitInfo> AllyDrones = new List<RedUnitInfo>();
	public readonly List<RedUnitInfo> AllyTurrets = new List<RedUnitInfo>();
	public readonly List<RedGrenadeInfo> EnemyGrenades = new List<RedGrenadeInfo>();
	public readonly List<RedMissileInfo> EnemyMissiles = new List<RedMissileInfo>();

	readonly Dictionary<Transform, RedUnitInfo> m_UnitsByTransform = new Dictionary<Transform, RedUnitInfo>();
	readonly Dictionary<Rocket, RedGrenadeInfo> m_GrenadesByRocket = new Dictionary<Rocket, RedGrenadeInfo>();
	readonly HashSet<Rocket> m_SeenThisFrame = new HashSet<Rocket>();

	public RedPerception(string ownTag, RedTuning tuning)
	{
		m_OwnTag = ownTag;
		m_Tuning = tuning;
	}

	public IEnumerable<RedUnitInfo> AllEnemies
	{
		get
		{
			foreach (var u in EnemyDrones) yield return u;
			foreach (var u in EnemyTurrets) yield return u;
		}
	}

	public RedUnitInfo Find(Transform t) => t != null && m_UnitsByTransform.TryGetValue(t, out var info) && info.IsAlive ? info : null;

	public void Refresh()
	{
		RefreshUnits();
		RefreshGrenades();
		RefreshMissiles();
	}

	void RefreshUnits()
	{
		EnemyDrones.Clear(); EnemyTurrets.Clear(); AllyDrones.Clear(); AllyTurrets.Clear();

		foreach (Drone drone in Object.FindObjectsByType<Drone>(FindObjectsSortMode.None))
			Register(drone, true, drone.CompareTag(m_OwnTag) ? AllyDrones : EnemyDrones);
		foreach (Turret turret in Object.FindObjectsByType<Turret>(FindObjectsSortMode.None))
			Register(turret, false, turret.CompareTag(m_OwnTag) ? AllyTurrets : EnemyTurrets);
	}

	void Register(ArmyElement element, bool isDrone, List<RedUnitInfo> list)
	{
		Transform t = element.transform;
		if (!m_UnitsByTransform.TryGetValue(t, out RedUnitInfo info))
		{
			info = new RedUnitInfo
			{
				Element = element,
				Transform = t,
				Agent = isDrone ? element.GetComponent<NavMeshAgent>() : null,
				IsDrone = isDrone,
				MaxHealth = isDrone ? m_Tuning.DroneMaxHealth : m_Tuning.TurretMaxHealth,
			};
			m_UnitsByTransform[t] = info;
		}
		list.Add(info);
	}

	void RefreshGrenades()
	{
		m_SeenThisFrame.Clear();
		foreach (Rocket rocket in Object.FindObjectsByType<Rocket>(FindObjectsSortMode.None))
		{
			if (rocket.CompareTag(m_OwnTag)) continue; // nos propres grenades sont suivies par les impacts planifiés
			m_SeenThisFrame.Add(rocket);

			if (!m_GrenadesByRocket.TryGetValue(rocket, out RedGrenadeInfo info))
			{
				info = new RedGrenadeInfo { Rocket = rocket, SpawnTime = Time.time };
				m_GrenadesByRocket[rocket] = info;
			}

			Rigidbody rb = rocket.GetComponent<Rigidbody>();
			if (rb && rb.linearVelocity.sqrMagnitude > 0.01f)
			{
				// Durée de vol fixe (Annexe A) : l'impact se déduit de la position et de la vitesse courantes.
				float remaining = Mathf.Max(0f, m_Tuning.GrenadeTravelDuration - (Time.time - info.SpawnTime));
				info.ImpactPoint = RedBallistics.GrenadeImpactPoint(rb.position, rb.linearVelocity, remaining);
				info.ImpactTime = Time.time + remaining;
				info.HasPrediction = true;
			}
		}

		// Purge des grenades disparues
		EnemyGrenades.Clear();
		var toRemove = new List<Rocket>();
		foreach (var pair in m_GrenadesByRocket)
		{
			if (pair.Key == null || !m_SeenThisFrame.Contains(pair.Key)) toRemove.Add(pair.Key);
			else if (pair.Value.HasPrediction) EnemyGrenades.Add(pair.Value);
		}
		foreach (var r in toRemove) m_GrenadesByRocket.Remove(r);
	}

	void RefreshMissiles()
	{
		EnemyMissiles.Clear();
		foreach (Missile missile in Object.FindObjectsByType<Missile>(FindObjectsSortMode.None))
		{
			if (missile.CompareTag(m_OwnTag)) continue;
			EnemyMissiles.Add(new RedMissileInfo
			{
				Position = missile.transform.position,
				Direction = Vector3.ProjectOnPlane(missile.transform.forward, Vector3.up).normalized,
				Speed = m_Tuning.MissileMaxSpeed, // hypothèse prudente : vitesse maximale
			});
		}
	}

	/// <summary>Vrai si <paramref name="point"/> sera dans le rayon d'une grenade ennemie en vol (avec marge).</summary>
	public bool IsInEnemyGrenadeZone(Vector3 point, float margin, out RedGrenadeInfo closest)
	{
		closest = null;
		float best = float.PositiveInfinity;
		float radius = m_Tuning.GrenadeDamageRadius + margin;
		foreach (RedGrenadeInfo g in EnemyGrenades)
		{
			if (g.TimeToImpact <= 0f) continue;
			float d = Vector3.Distance(point, g.ImpactPoint);
			if (d < radius && d < best) { best = d; closest = g; }
		}
		return closest != null;
	}
}
