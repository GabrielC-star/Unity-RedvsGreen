using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Phase de la bataille, décidée par le chef d'état-major.</summary>
public enum RedPhase
{
	/// <summary>Chasse : drones et tourelles vertes sont visés, avec attaque de proximité.</summary>
	Hunt,
	/// <summary>Peu de drones verts restants : toute l'armée se concentre sur une même tourelle.</summary>
	Concentrate,
	/// <summary>Plus de drones verts : assaut final de l'artillerie.</summary>
	Assault,
}

/// <summary>
/// Chef d'état-major de l'armée ROUGE.
/// Il perçoit tout le champ de bataille (positions, vitesses, santé, projectiles, terrain) et prend
/// les décisions collectives : répartition des cibles (tir concentré, anti-overkill), positions de tir,
/// points d'esquive et solutions de tir de l'artillerie. Les arbres de comportement l'interrogent.
/// </summary>
public class ArmyManagerRed : ArmyManager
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
	public RedPhase Phase { get; private set; } = RedPhase.Hunt;
	public Transform FocusTurret { get; private set; }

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
		UpdatePhase();
		yield return base.Start();
		Debug.Log($"[RED] réglages v{RedTuning.VERSION} : poids tourelles {m_Tuning.TurretTargetWeight}, pénalité distance {m_Tuning.DistancePenalty}, " +
		          $"fuite +{m_Tuning.FleeExtraDistance} m, assaut à {m_Tuning.AssaultWhenEnemyDronesAtMost} drones verts");
		m_Series.OnBattleStart(this);
	}

	void Update()
	{
		Perception.Refresh();
		PurgeExpiredCommitments();
		UpdatePhase();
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

	#region Phase et concentration

	void UpdatePhase()
	{
		int enemyDrones = Perception.EnemyDrones.Count;
		if (enemyDrones <= m_Tuning.AssaultWhenEnemyDronesAtMost) Phase = RedPhase.Assault;
		else if (enemyDrones <= m_Tuning.FocusTurretWhenEnemyDronesAtMost) Phase = RedPhase.Concentrate;
		else Phase = RedPhase.Hunt;

		if (Phase == RedPhase.Hunt) { FocusTurret = null; return; }

		// On garde la tourelle désignée tant qu'elle vit : un changement disperserait les tirs.
		if (FocusTurret && Perception.Find(FocusTurret) != null) return;
		FocusTurret = ChooseFocusTurret();
	}

	/// <summary>Tourelle la plus proche du centre de gravité de nos drones, à vie effective égale.</summary>
	Transform ChooseFocusTurret()
	{
		if (Perception.EnemyTurrets.Count == 0 || Perception.AllyDrones.Count == 0) return null;

		Vector3 centroid = Vector3.zero;
		foreach (var d in Perception.AllyDrones) centroid += d.Position;
		centroid /= Perception.AllyDrones.Count;

		return Perception.EnemyTurrets
			.OrderBy(t => Vector3.Distance(t.Position, centroid) + 0.1f * EffectiveHealth(t))
			.First().Transform;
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

	#region Drones : choix de la cible

	DroneOrder GetOrder(Transform drone)
	{
		if (!m_DroneOrders.TryGetValue(drone, out DroneOrder order))
		{
			order = new DroneOrder();
			m_DroneOrders[drone] = order;
		}
		return order;
	}

	/// <summary>Cible attribuée à ce drone (réévaluée périodiquement par le chef d'état-major).</summary>
	public Transform GetDroneTarget(Transform drone)
	{
		DroneOrder order = GetOrder(drone);
		bool targetLost = order.Target == null || Perception.Find(order.Target) == null;

		if (targetLost || Time.time >= order.NextRetargetTime)
		{
			Transform previous = order.Target;
			order.Target = ChooseDroneTarget(drone, targetLost ? null : order.Target);
			order.NextRetargetTime = Time.time + m_Tuning.RetargetPeriod * Random.Range(0.8f, 1.2f); // désynchronise les drones
			if (order.Target != previous) order.NextFirePositionTime = 0f;
			if (order.Target) Count(Perception.Find(order.Target).IsDrone ? "target_drone" : "target_turret");
		}
		return order.Target;
	}

	int CountShooters(Transform target, Transform exceptDrone)
	{
		int n = 0;
		foreach (var pair in m_DroneOrders)
			if (pair.Key != exceptDrone && pair.Key != null && pair.Value.Target == target) n++;
		return n;
	}

	Transform ChooseDroneTarget(Transform drone, Transform current)
	{
		Transform best = null, bestDoomed = null;
		float bestScore = float.NegativeInfinity, bestDoomedScore = float.NegativeInfinity;

		foreach (RedUnitInfo enemy in Perception.AllEnemies)
		{
			float score = ScoreTarget(drone, enemy, current, out bool doomed);
			if (doomed)
			{
				if (score > bestDoomedScore) { bestDoomedScore = score; bestDoomed = enemy.Transform; }
			}
			else if (score > bestScore) { bestScore = score; best = enemy.Transform; }
		}
		// Si tout est déjà condamné par les tirs en vol, on garde quand même une cible (au cas où les tirs ratent).
		return best ? best : bestDoomed;
	}

	/// <summary>
	/// Utilité d'une cible pour un drone : valeur du type d'unité, attaque de proximité (pénalité de distance),
	/// auto-défense, blessure, tir concentré sans excès, fidélité à la cible actuelle et concentration de fin de partie.
	/// </summary>
	float ScoreTarget(Transform drone, RedUnitInfo enemy, Transform current, out bool doomed)
	{
		float effectiveHealth = EffectiveHealth(enemy);
		doomed = effectiveHealth <= 0f;

		float distance = Vector3.Distance(drone.position, enemy.Position);
		bool assault = Phase == RedPhase.Assault;

		float score = enemy.IsDrone ? m_Tuning.DroneTargetWeight : m_Tuning.TurretTargetWeight;
		score -= (assault ? m_Tuning.AssaultDistancePenalty : m_Tuning.DistancePenalty) * distance;

		if (enemy.IsDrone && distance < m_Tuning.SelfDefenseRange) score += m_Tuning.SelfDefenseBonus;
		score += m_Tuning.WoundedBonus * (1f - Mathf.Clamp01(effectiveHealth / enemy.MaxHealth));

		int shooters = CountShooters(enemy.Transform, drone);
		int maxShooters = enemy.IsDrone ? m_Tuning.MaxShootersOnDrone
			: (Phase == RedPhase.Hunt ? m_Tuning.MaxShootersOnTurret : int.MaxValue); // fin de partie : tous sur la même tourelle
		if (shooters >= maxShooters) score -= m_Tuning.OverFocusPenalty * (shooters - maxShooters + 1);
		else if (shooters > 0) score += m_Tuning.FocusBonus;

		if (enemy.Transform == current) score += m_Tuning.StickBonus;

		// Fin de partie : une seule tourelle à la fois pour toute l'armée
		if (!enemy.IsDrone && FocusTurret && enemy.Transform != FocusTurret) score -= 5f;

		return score;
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

	#region Drones : positions de tir

	/// <summary>
	/// Position d'où le drone doit tirer sur sa cible. Contre un drone : rester sur place si la cible est à portée
	/// avec une ligne de tir dégagée, sinon se placer à la distance préférée. Contre une tourelle : assaut au contact,
	/// sous son rayon minimal, de préférence au même niveau de terrasse.
	/// </summary>
	public bool GetFiringPosition(Transform drone, Transform target, out Vector3 position)
	{
		DroneOrder order = GetOrder(drone);
		position = drone.position;
		RedUnitInfo targetInfo = Perception.Find(target);
		if (targetInfo == null) return false;

		bool positionUnsafe = order.HasFirePosition && Perception.IsInEnemyGrenadeZone(order.FirePosition, m_Tuning.GrenadeDodgeMargin, out _);
		if (order.HasFirePosition && order.FirePositionTarget == target && Time.time < order.NextFirePositionTime && !positionUnsafe)
		{
			position = order.FirePosition;
			return true;
		}

		order.HasFirePosition = ComputeFiringPosition(drone, targetInfo, out order.FirePosition);
		order.FirePositionTarget = target;
		order.NextFirePositionTime = Time.time + m_Tuning.RetargetPeriod;
		position = order.FirePosition;
		return order.HasFirePosition;
	}

	bool ComputeFiringPosition(Transform drone, RedUnitInfo target, out Vector3 best)
	{
		best = drone.position;
		NavMeshAgent agent = drone.GetComponent<NavMeshAgent>();
		float baseOffset = agent ? agent.baseOffset : 1f;

		Vector3 targetPos = target.Position;
		Vector3 toTarget = Vector3.ProjectOnPlane(targetPos - drone.position, Vector3.up);

		// Contre un drone déjà à portée et dégagé : on ne bouge pas (un drone vert ne vise pas en anticipant).
		if (target.IsDrone && toTarget.magnitude <= m_Tuning.EngageRange)
		{
			Vector3 aim = GetDroneAimPoint(drone, target.Transform);
			if (HasLineOfFire(drone, target.Transform, aim)) { best = drone.position; return true; }
		}

		float ringRadius = target.IsDrone ? m_Tuning.PreferredFiringDistance : m_Tuning.ContactAssaultDistance;
		var candidates = new List<(Vector3 pos, float cost)>();

		// Point dans l'axe drone → cible, puis couronne autour de la cible
		Vector3 approachDir = toTarget.sqrMagnitude > 0.01f ? -toTarget.normalized : Vector3.forward;
		AddCandidate(candidates, drone, target, targetPos + approachDir * ringRadius, baseOffset);
		int n = m_Tuning.FiringPositionCandidates;
		for (int i = 0; i < n; i++)
		{
			Vector3 dir = Quaternion.AngleAxis(360f * i / n, Vector3.up) * approachDir;
			AddCandidate(candidates, drone, target, targetPos + dir * ringRadius, baseOffset);
		}

		// On vérifie l'accessibilité du meilleur candidat (chemin complet sur le NavMesh), puis des suivants
		var path = new NavMeshPath();
		foreach (var c in candidates.OrderBy(c => c.cost).Take(4))
		{
			if (!agent || (agent.CalculatePath(c.pos, path) && path.status == NavMeshPathStatus.PathComplete))
			{
				best = c.pos;
				return true;
			}
		}
		return false;
	}

	void AddCandidate(List<(Vector3, float)> candidates, Transform drone, RedUnitInfo target, Vector3 point, float baseOffset)
	{
		if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
		Vector3 p = hit.position;

		float cost = Vector3.Distance(drone.position, p);

		if (!target.IsDrone)
		{
			cost += m_Tuning.HeightCostPerMeter * Mathf.Abs(p.y - target.Position.y); // même niveau de terrasse
			// Assaut au contact : hors du rayon minimal, la tourelle peut nous tirer dessus
			if (Vector3.ProjectOnPlane(p - target.Position, Vector3.up).magnitude >= m_Tuning.TurretMinRadius) cost += 15f;
		}

		Vector3 origin = p + Vector3.up * baseOffset;
		if (!RedBallistics.HasLineOfFire(origin, drone, target.Position, target.Transform, ArmyTag, m_Tuning, m_ObstacleMask))
			cost += m_Tuning.NoLineOfFireCost;

		if (Perception.IsInEnemyGrenadeZone(p, m_Tuning.GrenadeDodgeMargin, out _)) cost += m_Tuning.GrenadeZoneCost;

		foreach (var pair in m_DroneOrders)
			if (pair.Key != drone && pair.Value.HasFirePosition && Vector3.Distance(pair.Value.FirePosition, p) < 2f)
				cost += m_Tuning.CrowdingCost;

		candidates.Add((p, cost));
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

	#region Artillerie

	/// <summary>
	/// Solution de tir d'une tourelle (IA utilitaire) : le point d'impact qui maximise les dégâts attendus,
	/// en tenant compte de la chance de toucher (tourelle : certaine, drone : faible) et des dégâts déjà engagés.
	/// </summary>
	public bool GetTurretFireSolution(Transform turret, out Transform target, out Vector3 aimPoint)
	{
		target = null;
		aimPoint = turret.position;
		float bestValue = 0.01f;
		float minR = m_Tuning.TurretMinRadius, maxR = m_Tuning.TurretMaxRadius;

		Transform fallbackTarget = null;
		Vector3 fallbackPoint = turret.position;
		float fallbackValue = float.NegativeInfinity;

		foreach (RedUnitInfo candidate in Perception.AllEnemies)
		{
			Vector3 point = PredictGrenadeAimPoint(candidate);
			float d = Vector3.Distance(turret.position, point);
			if (d <= minR || d >= maxR) continue;

			float value = 0f, rawValue = 0f;
			foreach (RedUnitInfo u in Perception.AllEnemies)
			{
				if (Vector3.Distance(u.Position, point) >= m_Tuning.GrenadeDamageRadius) continue;
				float chance = GrenadeHitChance(u);
				value += chance * Mathf.Min(m_Tuning.GrenadeDamage, Mathf.Max(0f, EffectiveHealth(u)));
				rawValue += chance * m_Tuning.GrenadeDamage;
			}

			if (value > bestValue) { bestValue = value; target = candidate.Transform; aimPoint = point; }
			if (rawValue > fallbackValue) { fallbackValue = rawValue; fallbackTarget = candidate.Transform; fallbackPoint = point; }
		}

		if (!target && fallbackTarget) { target = fallbackTarget; aimPoint = fallbackPoint; } // tout est condamné : on tire quand même
		return target != null;
	}

	/// <summary>Position prévue d'une unité à l'impact (extrapolation courte pour un drone, ses changements de cap étant imprévisibles).</summary>
	public Vector3 PredictGrenadeAimPoint(RedUnitInfo unit)
	{
		if (!unit.IsDrone) return unit.Position;
		return unit.Position + Vector3.ProjectOnPlane(unit.Velocity, Vector3.up) * m_Tuning.TurretDronePredictionHorizon;
	}

	public Vector3 RefreshTurretAimPoint(Transform target, Vector3 previousAim)
	{
		RedUnitInfo info = Perception.Find(target);
		return info != null ? PredictGrenadeAimPoint(info) : previousAim;
	}

	/// <summary>Réserve l'impact pendant la rotation de la tourelle, pour que les autres tourelles ne visent pas la même unité.</summary>
	public void ReserveGrenade(Transform turret, Vector3 point, float rotationDuration)
	{
		m_PlannedGrenades.RemoveAll(g => g.Owner == turret);
		m_PlannedGrenades.Add(new PlannedImpact { Owner = turret, Point = point, Time = Time.time + rotationDuration + m_Tuning.GrenadeTravelDuration });
	}

	public void RegisterGrenadeShot(Transform turret, Vector3 point)
	{
		Count("grenade_shot");
		m_PlannedGrenades.RemoveAll(g => g.Owner == turret);
		// Propriétaire null : la grenade est partie, la réservation suivante de la tourelle ne l'efface pas
		m_PlannedGrenades.Add(new PlannedImpact { Owner = null, Point = point, Time = Time.time + m_Tuning.GrenadeTravelDuration });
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
		Debug.Log($"[RED {(int)Timer.Value}s] phase={Phase} rouges={Perception.AllyDrones.Count}D/{Perception.AllyTurrets.Count}T " +
		          $"verts={Perception.EnemyDrones.Count}D/{Perception.EnemyTurrets.Count}T | {counters}");
	}

	#endregion
}
