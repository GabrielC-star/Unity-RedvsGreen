using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Chef d'état-major de l'armée ROUGE. Il n'a pas d'arbre Behavior Designer propre : c'est un ensemble de règles C#
/// appelées par les tâches des drones et des tourelles. Il tient la liste des ennemis, les cibles attribuées aux drones,
/// les projectiles en vol et l'heure à laquelle chaque arme pourra retirer.
///
/// Ce fichier : cycle de vie, statistiques, analyse du terrain, rechargements et choix des cibles des drones.
/// ArmyManagerRedTactics.cs : dégâts engagés, visée, positions de tir, esquive et artillerie.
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

	/// <summary>Vrai une fois les unités enregistrées et le terrain analysé (le Golem attend ce signal).</summary>
	public bool IsReady { get; private set; }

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

	// ----- Accès des drones aux tourelles vertes (calculé au démarrage) -----
	class TurretAccess
	{
		public readonly List<Vector3> Slots = new List<Vector3>();
		public bool MortarOnly;
	}
	readonly Dictionary<Transform, TurretAccess> m_TurretAccess = new Dictionary<Transform, TurretAccess>();

	// ----- Ouverture de l'artillerie -----
	bool m_HasOpening;
	Transform m_OpeningA, m_OpeningB;
	Vector3 m_OpeningPoint;
	readonly HashSet<Transform> m_MortarsThatOpened = new HashSet<Transform>();

	// ----- Rechargements : heure à laquelle chaque arme pourra retirer -----
	readonly Dictionary<Transform, float> m_ReadyTime = new Dictionary<Transform, float>();

	// ----- Mémoires courtes -----
	readonly Dictionary<(Transform drone, Transform target), float> m_UnreachableUntil = new Dictionary<(Transform, Transform), float>();
	readonly List<(Vector3 position, float until)> m_BlockedSlots = new List<(Vector3, float)>();

	// Créé à la première utilisation : Unity interdit de construire un NavMeshPath dans l'initialiseur d'un champ de MonoBehaviour
	NavMeshPath m_PathBuffer;
	NavMeshPath PathBuffer => m_PathBuffer ??= new NavMeshPath();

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
		AnalyseBattlefield();
		IsReady = true;
		Debug.Log($"[RED] réglages v{RedTuning.VERSION} : tourelles d'abord = {m_Tuning.DestroyTurretsFirst}, " +
		          $"{m_Tuning.PreferredMaxAttackers} attaquants préférés par tourelle");
		m_Series.OnBattleStart(this);
	}

	void Update()
	{
		Perception.Refresh();
		PurgeExpiredCommitments();
		PurgeShortMemories();
		LogDiagnostics();
	}

	#endregion

	#region Fin de bataille (statistiques Annexe B)

	public override void ArmyElementHasBeenKilled(GameObject go)
	{
		base.ArmyElementHasBeenKilled(go);
		m_DroneOrders.Remove(go.transform);
		m_ReadyTime.Remove(go.transform);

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

	#region Analyse du terrain

	/// <summary>
	/// Au début de la bataille : positions de tir au pied de chaque tourelle verte (accessibles, même terrasse, sous son
	/// rayon minimal, avec ligne de tir), tourelles réservées à l'artillerie, et paire de tourelles pour l'ouverture.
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
		Debug.Log($"[RED] tourelles réservées à l'artillerie : {mortarOnly}");
		Debug.Log(m_HasOpening
			? $"[RED] ouverture de l'artillerie : milieu de {m_OpeningA.name} et {m_OpeningB.name}"
			: "[RED] ouverture de l'artillerie : aucune paire de tourelles assez proches");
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

	#region Rechargements

	/// <summary>Vrai si l'arme de cette unité peut tirer (le rechargement n'est pas remis à zéro par une esquive).</summary>
	public bool IsWeaponReady(Transform unit) => !m_ReadyTime.TryGetValue(unit, out float t) || Time.time >= t;

	/// <summary>Démarre le rechargement après un tir : 1-2 s pour un drone, 1-3 s pour un mortier (Annexe A).</summary>
	public void StartReload(Transform unit, bool isDrone)
	{
		float duration = isDrone
			? Random.Range(m_Tuning.DroneReloadMin, m_Tuning.DroneReloadMax)
			: Random.Range(m_Tuning.TurretReloadMin, m_Tuning.TurretReloadMax);
		m_ReadyTime[unit] = Time.time + duration;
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

	public bool IsDroneTarget(Transform target) => Perception.Find(target) is RedUnitInfo info && info.IsDrone;

	/// <summary>
	/// Cible attribuée à ce drone, réévaluée périodiquement ou dès qu'elle meurt.
	/// Phase tourelles (DestroyTurretsFirst) : une tourelle accessible ; sinon, phase drones.
	/// </summary>
	public Transform GetDroneTarget(Transform drone)
	{
		DroneOrder order = GetOrder(drone);
		bool targetLost = order.Target == null || Perception.Find(order.Target) == null;
		if (!targetLost && Time.time < order.NextRetargetTime) return order.Target;

		Transform previous = order.Target;
		Transform current = targetLost ? null : previous;
		Transform chosen;
		if (m_Tuning.DestroyTurretsFirst)
		{
			chosen = ChooseTurretToAttack(drone, order, current);
			if (!chosen) chosen = ChooseDroneToFight(drone, current);
		}
		else
		{
			chosen = ChooseDroneToFight(drone, current);
			if (!chosen) chosen = ChooseTurretToAttack(drone, order, current);
		}

		order.Target = chosen;
		order.NextRetargetTime = Time.time + m_Tuning.RetargetPeriod * Random.Range(0.8f, 1.2f); // désynchronise les drones
		if (chosen != previous)
		{
			order.NextFirePositionTime = 0f;
			if (chosen) Count(IsDroneTarget(chosen) ? "target_drone" : "target_turret");
		}
		return chosen;
	}

	/// <summary>
	/// Choix entre les tourelles accessibles : coût en secondes = temps de trajet sur le NavMesh vers une position de tir
	/// libre, moins un bonus par allié qui attaque déjà la tourelle (regroupement), plus un coût proportionnel aux PV encore
	/// utiles à retirer (finir ce qui est entamé), plus un coût au-delà de trois attaquants (préférence, pas interdiction).
	/// La position retenue est réservée pour ce drone.
	/// </summary>
	Transform ChooseTurretToAttack(Transform drone, DroneOrder order, Transform current)
	{
		RedUnitInfo me = Perception.Find(drone);
		if (me == null || !me.Agent) return null;

		Transform bestTurret = null;
		Vector3 bestSlot = Vector3.zero;
		float bestCost = float.PositiveInfinity;

		foreach (RedUnitInfo turret in Perception.EnemyTurrets)
		{
			if (!m_TurretAccess.TryGetValue(turret.Transform, out TurretAccess access) || access.MortarOnly) continue;
			if (IsUnreachable(drone, turret.Transform)) continue;
			float usefulHealth = EffectiveHealth(turret);
			if (usefulHealth <= 0f) continue; // déjà condamnée par les projectiles en vol

			if (!FindReachableFreeSlot(me, access, out Vector3 slot, out float travelTime)) continue;

			int attackers = CountAttackers(turret.Transform, drone);
			float cost = travelTime
			             - m_Tuning.AllyBonusPerAttacker * Mathf.Min(attackers, m_Tuning.PreferredMaxAttackers - 1)
			             + m_Tuning.UsefulHealthCost * Mathf.Clamp01(usefulHealth / turret.MaxHealth);
			if (attackers >= m_Tuning.PreferredMaxAttackers) cost += m_Tuning.OverAttackersCost;
			if (turret.Transform == current) cost -= m_Tuning.CurrentTargetBonus;

			if (cost < bestCost) { bestCost = cost; bestTurret = turret.Transform; bestSlot = slot; }
		}

		if (bestTurret)
		{
			order.HasFirePosition = true;
			order.FirePosition = bestSlot;
			order.FirePositionTarget = bestTurret;
		}
		return bestTurret;
	}

	/// <summary>Position de tir libre la plus rapide à rejoindre parmi les deux plus proches à vol d'oiseau.</summary>
	bool FindReachableFreeSlot(RedUnitInfo me, TurretAccess access, out Vector3 slot, out float travelTime)
	{
		slot = Vector3.zero;
		travelTime = float.PositiveInfinity;
		Vector3 from = me.Position;

		foreach (Vector3 s in access.Slots.Where(s => IsSlotFree(s, me.Transform) && !IsSlotBlocked(s))
		                                  .OrderBy(s => Vector3.Distance(s, from)).Take(2))
		{
			if (!me.Agent.CalculatePath(s, PathBuffer) || PathBuffer.status != NavMeshPathStatus.PathComplete) continue;
			float time = PathLength(PathBuffer, from) / m_Tuning.DroneSpeed;
			if (time < travelTime) { travelTime = time; slot = s; }
		}
		return travelTime < float.PositiveInfinity;
	}

	/// <summary>
	/// Phase drones : combat contre les drones verts. Le nombre d'attaquants est ajusté aux PV encore utiles de la cible
	/// (missiles réellement lancés déduits), pour limiter les salves gaspillées.
	/// </summary>
	Transform ChooseDroneToFight(Transform drone, Transform current)
	{
		Transform best = null, bestDoomed = null;
		float bestScore = float.NegativeInfinity, bestDoomedScore = float.NegativeInfinity;

		foreach (RedUnitInfo enemy in Perception.EnemyDrones)
		{
			if (IsUnreachable(drone, enemy.Transform)) continue;

			float usefulHealth = EffectiveHealth(enemy);
			float score = 1f - m_Tuning.DistancePenalty * Vector3.Distance(drone.position, enemy.Position);
			score += m_Tuning.WoundedBonus * (1f - Mathf.Clamp01(usefulHealth / enemy.MaxHealth));

			int needed = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(0f, usefulHealth) / m_Tuning.HealthPerAttacker), 1, m_Tuning.MaxShootersOnDrone);
			int attackers = CountAttackers(enemy.Transform, drone);
			if (attackers >= needed) score -= m_Tuning.OverFocusPenalty * (attackers - needed + 1);
			else if (attackers > 0) score += m_Tuning.FocusBonus;
			if (enemy.Transform == current) score += m_Tuning.StickBonus;

			if (usefulHealth <= 0f)
			{
				if (score > bestDoomedScore) { bestDoomedScore = score; bestDoomed = enemy.Transform; }
			}
			else if (score > bestScore) { bestScore = score; best = enemy.Transform; }
		}
		// Si tout est déjà condamné par les tirs en vol, on garde quand même une cible (au cas où les tirs ratent)
		return best ? best : bestDoomed;
	}

	int CountAttackers(Transform target, Transform exceptDrone)
	{
		int n = 0;
		foreach (var pair in m_DroneOrders)
			if (pair.Key != exceptDrone && pair.Key != null && pair.Value.Target == target) n++;
		return n;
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

	#endregion

	#region Mémoires courtes : cibles impossibles à rejoindre, lignes de tir bloquées

	/// <summary>Écarte quelques secondes une cible que ce drone n'arrive pas à rejoindre, pour qu'il n'insiste pas sans avancer.</summary>
	public void MarkUnreachable(Transform drone, Transform target)
	{
		if (!target) return;
		Count("target_unreachable");
		m_UnreachableUntil[(drone, target)] = Time.time + m_Tuning.UnreachableMemory;
		GetOrder(drone).NextRetargetTime = 0f;
	}

	bool IsUnreachable(Transform drone, Transform target) =>
		m_UnreachableUntil.TryGetValue((drone, target), out float until) && Time.time < until;

	/// <summary>Signale une ligne de tir bloquée : la position est écartée et le drone en cherche une autre.</summary>
	public void ReportBlockedLineOfFire(Transform drone, Transform target)
	{
		Count("line_of_fire_blocked");
		DroneOrder order = GetOrder(drone);
		if (order.HasFirePosition && order.FirePositionTarget == target && !IsDroneTarget(target))
		{
			m_BlockedSlots.Add((order.FirePosition, Time.time + m_Tuning.BlockedSlotMemory));
			order.HasFirePosition = false;
		}
		order.NextRetargetTime = 0f;
		order.NextFirePositionTime = 0f;
	}

	bool IsSlotBlocked(Vector3 slot)
	{
		foreach (var (position, until) in m_BlockedSlots)
			if (Time.time < until && Vector3.Distance(position, slot) < 0.5f) return true;
		return false;
	}

	void PurgeShortMemories()
	{
		float now = Time.time;
		m_BlockedSlots.RemoveAll(b => b.until < now);
		foreach (var key in m_UnreachableUntil.Where(p => p.Value < now || p.Key.drone == null || p.Key.target == null).Select(p => p.Key).ToList())
			m_UnreachableUntil.Remove(key);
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
