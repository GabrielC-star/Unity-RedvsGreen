using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Chef d'état-major de l'armée ROUGE.
/// Il perçoit tout le champ de bataille (positions, vitesses, santé, projectiles, terrain) et prend
/// les décisions collectives. Les arbres de comportement l'interrogent.
/// Ce fichier : cycle de vie, perception, dégâts engagés (anti-overkill), visée, esquive, statistiques.
/// La stratégie (choix des cibles des drones et des mortiers) est dans ArmyManagerRed.Strategy.cs.
/// </summary>
public partial class ArmyManagerRed : ArmyManager
{
	[SerializeField] RedTuning m_Tuning = new RedTuning();
	[SerializeField, HideInInspector] int m_TuningVersion;

	[Header("Série de batailles (Annexe B)")]
	[SerializeField] RedBattleSeries m_Series = new RedBattleSeries();

	[Header("Diagnostic")]
	[SerializeField] bool m_LogDiagnostics = false;
	[SerializeField] float m_DiagnosticPeriod = 10f;

	public RedTuning Tuning => m_Tuning;
	public RedPerception Perception { get; private set; }

	/// <summary>Couches qui bloquent un missile (le terrain est traité à part : le missile suit le relief).</summary>
	int m_ObstacleMask;

	// ----- Ordres donnés à chaque drone -----
	class DroneOrder
	{
		public Transform Target;
		public float NextRetargetTime;
		public bool HasFirePosition;
		public Vector3 FirePosition;
		public Transform FirePositionTarget;
		public float NextFirePositionTime;
	}
	readonly Dictionary<Transform, DroneOrder> m_DroneOrders = new Dictionary<Transform, DroneOrder>();

	// ----- Dégâts déjà engagés (anti-overkill) -----
	struct PlannedImpact { public Object Owner; public Vector3 Point; public float Time; }
	struct PendingMissileDamage { public Transform Target; public float Damage; public float Expiry; }
	readonly List<PlannedImpact> m_PlannedGrenades = new List<PlannedImpact>();
	readonly List<PendingMissileDamage> m_PendingMissiles = new List<PendingMissileDamage>();

	// ----- Diagnostic -----
	readonly Dictionary<string, int> m_Counters = new Dictionary<string, int>();
	float m_NextDiagnosticTime;

	#region Cycle de vie

	void Awake()
	{
		ApplyTuningVersion();
		m_ObstacleMask = ~LayerMask.GetMask("Terrain", "Ignore Raycast", "UI");
		Perception = new RedPerception(ArmyTag, m_Tuning);
	}

	void OnValidate() => ApplyTuningVersion();

	/// <summary>Réapplique les valeurs par défaut du code quand RedTuning.VERSION change.</summary>
	void ApplyTuningVersion()
	{
		if (m_TuningVersion == RedTuning.VERSION && m_Tuning != null) return;
		m_Tuning = new RedTuning();
		m_TuningVersion = RedTuning.VERSION;
	}

	public override IEnumerator Start()
	{
		Perception.Refresh();
		yield return base.Start();
		Perception.Refresh();
		AnalyseBattlefield(); // accès des drones aux tourelles vertes, paire d'ouverture des mortiers
		Debug.Log($"[RED] réglages v{RedTuning.VERSION} : fuite +{m_Tuning.FleeExtraDistance} m, pénalité distance (chasse) {m_Tuning.DistancePenalty}");
		m_Series.OnBattleStart(this);
	}

	void Update()
	{
		Perception.Refresh();
		PurgeExpiredCommitments();
		LogDiagnostics();
	}

	#endregion

	#region Fin de bataille (statistiques Annexe B)

	public override void ArmyElementHasBeenKilled(GameObject go)
	{
		base.ArmyElementHasBeenKilled(go);
		m_DroneOrders.Remove(go.transform);

		if (m_ArmyElements.Count == 0)
		{
			string stats = "0\t" + ((int)Timer.Value).ToString() + "\t0\t0\t0";
			GUIUtility.systemCopyBuffer = stats;
			m_Series.OnBattleEnd(this, stats);
		}
	}

	public void GreenArmyIsDead(string deadArmyTag)
	{
		int nDrones = 0, nTurrets = 0, health = 0;
		ComputeStatistics(ref nDrones, ref nTurrets, ref health);
		string stats = "1\t" + ((int)Timer.Value).ToString() + "\t" + nDrones + "\t" + nTurrets + "\t" + health;
		GUIUtility.systemCopyBuffer = stats;

		RefreshHudDisplay(); // pour une dernière mise à jour en cas de victoire
		m_Series.OnBattleEnd(this, stats);
	}

	#endregion

	#region Dégâts engagés (anti-overkill)

	void PurgeExpiredCommitments()
	{
		float now = Time.time;
		m_PlannedGrenades.RemoveAll(g => g.Time < now);
		m_PendingMissiles.RemoveAll(m => m.Expiry < now || m.Target == null);
	}

	float GrenadeHitChance(RedUnitInfo unit)
	{
		if (!unit.IsDrone) return 1f; // une tourelle ne bouge pas : dégâts certains
		return unit.Velocity.magnitude < m_Tuning.StaticSpeedThreshold ? m_Tuning.GrenadeHitChanceStaticDrone : m_Tuning.GrenadeHitChanceMovingDrone;
	}

	float MissileHitChance(RedUnitInfo unit)
	{
		if (!unit.IsDrone || unit.Velocity.magnitude < m_Tuning.StaticSpeedThreshold) return m_Tuning.MissileHitChanceStatic;
		return m_Tuning.MissileHitChanceMoving;
	}

	/// <summary>Dégâts attendus des projectiles rouges déjà tirés ou planifiés sur cette unité.</summary>
	public float PendingDamage(RedUnitInfo unit)
	{
		float damage = 0f;
		float radius = m_Tuning.GrenadeDamageRadius;
		foreach (var g in m_PlannedGrenades)
			if (Vector3.Distance(g.Point, unit.Position) < radius)
				damage += m_Tuning.GrenadeDamage * GrenadeHitChance(unit);

		foreach (var m in m_PendingMissiles)
			if (m.Target == unit.Transform) damage += m.Damage;

		return damage;
	}

	public float EffectiveHealth(RedUnitInfo unit) => unit.Health - PendingDamage(unit);

	public bool IsDoomed(Transform target)
	{
		RedUnitInfo info = Perception.Find(target);
		return info != null && EffectiveHealth(info) <= 0f;
	}

	#endregion

	#region Drones : visée et tir

	/// <summary>Point d'interception du missile sur la cible (visée prédictive).</summary>
	public Vector3 GetDroneAimPoint(Transform shooter, Transform target)
	{
		RedUnitInfo info = Perception.Find(target);
		if (info == null) return target ? target.position : shooter.position + shooter.forward;
		if (!info.IsDrone) return info.Position;
		return RedBallistics.MissileInterceptPoint(shooter.position, info.Position, info.Velocity, m_Tuning, out _);
	}

	public bool HasLineOfFire(Transform shooter, Transform target, Vector3 aimPoint)
	{
		return RedBallistics.HasLineOfFire(shooter.position, shooter, aimPoint, target, ArmyTag, m_Tuning, m_ObstacleMask);
	}

	public float MaxFireRange(Transform target)
	{
		RedUnitInfo info = Perception.Find(target);
		return info != null && !info.IsDrone ? m_Tuning.MaxFireRangeVsTurret : m_Tuning.MaxFireRangeVsDrone;
	}

	/// <summary>Enregistre une salve partie vers la cible : ses dégâts attendus comptent pour l'anti-overkill.</summary>
	public void RegisterDroneSalvo(Transform shooter, Transform target)
	{
		Count("salvo");
		RedUnitInfo info = Perception.Find(target);
		if (info == null) return;

		Count(info.IsDrone ? "salvo_vs_drone" : "salvo_vs_turret");
		float distance = Vector3.Distance(shooter.position, info.Position);
		float flightTime = RedBallistics.MissileFlightTime(distance, m_Tuning);
		float damage = m_Tuning.MissilesPerSalvo * m_Tuning.MissileDamage * MissileHitChance(info);
		m_PendingMissiles.Add(new PendingMissileDamage { Target = target, Damage = damage, Expiry = Time.time + flightTime + 0.2f });
	}

	#endregion

	#region Drones : esquive

	/// <summary>
	/// Menace immédiate : impact de grenade prévu près du drone, ou missile ennemi sur trajectoire de collision
	/// alors que le drone est presque à l'arrêt (un drone en mouvement est déjà difficile à toucher).
	/// </summary>
	public bool IsDroneThreatened(Transform drone, float ownSpeed)
	{
		if (Perception.IsInEnemyGrenadeZone(drone.position, m_Tuning.GrenadeDodgeMargin, out _)) return true;
		return ownSpeed < m_Tuning.MissileDodgeMaxOwnSpeed && FindIncomingMissile(drone.position, out _);
	}

	bool FindIncomingMissile(Vector3 position, out RedMissileInfo incoming)
	{
		incoming = default;
		foreach (RedMissileInfo m in Perception.EnemyMissiles)
		{
			Vector3 rel = Vector3.ProjectOnPlane(position - m.Position, Vector3.up);
			float along = Vector3.Dot(rel, m.Direction);
			if (along <= 0f || along > m.Speed * m_Tuning.MissileDodgeHorizon) continue;
			float lateral = (rel - m.Direction * along).magnitude;
			if (lateral < m_Tuning.MissileDodgeLateralDistance) { incoming = m; return true; }
		}
		return false;
	}

	/// <summary>
	/// Esquive intelligente : on teste plusieurs directions de fuite, atteignables en ligne droite sur le NavMesh
	/// (pas de mur ni de bord de terrasse) et hors de toutes les zones d'impact, et on garde la moins coûteuse.
	/// </summary>
	public bool ComputeEvasionPoint(Transform drone, Vector3 velocity, out Vector3 destination)
	{
		destination = drone.position;
		Vector3 navPos = NavMesh.SamplePosition(drone.position, out NavMeshHit h, 3f, NavMesh.AllAreas) ? h.position : drone.position;
		var directions = new List<(Vector3 dir, float distance)>();
		float margin = m_Tuning.GrenadeDodgeMargin;

		if (Perception.IsInEnemyGrenadeZone(drone.position, margin, out RedGrenadeInfo grenade))
		{
			Count("evade_grenade");
			Vector3 away = Vector3.ProjectOnPlane(drone.position - grenade.ImpactPoint, Vector3.up);
			float escape = m_Tuning.GrenadeDamageRadius + margin - away.magnitude + m_Tuning.FleeExtraDistance;
			escape = Mathf.Max(3f, escape);
			Vector3 awayDir = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.ProjectOnPlane(drone.forward, Vector3.up).normalized;

			directions.Add((awayDir, escape));
			int n = m_Tuning.EvadeDirections;
			for (int i = 1; i < n; i++)
				directions.Add((Quaternion.AngleAxis(360f * i / n, Vector3.up) * awayDir, escape + 2f));
		}
		else if (FindIncomingMissile(drone.position, out RedMissileInfo missile))
		{
			Count("evade_missile");
			Vector3 side = Vector3.Cross(Vector3.up, missile.Direction).normalized;
			float d = m_Tuning.MissileSidestepDistance;
			directions.Add((side, d));
			directions.Add((-side, d));
			directions.Add(((side - missile.Direction).normalized, d));
			directions.Add(((-side - missile.Direction).normalized, d));
		}
		else return false;

		Vector3 velocityDir = Vector3.ProjectOnPlane(velocity, Vector3.up);
		float arrive = m_Tuning.DroneArriveDistance;
		float bestCost = float.PositiveInfinity;
		bool found = false;

		foreach (var (dir, distance) in directions)
		{
			// L'agent s'arrête à « arrive » (6 m, Annexe A) de sa destination : on vise donc 6 m plus loin,
			// et on évalue le point où il s'arrêtera réellement.
			Vector3 end = navPos + dir * (distance + arrive);
			if (NavMesh.Raycast(navPos, end, out NavMeshHit hit, NavMesh.AllAreas)) end = hit.position;
			float travel = Mathf.Max(0f, Vector3.Distance(navPos, end) - arrive);
			Vector3 stopPoint = navPos + dir * travel;

			float cost = travel / m_Tuning.DroneSpeed;
			if (travel < distance - 0.1f) cost += 2f; // bloqué avant la distance de fuite voulue
			if (Perception.IsInEnemyGrenadeZone(stopPoint, margin, out _)) cost += 100f; // la fuite doit sortir de toutes les zones
			// Avec 8 m/s² d'accélération, garder sa lancée est bien plus rapide que faire demi-tour
			if (velocityDir.sqrMagnitude > 1f) cost += 0.5f * Vector3.Angle(velocityDir, dir) / 180f;

			if (cost < bestCost) { bestCost = cost; destination = end; found = true; }
		}
		return found;
	}

	#endregion

	#region Diagnostic

	public void Count(string key)
	{
		if (!m_LogDiagnostics) return;
		m_Counters.TryGetValue(key, out int v);
		m_Counters[key] = v + 1;
	}

	void LogDiagnostics()
	{
		if (!m_LogDiagnostics || Time.time < m_NextDiagnosticTime) return;
		m_NextDiagnosticTime = Time.time + m_DiagnosticPeriod;

		string counters = string.Join(", ", m_Counters.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value));
		Debug.Log($"[RED {(int)Timer.Value}s] rouges={Perception.AllyDrones.Count}D/{Perception.AllyTurrets.Count}T " +
		          $"verts={Perception.EnemyDrones.Count}D/{Perception.EnemyTurrets.Count}T | {counters}");
	}

	#endregion
}
