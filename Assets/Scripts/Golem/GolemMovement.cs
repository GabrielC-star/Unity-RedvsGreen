using System.Collections.Generic;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;
using UnityEngine.AI;

// Services used exclusively by GolemRedBehavior; no autonomous Update loop.
[RequireComponent(typeof(Golem), typeof(NavMeshAgent))]
public class GolemMovement : MonoBehaviour
{
    public enum CombatState { Idle, SeekingCluster, PreparingShockwave, Reloading }
    [SerializeField] CombatState m_State;
    [SerializeField] Vector3 m_TargetArea;
    [SerializeField] int m_TargetCount;
    [Header("Choix des combats")]
    [UnityEngine.Tooltip("Temps de trajet divisant par deux l'interet d'un groupe de meme taille.")]
    [SerializeField, Min(0.5f)] float m_TravelPenaltySeconds = 4f;
    [UnityEngine.Tooltip("Bonus de stabilite pour ne pas changer de direction pour un gain minime.")]
    [SerializeField, Range(0f, 0.5f)] float m_KeepAreaBonus = 0.15f;
    Golem golem;
    NavMeshAgent agent;
    NavMeshPath path;
    ArmyElement[] enemies;
    float nextPlan, progressTime, chargeStarted;
    Vector3 lastPosition;
    bool charging;
    bool hasTargetArea;
    GolemShockwaveEffect preparationEffect;
    readonly Dictionary<Vector3Int, float> blockedAreas = new Dictionary<Vector3Int, float>();
    public CombatState State => m_State;
    public Vector3 TargetArea => m_TargetArea;
    public int TargetCount => m_TargetCount;
    public bool IsPreparingShockwave => charging;
    public float ShockwavePreparationProgress => charging && golem != null
        ? Mathf.Clamp01((Time.time - chargeStarted) / Mathf.Max(0.001f, golem.ShockwavePreparation)) : 0f;

    void Awake()
    {
        golem = GetComponent<Golem>();
        agent = GetComponent<NavMeshAgent>();
        path = new NavMeshPath();
    }
    bool Ready => golem != null && golem.Health > 0f && agent != null && agent.enabled && agent.isOnNavMesh;
    static Vector3Int AreaKey(Vector3 point) => Vector3Int.RoundToInt(point / 2f);

    public bool CanAttackHere()
    {
        return Ready && golem.ArmyManager != null && golem.CanShockwave &&
            golem.CountTargets(transform.position, FindObjectsByType<ArmyElement>(FindObjectsSortMode.None)) > 0;
    }

    public TaskStatus SelectArea()
    {
        if (golem.ArmyManager == null) return TaskStatus.Running;
        if (golem.ArmyManager is ArmyManagerRed red && !red.IsReady) return TaskStatus.Running;
        if (!Ready) return TaskStatus.Failure;
        CancelPreparation();
        if (!FindDensestArea(out m_TargetArea, out m_TargetCount))
        {
            Stop();
            m_State = CombatState.Idle;
            return TaskStatus.Failure;
        }
        lastPosition = transform.position;
        hasTargetArea = true;
        progressTime = Time.time;
        nextPlan = 0f;
        m_State = CombatState.SeekingCluster;
        return TaskStatus.Success;
    }

    public bool FindDensestArea(out Vector3 result, out int count)
    {
        result = transform.position;
        count = 0;
        // Planning only needs the agent's query settings. SamplePosition below
        // validates the start; actual movement still requires Ready/isOnNavMesh.
        if (agent == null || !agent.enabled) return false;
        enemies = FindObjectsByType<ArmyElement>(FindObjectsSortMode.None);
        var living = new List<ArmyElement>();
        foreach (var enemy in enemies)
            if (enemy != null && enemy != golem && !enemy.CompareTag(tag) && enemy.Health > 0f)
                living.Add(enemy);
        var candidates = new List<Vector3> { transform.position };
        if (hasTargetArea) candidates.Add(m_TargetArea);
        foreach (var enemy in living) AddApproachCandidates(candidates, enemy.transform.position);
        // Midpoints can cover enemies that a blast centred on either unit would miss.
        for (int a = 0; a < living.Count; a++)
            for (int b = a + 1; b < living.Count; b++)
                if ((living[a].transform.position - living[b].transform.position).sqrMagnitude <=
                    4f * golem.ShockwaveRadius * golem.ShockwaveRadius)
                    AddApproachCandidates(candidates, (living[a].transform.position + living[b].transform.position) * 0.5f);
        float bestUtility = float.NegativeInfinity;
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        if (!NavMesh.SamplePosition(transform.position, out NavMeshHit start, 2f, filter)) return false;
        foreach (var candidate in candidates)
        {
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit end, 2f, filter)) continue;
            if (blockedAreas.TryGetValue(AreaKey(end.position), out float until) && Time.time < until) continue;
            int hits = golem.CountTargets(end.position + Vector3.up * agent.baseOffset, living);
            if (hits == 0) continue;
            if (!NavMesh.CalculatePath(start.position, end.position, filter, path) ||
                path.status != NavMeshPathStatus.PathComplete) continue;
            float distance = 0f;
            var corners = path.corners;
            for (int i = 1; i < corners.Length; i++) distance += Vector3.Distance(corners[i - 1], corners[i]);
            float travelSeconds = distance / Mathf.Max(0.1f, agent.speed);
            float utility = hits / (1f + travelSeconds / m_TravelPenaltySeconds);
            if (hasTargetArea && (end.position - m_TargetArea).sqrMagnitude < 0.25f)
                utility *= 1f + m_KeepAreaBonus;
            if (utility <= bestUtility + 0.001f) continue;
            result = end.position;
            count = hits;
            bestUtility = utility;
        }
        return count > 0;
    }

    void AddApproachCandidates(List<Vector3> candidates, Vector3 center)
    {
        candidates.Add(center);
        // Try the near edge of the blast area as well as its centre. A slow
        // melee unit need not walk all the way into an enemy's exact position.
        candidates.Add(Vector3.MoveTowards(center, transform.position,
            Mathf.Max(0f, golem.ShockwaveRadius - 1f)));
    }

    public TaskStatus ApproachArea()
    {
        if (!Ready) return TaskStatus.Failure;
        if (Time.time >= nextPlan)
        {
            nextPlan = Time.time + 0.5f;
            if (!FindDensestArea(out m_TargetArea, out m_TargetCount)) return TaskStatus.Failure;
        }
        int here = golem.CountTargets(transform.position, enemies);
        if (here > 0 && (golem.CanShockwave || here >= m_TargetCount))
        {
            Stop();
            return TaskStatus.Success;
        }
        if (!agent.pathPending && (transform.position - m_TargetArea).sqrMagnitude < 0.16f)
        {
            // The group has left an otherwise reachable destination. Replan
            // instead of waiting for the stuck timer at an empty point.
            Stop();
            return TaskStatus.Failure;
        }
        if ((transform.position - lastPosition).sqrMagnitude > 0.04f)
        {
            lastPosition = transform.position;
            progressTime = Time.time;
        }
        if (Time.time - progressTime > 3f)
        {
            blockedAreas[AreaKey(m_TargetArea)] = Time.time + 5f;
            return TaskStatus.Failure;
        }
        m_State = golem.CanShockwave ? CombatState.SeekingCluster : CombatState.Reloading;
        agent.updateRotation = true;
        agent.stoppingDistance = 0.2f;
        agent.isStopped = false;
        return agent.SetDestination(m_TargetArea) ? TaskStatus.Running : TaskStatus.Failure;
    }

    public TaskStatus PrepareAndStrike()
    {
        if (!Ready) return TaskStatus.Failure;
        // Recheck real positions throughout preparation, instead of hitting an old aim point.
        if (golem.CountTargets(transform.position, FindObjectsByType<ArmyElement>(FindObjectsSortMode.None)) == 0)
        {
            CancelPreparation();
            return TaskStatus.Failure;
        }
        Stop();
        if (!golem.CanShockwave)
        {
            CancelPreparation();
            m_State = CombatState.Reloading;
            return TaskStatus.Failure;
        }
        if (!charging)
        {
            charging = true;
            chargeStarted = Time.time;
            preparationEffect = GolemShockwaveEffect.Show(transform.position, golem.ShockwaveRadius,
                golem.ShockwavePreparation, true);
        }
        m_State = CombatState.PreparingShockwave;
        if (Time.time - chargeStarted < golem.ShockwavePreparation) return TaskStatus.Running;
        CancelPreparation();
        return golem.TryShockwave() ? TaskStatus.Success : TaskStatus.Failure;
    }

    public void CancelPreparation()
    {
        charging = false;
        if (preparationEffect != null) Destroy(preparationEffect.gameObject);
    }
    public void Stop()
    {
        if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
    }
    void OnDisable() { CancelPreparation(); Stop(); }
}
