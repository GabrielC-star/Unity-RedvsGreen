using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Stratégie de l'armée rouge : à qui tirent les drones et les mortiers.
///
/// Drones : priorité aux tourelles. Chaque drone choisit la tourelle verte accessible qu'il peut atteindre le plus vite
/// (temps de trajet sur le NavMesh) vers une position de tir libre, au pied de la tourelle. Les drones se répartissent donc
/// d'eux-mêmes quand les positions d'une tourelle sont prises. Les tourelles inaccessibles (TurretGreen (6)) sont laissées
/// aux mortiers. Les drones ne chassent les drones verts que lorsqu'aucune tourelle n'est accessible.
///
/// Mortiers : ouverture puis priorité ciblée. La première grenade de chaque mortier vise le milieu de deux tourelles
/// centrales assez proches pour partager l'explosion. Ensuite : les tourelles réservées aux mortiers, puis les autres
/// tourelles à portée, et les drones verts seulement quand aucune tourelle à portée ne réclame de tir.
/// </summary>
public partial class ArmyManagerRed
{
	/// <summary>Accès des drones à une tourelle verte, calculé au début de la bataille.</summary>
	class TurretAccess
	{
		public readonly List<Vector3> Slots = new List<Vector3>();
		public bool MortarOnly;
	}

	readonly Dictionary<Transform, TurretAccess> m_TurretAccess = new Dictionary<Transform, TurretAccess>();
	// Créé à la première utilisation : Unity interdit de construire un NavMeshPath dans l'initialiseur d'un champ de MonoBehaviour
	NavMeshPath m_PathBuffer;
	NavMeshPath PathBuffer => m_PathBuffer ??= new NavMeshPath();

	// Ouverture des mortiers
	bool m_HasOpening;
	Transform m_OpeningA, m_OpeningB;
	Vector3 m_OpeningPoint;
	readonly HashSet<Transform> m_MortarsThatOpened = new HashSet<Transform>();

	#region Analyse du champ de bataille

	/// <summary>
	/// Au début de la bataille : positions de tir de chaque tourelle verte (accessibles, au même niveau, sous son rayon
	/// minimal, avec ligne de tir), tourelles réservées aux mortiers, et paire de tourelles centrales pour l'ouverture.
	/// </summary>
	void AnalyseBattlefield()
	{
		m_TurretAccess.Clear();
		RedUnitInfo referenceDrone = Perception.AllyDrones.FirstOrDefault();
		var forcedNames = new HashSet<string>(m_Tuning.MortarOnlyTurretNames.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0));

		foreach (RedUnitInfo turret in Perception.EnemyTurrets)
		{
			var access = new TurretAccess { MortarOnly = forcedNames.Contains(turret.Transform.name) };
			if (!access.MortarOnly && referenceDrone != null) ComputeTurretSlots(turret, referenceDrone, access.Slots);
			if (access.Slots.Count == 0) access.MortarOnly = true;
			m_TurretAccess[turret.Transform] = access;
		}

		ChooseOpeningPair();

		string accessible = string.Join(", ", m_TurretAccess.Where(p => !p.Value.MortarOnly).Select(p => $"{p.Key.name} ({p.Value.Slots.Count} pos.)"));
		string mortarOnly = string.Join(", ", m_TurretAccess.Where(p => p.Value.MortarOnly).Select(p => p.Key.name));
		Debug.Log($"[RED] tourelles accessibles aux drones : {accessible}");
		Debug.Log($"[RED] tourelles laissées aux mortiers : {mortarOnly}");
		Debug.Log(m_HasOpening
			? $"[RED] ouverture des mortiers : milieu de {m_OpeningA.name} et {m_OpeningB.name} ({m_OpeningPoint})"
			: "[RED] ouverture des mortiers : aucune paire de tourelles assez proches");
	}

	void ComputeTurretSlots(RedUnitInfo turret, RedUnitInfo referenceDrone, List<Vector3> slots)
	{
		float baseOffset = referenceDrone.Agent ? referenceDrone.Agent.baseOffset : 1f;
		Vector3 turretPos = turret.Position;

		foreach (float radius in m_Tuning.TurretSlotRadii)
		{
			for (int i = 0; i < m_Tuning.TurretSlotAngles; i++)
			{
				Vector3 dir = Quaternion.AngleAxis(360f * i / m_Tuning.TurretSlotAngles, Vector3.up) * Vector3.forward;
				if (!NavMesh.SamplePosition(turretPos + dir * radius, out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
				Vector3 slot = hit.position;

				if (Mathf.Abs(slot.y - turretPos.y) > m_Tuning.MaxSlotHeightDifference) continue;               // même terrasse
				if (RedTaskUtility.HorizontalDistance(slot, turretPos) >= m_Tuning.TurretMinRadius) continue;    // sous son rayon minimal
				if (slots.Any(s => Vector3.Distance(s, slot) < m_Tuning.SlotSpacing)) continue;                  // positions distinctes
				if (!referenceDrone.Agent.CalculatePath(slot, PathBuffer) || PathBuffer.status != NavMeshPathStatus.PathComplete) continue;
				if (!RedBallistics.HasLineOfFire(slot + Vector3.up * baseOffset, null, turretPos, turret.Transform, ArmyTag, m_Tuning, m_ObstacleMask)) continue;

				slots.Add(slot);
			}
		}
	}

	/// <summary>Paire de tourelles vertes assez proches pour partager une explosion, la plus proche du centre de la carte.</summary>
	void ChooseOpeningPair()
	{
		m_HasOpening = false;
		float best = float.PositiveInfinity;
		var turrets = Perception.EnemyTurrets;

		for (int i = 0; i < turrets.Count; i++)
		for (int j = i + 1; j < turrets.Count; j++)
		{
			if (Vector3.Distance(turrets[i].Position, turrets[j].Position) > m_Tuning.OpeningPairMaxDistance) continue;
			Vector3 middle = (turrets[i].Position + turrets[j].Position) * 0.5f;
			float distanceToCenter = Vector3.ProjectOnPlane(middle, Vector3.up).magnitude;
			if (distanceToCenter >= best) continue;

			best = distanceToCenter;
			m_HasOpening = true;
			m_OpeningA = turrets[i].Transform;
			m_OpeningB = turrets[j].Transform;
			m_OpeningPoint = middle;
		}
	}

	bool IsMortarOnly(Transform turret) => !m_TurretAccess.TryGetValue(turret, out TurretAccess a) || a.MortarOnly;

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
			order.Target = ChooseTurretToAssault(drone, order, targetLost ? null : previous);
			if (order.Target) Count("target_turret");
			else
			{
				order.Target = ChooseDroneToHunt(drone, targetLost ? null : previous);
				if (order.Target) Count("target_drone");
			}
			order.NextRetargetTime = Time.time + m_Tuning.RetargetPeriod * Random.Range(0.8f, 1.2f); // désynchronise les drones
			if (order.Target != previous) order.NextFirePositionTime = 0f;
		}
		return order.Target;
	}

	/// <summary>
	/// Tourelle accessible la plus rapide à atteindre (temps de trajet sur le NavMesh) vers une position de tir libre.
	/// Réserve cette position pour le drone. Renvoie null si aucune tourelle n'est accessible.
	/// </summary>
	Transform ChooseTurretToAssault(Transform drone, DroneOrder order, Transform current)
	{
		RedUnitInfo me = Perception.Find(drone);
		if (me == null || !me.Agent) return null;

		Transform bestTurret = null;
		Vector3 bestSlot = Vector3.zero;
		float bestTime = float.PositiveInfinity;

		foreach (RedUnitInfo turret in Perception.EnemyTurrets)
		{
			if (!m_TurretAccess.TryGetValue(turret.Transform, out TurretAccess access) || access.MortarOnly) continue;
			if (EffectiveHealth(turret) <= 0f) continue; // déjà condamnée par les tirs en vol

			// Les deux positions libres les plus proches à vol d'oiseau, puis le vrai temps de trajet
			var freeSlots = access.Slots.Where(s => IsSlotFree(s, drone)).OrderBy(s => Vector3.Distance(s, drone.position)).Take(2);
			foreach (Vector3 slot in freeSlots)
			{
				if (!me.Agent.CalculatePath(slot, PathBuffer) || PathBuffer.status != NavMeshPathStatus.PathComplete) continue;
				float time = PathLength(PathBuffer, drone.position) / m_Tuning.DroneSpeed;
				if (turret.Transform == current) time *= m_Tuning.CurrentTurretTravelFactor;

				if (time < bestTime) { bestTime = time; bestTurret = turret.Transform; bestSlot = slot; }
				break;
			}
		}

		if (bestTurret)
		{
			order.HasFirePosition = true;
			order.FirePosition = bestSlot;
			order.FirePositionTarget = bestTurret;
		}
		return bestTurret;
	}

	bool IsSlotFree(Vector3 slot, Transform exceptDrone)
	{
		foreach (var pair in m_DroneOrders)
			if (pair.Key != exceptDrone && pair.Key != null && pair.Value.HasFirePosition
			    && Vector3.Distance(pair.Value.FirePosition, slot) < m_Tuning.SlotSpacing * 0.9f)
				return false;
		return true;
	}

	static float PathLength(NavMeshPath path, Vector3 start)
	{
		float length = 0f;
		Vector3 previous = start;
		foreach (Vector3 corner in path.corners)
		{
			length += Vector3.Distance(previous, corner);
			previous = corner;
		}
		return length;
	}

	/// <summary>Chasse aux drones verts (seulement quand aucune tourelle n'est accessible) : tir concentré, proximité, anti-overkill.</summary>
	Transform ChooseDroneToHunt(Transform drone, Transform current)
	{
		Transform best = null, bestDoomed = null;
		float bestScore = float.NegativeInfinity, bestDoomedScore = float.NegativeInfinity;

		foreach (RedUnitInfo enemy in Perception.EnemyDrones)
		{
			float effectiveHealth = EffectiveHealth(enemy);
			float score = 1f - m_Tuning.DistancePenalty * Vector3.Distance(drone.position, enemy.Position);
			score += m_Tuning.WoundedBonus * (1f - Mathf.Clamp01(effectiveHealth / enemy.MaxHealth));

			int shooters = CountShooters(enemy.Transform, drone);
			if (shooters >= m_Tuning.MaxShootersOnDrone) score -= m_Tuning.OverFocusPenalty * (shooters - m_Tuning.MaxShootersOnDrone + 1);
			else if (shooters > 0) score += m_Tuning.FocusBonus;
			if (enemy.Transform == current) score += m_Tuning.StickBonus;

			if (effectiveHealth <= 0f)
			{
				if (score > bestDoomedScore) { bestDoomedScore = score; bestDoomed = enemy.Transform; }
			}
			else if (score > bestScore) { bestScore = score; best = enemy.Transform; }
		}
		// Si tout est déjà condamné par les tirs en vol, on garde quand même une cible (au cas où les tirs ratent).
		return best ? best : bestDoomed;
	}

	int CountShooters(Transform target, Transform exceptDrone)
	{
		int n = 0;
		foreach (var pair in m_DroneOrders)
			if (pair.Key != exceptDrone && pair.Key != null && pair.Value.Target == target) n++;
		return n;
	}

	#endregion

	#region Drones : positions de tir

	/// <summary>
	/// Position d'où le drone doit tirer. Contre une tourelle : la position réservée à son pied.
	/// Contre un drone : sur place s'il est à portée avec une ligne de tir dégagée, sinon à la distance préférée.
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
		NavMeshAgent agent = drone.GetComponent<NavMeshAgent>();
		float baseOffset = agent ? agent.baseOffset : 1f;

		Vector3 targetPos = target.Position;
		Vector3 toTarget = Vector3.ProjectOnPlane(targetPos - drone.position, Vector3.up);

		// Déjà à portée et dégagé : on ne bouge pas (un drone vert ne vise pas en anticipant)
		if (toTarget.magnitude <= m_Tuning.EngageRange && HasLineOfFire(drone, target.Transform, GetDroneAimPoint(drone, target.Transform)))
			return true;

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

		// Le meilleur candidat accessible (chemin complet sur le NavMesh)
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

	#region Mortiers

	/// <summary>
	/// Solution de tir d'un mortier, par ordre de priorité :
	/// 1. ouverture (première grenade) au milieu de la paire de tourelles centrales ;
	/// 2. tourelles réservées aux mortiers (inaccessibles aux drones) ;
	/// 3. autres tourelles à portée ;
	/// 4. drones verts, seulement si aucune tourelle à portée ne réclame de tir (toutes condamnées par les tirs en vol).
	/// </summary>
	public bool GetTurretFireSolution(Transform mortar, out Transform target, out Vector3 aimPoint)
	{
		target = null;
		aimPoint = mortar.position;

		if (!m_MortarsThatOpened.Contains(mortar) && m_HasOpening && m_OpeningA && m_OpeningB && IsInMortarRange(mortar, m_OpeningPoint))
		{
			target = m_OpeningA;
			aimPoint = m_OpeningPoint;
			Count("mortar_opening");
			return true;
		}

		if (BestTurretShot(mortar, mortarOnlyClass: true, out target, out aimPoint)) { Count("mortar_vs_mortarOnly"); return true; }
		if (BestTurretShot(mortar, mortarOnlyClass: false, out target, out aimPoint)) { Count("mortar_vs_turret"); return true; }
		if (BestDroneShot(mortar, out target, out aimPoint)) { Count("mortar_vs_drone"); return true; }

		// Tout est déjà condamné : on tire quand même sur la tourelle à portée la plus proche (au cas où les tirs ratent)
		RedUnitInfo fallback = Perception.EnemyTurrets.Where(t => IsInMortarRange(mortar, t.Position))
			.OrderBy(t => Vector3.Distance(mortar.position, t.Position)).FirstOrDefault();
		if (fallback == null) return false;
		target = fallback.Transform;
		aimPoint = fallback.Position;
		return true;
	}

	bool IsInMortarRange(Transform mortar, Vector3 point)
	{
		float d = Vector3.Distance(mortar.position, point);
		return d > m_Tuning.TurretMinRadius && d < m_Tuning.TurretMaxRadius;
	}

	/// <summary>Meilleure tourelle de la classe demandée qui réclame encore des tirs ; l'explosion peut toucher les tourelles voisines.</summary>
	bool BestTurretShot(Transform mortar, bool mortarOnlyClass, out Transform target, out Vector3 aimPoint)
	{
		target = null;
		aimPoint = mortar.position;
		float bestValue = 0f;

		foreach (RedUnitInfo turret in Perception.EnemyTurrets)
		{
			if (IsMortarOnly(turret.Transform) != mortarOnlyClass) continue;
			if (!IsInMortarRange(mortar, turret.Position)) continue;
			float effectiveHealth = EffectiveHealth(turret);
			if (effectiveHealth <= 0f) continue; // ne réclame plus de tir

			float value = 0f;
			foreach (RedUnitInfo other in Perception.EnemyTurrets)
				if (Vector3.Distance(other.Position, turret.Position) < m_Tuning.GrenadeDamageRadius)
					value += Mathf.Min(m_Tuning.GrenadeDamage, Mathf.Max(0f, EffectiveHealth(other)));
			value += 0.01f * (turret.MaxHealth - effectiveHealth); // à valeur égale, finir la plus abîmée

			if (value > bestValue) { bestValue = value; target = turret.Transform; aimPoint = turret.Position; }
		}
		return target != null;
	}

	/// <summary>Point d'impact qui maximise les dégâts attendus sur les drones verts (faible chance de toucher un drone qui bouge).</summary>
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
					value += GrenadeHitChance(u) * Mathf.Min(m_Tuning.GrenadeDamage, Mathf.Max(0f, EffectiveHealth(u)));

			if (value > bestValue) { bestValue = value; target = candidate.Transform; aimPoint = point; }
		}
		return target != null;
	}

	/// <summary>Position prévue d'une unité à l'impact (extrapolation courte pour un drone, ses changements de cap étant imprévisibles).</summary>
	public Vector3 PredictGrenadeAimPoint(RedUnitInfo unit)
	{
		if (!unit.IsDrone) return unit.Position;
		return unit.Position + Vector3.ProjectOnPlane(unit.Velocity, Vector3.up) * m_Tuning.TurretDronePredictionHorizon;
	}

	/// <summary>Au moment du tir, on réactualise la visée sur un drone ; un point fixe (tourelle, ouverture) est conservé.</summary>
	public Vector3 RefreshTurretAimPoint(Transform target, Vector3 previousAim)
	{
		RedUnitInfo info = Perception.Find(target);
		return info != null && info.IsDrone ? PredictGrenadeAimPoint(info) : previousAim;
	}

	/// <summary>Réserve l'impact pendant la rotation du mortier, pour que les autres ne gaspillent pas leurs grenades sur la même cible.</summary>
	public void ReserveGrenade(Transform mortar, Vector3 point, float rotationDuration)
	{
		m_PlannedGrenades.RemoveAll(g => g.Owner == mortar);
		m_PlannedGrenades.Add(new PlannedImpact { Owner = mortar, Point = point, Time = Time.time + rotationDuration + m_Tuning.GrenadeTravelDuration });
	}

	public void RegisterGrenadeShot(Transform mortar, Vector3 point)
	{
		Count("grenade_shot");
		m_MortarsThatOpened.Add(mortar);
		m_PlannedGrenades.RemoveAll(g => g.Owner == mortar);
		// Propriétaire null : la grenade est partie, la réservation suivante du mortier ne l'efface pas
		m_PlannedGrenades.Add(new PlannedImpact { Owner = null, Point = point, Time = Time.time + m_Tuning.GrenadeTravelDuration });
	}

	#endregion
}
