using System;
using UnityEngine;

/// <summary>
/// Tous les réglages de l'IA rouge, regroupés en un seul bloc (inspecteur de ArmyManagerRed).
/// Unity conserve les valeurs sérialisées dans la scène : quand on change une valeur par défaut
/// dans le code, il faut incrémenter VERSION pour que les nouvelles valeurs soient réappliquées.
/// </summary>
[Serializable]
public class RedTuning
{
	public const int VERSION = 2;

	[Header("Caractéristiques du jeu (Annexe A, ne pas modifier)")]
	public float DroneSpeed = 10f;
	public float DroneAngularSpeed = 180f;
	public float DroneArriveDistance = 6f;
	public float DroneSlerpCoef = 4f;
	public float DroneArrivalAngle = 5f;
	public float DroneMaxHealth = 50f;
	public float TurretMaxHealth = 100f;
	public float TurretMinRadius = 5f;
	public float TurretMaxRadius = 50f;
	public float GrenadeTravelDuration = 4f;
	public float GrenadeDamageRadius = 5f;
	public float GrenadeDamage = 10f;
	public float MissileDamage = 5f;
	public int MissilesPerSalvo = 2;
	public float MissileStartSpeed = 10f;
	public float MissileAcceleration = 40f;
	public float MissileMaxSpeed = 20f;
	public float MissileLifeDuration = 3f;

	[Header("Choix des cibles des drones")]
	[Tooltip("Valeur de base d'un drone vert")]
	public float DroneTargetWeight = 1f;
	[Tooltip("Valeur de base d'une tourelle verte (visée dès le début de la bataille)")]
	public float TurretTargetWeight = 2f;
	[Tooltip("Pénalité par mètre de distance (attaque de proximité)")]
	public float DistancePenalty = 0.15f;
	[Tooltip("Pénalité par mètre de distance pendant l'assaut final de l'artillerie")]
	public float AssaultDistancePenalty = 0.025f;
	[Tooltip("Bonus d'auto-défense pour un drone vert proche")]
	public float SelfDefenseBonus = 0.8f;
	public float SelfDefenseRange = 8f;
	[Tooltip("Bonus maximal pour une cible blessée (proportionnel aux PV perdus)")]
	public float WoundedBonus = 0.3f;
	[Tooltip("Bonus quand un allié vise déjà la cible (tir concentré)")]
	public float FocusBonus = 0.2f;
	[Tooltip("Pénalité par tireur au-delà du maximum utile")]
	public float OverFocusPenalty = 0.4f;
	public int MaxShootersOnDrone = 3;
	public int MaxShootersOnTurret = 5;
	[Tooltip("Bonus de fidélité à la cible actuelle (évite les changements incessants)")]
	public float StickBonus = 0.25f;
	[Tooltip("Période de réévaluation de la cible de chaque drone (s)")]
	public float RetargetPeriod = 0.5f;
	[Tooltip("Quand il reste au plus ce nombre de drones verts, toute l'armée se concentre sur une même tourelle")]
	public int FocusTurretWhenEnemyDronesAtMost = 2;
	[Tooltip("Phase d'assaut final quand il reste au plus ce nombre de drones verts")]
	public int AssaultWhenEnemyDronesAtMost = 0;

	[Header("Positions de tir des drones")]
	[Tooltip("Distance de tir préférée contre un drone")]
	public float PreferredFiringDistance = 9f;
	[Tooltip("En deçà de cette distance, avec une ligne de tir dégagée, le drone ne bouge pas pour tirer")]
	public float EngageRange = 14f;
	[Tooltip("Distance au pied de la tourelle visée (sous son rayon minimal de 5 m)")]
	public float ContactAssaultDistance = 3.5f;
	[Tooltip("Coût par mètre de dénivelé entre la position et la cible")]
	public float HeightCostPerMeter = 10f;
	public float NoLineOfFireCost = 4f;
	public float GrenadeZoneCost = 8f;
	public float CrowdingCost = 2f;
	public int FiringPositionCandidates = 12;
	public float MoveToFiringPositionTimeout = 10f;

	[Header("Tir des drones")]
	[Tooltip("Portée maximale de tir contre un drone")]
	public float MaxFireRangeVsDrone = 18f;
	[Tooltip("Portée maximale de tir contre une tourelle")]
	public float MaxFireRangeVsTurret = 22f;
	[Tooltip("Rayon de la ligne de tir « épaisse » (les deux missiles partent à ±0,35 m du centre)")]
	public float LineOfFireRadius = 0.45f;
	[Tooltip("Marche de terrain maximale franchissable par un missile")]
	public float MaxMissileStep = 2.5f;
	[Tooltip("Chance de toucher estimée contre un drone en mouvement (pour l'anti-overkill)")]
	public float MissileHitChanceMoving = 0.5f;
	public float MissileHitChanceStatic = 0.9f;

	[Header("Esquive")]
	[Tooltip("Marge ajoutée au rayon de dégâts des grenades")]
	public float GrenadeDodgeMargin = 1.6f;
	[Tooltip("Distance de fuite supplémentaire au-delà de la zone d'impact")]
	public float FleeExtraDistance = 3f;
	public int EvadeDirections = 12;
	[Tooltip("On n'esquive les missiles que si l'on est (presque) à l'arrêt")]
	public float MissileDodgeMaxOwnSpeed = 3f;
	public float MissileDodgeLateralDistance = 1.2f;
	public float MissileDodgeHorizon = 1.2f;
	public float MissileSidestepDistance = 3.5f;
	public float EvadeReplanPeriod = 0.25f;

	[Header("Artillerie rouge")]
	[Tooltip("Chance qu'une grenade touche un drone immobile (il repart souvent avant l'impact)")]
	public float GrenadeHitChanceStaticDrone = 0.25f;
	[Tooltip("Chance qu'une grenade touche un drone en mouvement")]
	public float GrenadeHitChanceMovingDrone = 0.05f;
	public float StaticSpeedThreshold = 0.5f;
	[Tooltip("Horizon maximal d'extrapolation de la position d'un drone pour la visée de l'artillerie (s)")]
	public float TurretDronePredictionHorizon = 1f;
}
