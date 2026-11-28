using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Chef d'état-major rouge, partie tactique : dégâts déjà engagés (projectiles réellement en vol), visée et ligne de tir,
/// positions de tir, esquive des grenades, pas défensif et artillerie.
/// </summary>
public partial class ArmyManagerRed
{
	#region Dégâts engagés (projectiles réellement en vol)

	/// <summary>Grenade rouge réservée (pendant la rotation du mortier) ou en vol (reliée à son projectile).</summary>
	class PlannedImpact
	{
		public Object Owner;
		public Vector3 Point;
		public float Time;      // heure limite (impact prévu)
		public bool InFlight;   // tirée (sinon simple réservation)
		public bool Linked;     // projectile réel retrouvé
		public Rocket Rocket;
	}

	/// <summary>Salve de missiles rouges en vol vers une cible (reliée à ses missiles).</summary>
	class PendingMissileDamage
	{
		public Transform Target;
		public float DamagePerMissile;
		public float Expiry;    // arrivée prévue + marge : un missile qui a dépassé la cible l'a ratée
		public readonly List<Missile> Missiles = new List<Missile>();
	}

	readonly List<PlannedImpact> m_PlannedGrenades = new List<PlannedImpact>();
	readonly List<PendingMissileDamage> m_PendingMissiles = new List<PendingMissileDamage>();
	readonly HashSet<Rocket> m_TrackedRockets = new HashSet<Rocket>();
	readonly HashSet<Missile> m_TrackedMissiles = new HashSet<Missile>();

	/// <summary>
	/// Oublie les dégâts engagés dès que le projectile a disparu (impact ou destruction) ou que son heure d'arrivée
	/// est passée : une cible qui a survécu redevient éligible.
	/// </summary>
	void PurgeExpiredCommitments()
	{
		float now = Time.time;
		m_PlannedGrenades.RemoveAll(g => g.Time < now || (g.InFlight && g.Linked && g.Rocket == null));
		m_PendingMissiles.RemoveAll(m => m.Target == null || m.Expiry < now
		                                 || (m.Missiles.Count > 0 && m.Missiles.TrueForAll(x => x == null)));
		m_TrackedRockets.RemoveWhere(r => r == null);
		m_TrackedMissiles.RemoveWhere(x => x == null);
	}

	/// <summary>Projectiles rouges qui viennent d'apparaître près du tireur (tirés à cette frame), pas encore suivis.</summary>
	List<T> FindNewOwnProjectiles<T>(Vector3 shooterPos, float radius, HashSet<T> tracked) where T : Component
	{
		var found = new List<T>();
		foreach (T p in FindObjectsByType<T>(FindObjectsSortMode.None))
			if (p.CompareTag(ArmyTag) && !tracked.Contains(p) && Vector3.Distance(p.transform.position, shooterPos) < radius)
			{
				found.Add(p);
				tracked.Add(p);
			}
		return found;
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

	/// <summary>
	/// Dégâts attendus des projectiles rouges déjà tirés ou réservés sur cette unité.
	/// <paramref name="ignoreReservationOf"/> : ne pas compter la réservation (non tirée) de ce mortier.
	/// </summary>
	public float PendingDamage(RedUnitInfo unit, Object ignoreReservationOf = null)
	{
		float damage = 0f;
		foreach (var g in m_PlannedGrenades)
		{
			if (!g.InFlight && ignoreReservationOf != null && g.Owner == ignoreReservationOf) continue;
			if (Vector3.Distance(g.Point, unit.Position) < m_Tuning.GrenadeDamageRadius)
				damage += m_Tuning.GrenadeDamage * GrenadeHitChance(unit);
		}

		foreach (var m in m_PendingMissiles)
		{
			if (m.Target != unit.Transform) continue;
			int missilesInFlight = m.Missiles.Count > 0 ? m.Missiles.Count(x => x != null) : m_Tuning.MissilesPerSalvo;
			damage += m.DamagePerMissile * missilesInFlight;
		}
		return damage;
	}

	/// <summary>PV encore utiles à retirer : PV actuels moins les dégâts déjà en route.</summary>
	public float EffectiveHealth(RedUnitInfo unit, Object ignoreReservationOf = null) => unit.Health - PendingDamage(unit, ignoreReservationOf);

	public bool IsDoomed(Transform target)
	{
		RedUnitInfo info = Perception.Find(target);
		return info != null && EffectiveHealth(info) <= 0f;
	}

	#endregion

	#region Drones : visée et tir

	/// <summary>Point d'interception du missile sur la cible : on anticipe le déplacement d'un drone vert.</summary>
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

	public float MaxFireRange(Transform target) => IsDroneTarget(target) ? m_Tuning.MaxFireRangeVsDrone : m_Tuning.MaxFireRangeVsTurret;

	/// <summary>
	/// Fin de l'approche : contre une tourelle, être sous son rayon minimal avec une ligne de tir dégagée ;
	/// contre un drone, être assez près avec une ligne de tir dégagée.
	/// </summary>
	public bool IsInShootingPosition(Transform drone, Transform target)
	{
		RedUnitInfo info = Perception.Find(target);
		if (info == null) return false;

		float distance = RedTaskUtility.HorizontalDistance(drone.position, info.Position);
		// Contre une tourelle : 20 cm de marge sous son rayon minimal (imprécision de l'arrêt de l'agent)
		float maxDistance = info.IsDrone ? m_Tuning.EngageDistanceVsDrone : m_Tuning.TurretMinRadius - 0.2f;
		return distance <= maxDistance && HasLineOfFire(drone, target, GetDroneAimPoint(drone, target));
	}

	/// <summary>
	/// Enregistre une salve qui vient de partir (à appeler juste après Drone.Shoot) : ses dégâts comptent tant que ses
	/// missiles existent, et au plus jusqu'à leur arrivée prévue.
	/// </summary>
	public void RegisterDroneSalvo(Transform shooter, Transform target)
	{
		Count("salvo");
		RedUnitInfo info = Perception.Find(target);
		if (info == null) return;

		Count(info.IsDrone ? "salvo_vs_drone" : "salvo_vs_turret");
		float distance = Vector3.Distance(shooter.position, info.Position);
		float flightTime = RedBallistics.MissileFlightTime(distance, m_Tuning);
		var salvo = new PendingMissileDamage
		{
			Target = target,
			DamagePerMissile = m_Tuning.MissileDamage * MissileHitChance(info),
			Expiry = Time.time + flightTime + 0.3f,
		};
		salvo.Missiles.AddRange(FindNewOwnProjectiles(shooter.position, 2f, m_TrackedMissiles));
		m_PendingMissiles.Add(salvo);
	}

	#endregion

	#region Drones : positions de tir

	/// <summary>
	/// Position d'où le drone doit tirer. Contre une tourelle : la position réservée à son pied.
	/// Contre un drone : sur place s'il est déjà en position de tir, sinon une position à distance préférée.
	/// </summary>
	public bool GetFiringPosition(Transform drone, Transform target, out Vector3 position)
	{
		DroneOrder order = GetOrder(drone);
		position = drone.position;
		RedUnitInfo targetInfo = Perception.Find(target);
		if (targetInfo == null) return false;

		if (!targetInfo.IsDrone)
		{
			position = order.FirePosition;
			return order.HasFirePosition && order.FirePositionTarget == target;
		}

		bool positionUnsafe = order.HasFirePosition && Perception.IsInEnemyGrenadeZone(order.FirePosition, m_Tuning.GrenadeDodgeMargin, out _);
		if (order.HasFirePosition && order.FirePositionTarget == target && Time.time < order.NextFirePositionTime && !positionUnsafe)
		{
			position = order.FirePosition;
			return true;
		}

		order.HasFirePosition = ComputeFiringPositionVsDrone(drone, targetInfo, out order.FirePosition);
		order.FirePositionTarget = target;
		order.NextFirePositionTime = Time.time + m_Tuning.RetargetPeriod;
		position = order.FirePosition;
		return order.HasFirePosition;
	}

	bool ComputeFiringPositionVsDrone(Transform drone, RedUnitInfo target, out Vector3 best)
	{
		best = drone.position;
		if (IsInShootingPosition(drone, target.Transform)) return true;

		NavMeshAgent agent = drone.GetComponent<NavMeshAgent>();
		float baseOffset = agent ? agent.baseOffset : 1f;
		Vector3 targetPos = target.Position;
		Vector3 toTarget = Vector3.ProjectOnPlane(targetPos - drone.position, Vector3.up);

		// Point dans l'axe drone → cible, puis couronne autour de la cible
		var candidates = new List<(Vector3 pos, float cost)>();
		Vector3 approachDir = toTarget.sqrMagnitude > 0.01f ? -toTarget.normalized : Vector3.forward;
		AddDroneFiringCandidate(candidates, drone, target, targetPos + approachDir * m_Tuning.PreferredFiringDistance, baseOffset);
		int n = m_Tuning.FiringPositionCandidates;
		for (int i = 0; i < n; i++)
		{
			Vector3 dir = Quaternion.AngleAxis(360f * i / n, Vector3.up) * approachDir;
			AddDroneFiringCandidate(candidates, drone, target, targetPos + dir * m_Tuning.PreferredFiringDistance, baseOffset);
		}

		foreach (var c in candidates.OrderBy(c => c.cost).Take(4))
		{
			if (!agent || (agent.CalculatePath(c.pos, PathBuffer) && PathBuffer.status == NavMeshPathStatus.PathComplete))
			{
				best = c.pos;
				return true;
			}
		}
		return false;
	}

	void AddDroneFiringCandidate(List<(Vector3, float)> candidates, Transform drone, RedUnitInfo target, Vector3 point, float baseOffset)
	{
		if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
		Vector3 p = hit.position;

		float cost = Vector3.Distance(drone.position, p);
		if (!RedBallistics.HasLineOfFire(p + Vector3.up * baseOffset, drone, target.Position, target.Transform, ArmyTag, m_Tuning, m_ObstacleMask))
			cost += m_Tuning.NoLineOfFireCost;
		if (Perception.IsInEnemyGrenadeZone(p, m_Tuning.GrenadeDodgeMargin, out _)) cost += m_Tuning.GrenadeZoneCost;

		foreach (var pair in m_DroneOrders)
			if (pair.Key != drone && pair.Value.HasFirePosition && Vector3.Distance(pair.Value.FirePosition, p) < 2f)
				cost += m_Tuning.CrowdingCost;

		candidates.Add((p, cost));
	}

	#endregion

	#region Drones : esquive des grenades et pas défensif

	/// <summary>Vrai si une grenade verte en vol va tomber près du drone.</summary>
	public bool IsInGrenadeDanger(Transform drone) =>
		Perception.IsInEnemyGrenadeZone(drone.position, m_Tuning.GrenadeDodgeMargin, out _);

	/// <summary>
	/// Point de fuite sur le NavMesh : on teste plusieurs directions atteignables en ligne droite (pas de mur ni de bord de
	/// terrasse) et on garde la moins coûteuse dont le point d'arrêt est hors de toutes les zones d'impact.
	/// </summary>
	public bool ComputeGrenadeEscapePoint(Transform drone, Vector3 velocity, out Vector3 destination)
	{
		destination = drone.position;
		float margin = m_Tuning.GrenadeDodgeMargin;
		if (!Perception.IsInEnemyGrenadeZone(drone.position, margin, out RedGrenadeInfo grenade)) return false;
		Count("dodge_grenade");

		Vector3 navPos = NavMesh.SamplePosition(drone.position, out NavMeshHit h, 3f, NavMesh.AllAreas) ? h.position : drone.position;
		Vector3 away = Vector3.ProjectOnPlane(drone.position - grenade.ImpactPoint, Vector3.up);
		float escape = Mathf.Max(3f, m_Tuning.GrenadeDamageRadius + margin - away.magnitude + m_Tuning.FleeExtraDistance);
		Vector3 awayDir = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.ProjectOnPlane(drone.forward, Vector3.up).normalized;

		var directions = new List<(Vector3 dir, float distance)> { (awayDir, escape) };
		for (int i = 1; i < m_Tuning.EvadeDirections; i++)
			directions.Add((Quaternion.AngleAxis(360f * i / m_Tuning.EvadeDirections, Vector3.up) * awayDir, escape + 2f));

		Vector3 velocityDir = Vector3.ProjectOnPlane(velocity, Vector3.up);
		float bestCost = float.PositiveInfinity;
		bool found = false;
		foreach (var (dir, distance) in directions)
		{
			if (!TryStraightMove(navPos, dir, distance, out Vector3 end, out float travel)) continue;
			Vector3 stopPoint = navPos + dir * travel;

			float cost = travel / m_Tuning.DroneSpeed;
			if (travel < distance - 0.1f) cost += 2f;                                     // bloqué avant la distance voulue
			if (Perception.IsInEnemyGrenadeZone(stopPoint, margin, out _)) cost += 100f;  // doit sortir de toutes les zones
			if (velocityDir.sqrMagnitude > 1f) cost += 0.5f * Vector3.Angle(velocityDir, dir) / 180f; // garder sa lancée

			if (cost < bestCost) { bestCost = cost; destination = end; found = true; }
		}
		return found;
	}

	/// <summary>
	/// Court déplacement défensif pendant le rechargement face aux drones verts : un pas de côté par rapport au drone vert
	/// le plus proche (un drone vert vise la position actuelle de sa cible, sans anticiper).
	/// </summary>
	public bool ComputeDefensiveStep(Transform drone, out Vector3 destination)
	{
		destination = drone.position;
		RedUnitInfo nearest = Perception.EnemyDrones
			.Where(e => Vector3.Distance(e.Position, drone.position) < m_Tuning.DefensiveStepTriggerRange)
			.OrderBy(e => Vector3.Distance(e.Position, drone.position)).FirstOrDefault();
		if (nearest == null) return false;

		Vector3 navPos = NavMesh.SamplePosition(drone.position, out NavMeshHit h, 3f, NavMesh.AllAreas) ? h.position : drone.position;
		Vector3 toEnemy = Vector3.ProjectOnPlane(nearest.Position - drone.position, Vector3.up).normalized;
		Vector3 side = Vector3.Cross(Vector3.up, toEnemy) * (Random.value < 0.5f ? 1f : -1f);

		foreach (Vector3 dir in new[] { side, -side })
		{
			if (!TryStraightMove(navPos, dir, m_Tuning.DefensiveStepDistance, out Vector3 end, out float travel)) continue;
			if (travel < m_Tuning.DefensiveStepDistance * 0.5f) continue;
			if (Perception.IsInEnemyGrenadeZone(navPos + dir * travel, m_Tuning.GrenadeDodgeMargin, out _)) continue;

			destination = end;
			Count("defensive_step");
			return true;
		}
		return false;
	}

	/// <summary>
	/// Déplacement en ligne droite sur le NavMesh. L'agent s'arrête à 6 m de sa destination (Annexe A) : on vise donc
	/// 6 m plus loin, et on renvoie la distance réellement parcourue avant l'arrêt.
	/// </summary>
	bool TryStraightMove(Vector3 navPos, Vector3 dir, float distance, out Vector3 destination, out float travel)
	{
		float arrive = m_Tuning.DroneArriveDistance;
		destination = navPos + dir * (distance + arrive);
		if (NavMesh.Raycast(navPos, destination, out NavMeshHit hit, NavMesh.AllAreas)) destination = hit.position;
		travel = Mathf.Max(0f, Vector3.Distance(navPos, destination) - arrive);
		return travel > 0.1f;
	}

	#endregion

	#region Artillerie

	/// <summary>
	/// Point d'impact d'un mortier (pas seulement un ennemi), par ordre de priorité :
	/// 1. ouverture (première grenade) au milieu de la paire de tourelles vertes assez proches ;
	/// 2. tourelles réservées à l'artillerie (inaccessibles aux drones) ;
	/// 3. autres tourelles à portée ;
	/// 4. drones verts (de préférence groupés et immobiles), seulement si aucune tourelle à portée ne réclame de tir.
	/// La réservation de ce mortier n'est pas comptée, pour qu'il puisse réévaluer son propre tir juste avant le lancement.
	/// </summary>
	public bool GetTurretFireSolution(Transform mortar, out Transform target, out Vector3 aimPoint)
	{
		target = null;
		aimPoint = mortar.position;

		if (!m_MortarsThatOpened.Contains(mortar) && m_HasOpening && m_OpeningA && m_OpeningB && IsInMortarRange(mortar, m_OpeningPoint))
		{
			target = m_OpeningA;
			aimPoint = m_OpeningPoint;
			return true;
		}

		if (BestTurretShot(mortar, mortarOnlyClass: true, out target, out aimPoint)) return true;
		if (BestTurretShot(mortar, mortarOnlyClass: false, out target, out aimPoint)) return true;
		return BestDroneShot(mortar, out target, out aimPoint);
	}

	bool IsInMortarRange(Transform mortar, Vector3 point)
	{
		float d = Vector3.Distance(mortar.position, point);
		return d > m_Tuning.TurretMinRadius && d < m_Tuning.TurretMaxRadius;
	}

	/// <summary>Meilleure tourelle de la classe demandée qui réclame encore des tirs ; l'explosion peut toucher les voisines.</summary>
	bool BestTurretShot(Transform mortar, bool mortarOnlyClass, out Transform target, out Vector3 aimPoint)
	{
		target = null;
		aimPoint = mortar.position;
		float bestValue = 0f;

		foreach (RedUnitInfo turret in Perception.EnemyTurrets)
		{
			if (IsMortarOnly(turret.Transform) != mortarOnlyClass) continue;
			if (!IsInMortarRange(mortar, turret.Position)) continue;
			float usefulHealth = EffectiveHealth(turret, mortar);
			if (usefulHealth <= 0f) continue; // ne réclame plus de tir

			float value = 0f;
			foreach (RedUnitInfo other in Perception.EnemyTurrets)
				if (Vector3.Distance(other.Position, turret.Position) < m_Tuning.GrenadeDamageRadius)
					value += Mathf.Min(m_Tuning.GrenadeDamage, Mathf.Max(0f, EffectiveHealth(other, mortar)));
			value += 0.01f * (turret.MaxHealth - usefulHealth); // à valeur égale, finir la plus abîmée

			if (value > bestValue) { bestValue = value; target = turret.Transform; aimPoint = turret.Position; }
		}
		return target != null;
	}

	/// <summary>Point qui maximise les dégâts attendus sur les drones verts : les groupes immobiles sont favorisés.</summary>
	bool BestDroneShot(Transform mortar, out Transform target, out Vector3 aimPoint)
	{
		target = null;
		aimPoint = mortar.position;
		float bestValue = 0.01f;

		foreach (RedUnitInfo candidate in Perception.EnemyDrones)
		{
			Vector3 point = PredictGrenadeAimPoint(candidate);
			if (!IsInMortarRange(mortar, point)) continue;

			float value = 0f;
			foreach (RedUnitInfo u in Perception.EnemyDrones)
				if (Vector3.Distance(u.Position, point) < m_Tuning.GrenadeDamageRadius)
					value += GrenadeHitChance(u) * Mathf.Min(m_Tuning.GrenadeDamage, Mathf.Max(0f, EffectiveHealth(u, mortar)));

			if (value > bestValue) { bestValue = value; target = candidate.Transform; aimPoint = point; }
		}
		return target != null;
	}

	/// <summary>Position prévue d'une unité à l'impact (extrapolation courte pour un drone, ses changements de cap étant imprévisibles).</summary>
	Vector3 PredictGrenadeAimPoint(RedUnitInfo unit)
	{
		if (!unit.IsDrone) return unit.Position;
		return unit.Position + Vector3.ProjectOnPlane(unit.Velocity, Vector3.up) * m_Tuning.TurretDronePredictionHorizon;
	}

	/// <summary>
	/// Vérification au moment du tir : la cible vit encore, et l'explosion toucherait au moins une unité ennemie que les
	/// projectiles déjà en vol ne suffisent pas à détruire.
	/// </summary>
	public bool IsGrenadeShotStillUseful(Transform mortar, Transform target, Vector3 point)
	{
		if (!target || Perception.Find(target) == null) return false;
		foreach (RedUnitInfo u in Perception.AllEnemies)
			if (Vector3.Distance(u.Position, point) < m_Tuning.GrenadeDamageRadius && EffectiveHealth(u, mortar) > 0f)
				return true;
		return false;
	}

	/// <summary>Réserve l'impact pendant la rotation du mortier, pour que les autres ne gaspillent pas leurs grenades sur la même cible.</summary>
	public void ReserveGrenade(Transform mortar, Vector3 point, float rotationDuration)
	{
		CancelGrenadeReservation(mortar);
		m_PlannedGrenades.Add(new PlannedImpact { Owner = mortar, Point = point, Time = Time.time + rotationDuration + m_Tuning.GrenadeTravelDuration });
	}

	/// <summary>Libère la réservation d'un mortier qui renonce à tirer.</summary>
	public void CancelGrenadeReservation(Transform mortar) => m_PlannedGrenades.RemoveAll(g => g.Owner == mortar && !g.InFlight);

	/// <summary>
	/// Enregistre une grenade qui vient de partir (à appeler juste après Turret.Shoot). Elle est reliée à son projectile :
	/// si celui-ci disparaît, ses dégâts ne sont plus comptés et une cible survivante redevient éligible.
	/// </summary>
	public void RegisterGrenadeShot(Transform mortar, Vector3 point)
	{
		Count("grenade_shot");
		if (!m_MortarsThatOpened.Contains(mortar) && m_HasOpening && Vector3.Distance(point, m_OpeningPoint) < 0.1f) Count("grenade_opening");
		m_MortarsThatOpened.Add(mortar);
		CancelGrenadeReservation(mortar);

		Rocket rocket = FindNewOwnProjectiles(mortar.position, 4f, m_TrackedRockets).FirstOrDefault();
		m_PlannedGrenades.Add(new PlannedImpact
		{
			Owner = mortar,
			Point = point,
			Time = Time.time + m_Tuning.GrenadeTravelDuration + 0.2f,
			InFlight = true,
			Linked = rocket != null,
			Rocket = rocket,
		});
	}

	#endregion
}
