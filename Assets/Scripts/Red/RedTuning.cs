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
	public const int VERSION = 3;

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

	[Header("Drones : assaut des tourelles (priorité)")]
	[Tooltip("Rayons des positions de tir autour d'une tourelle (sous son rayon minimal de 5 m : elle ne peut pas tirer dessus)")]
	public float[] TurretSlotRadii = { 3f, 4.2f };
	[Tooltip("Nombre de positions testées par rayon")]
	public int TurretSlotAngles = 12;
	[Tooltip("Dénivelé maximal entre une position de tir et la tourelle (même niveau de terrasse)")]
	public float MaxSlotHeightDifference = 1f;
	[Tooltip("Distance minimale entre deux positions de tir (une position est « libre » si aucun autre drone ne l'occupe)")]
	public float SlotSpacing = 1.5f;
	[Tooltip("Facteur appliqué au temps de trajet vers la tourelle actuelle (fidélité : < 1 évite de changer sans arrêt)")]
	public float CurrentTurretTravelFactor = 0.8f;
	[Tooltip("Tourelles laissées aux mortiers, en plus de celles détectées inaccessibles (noms séparés par des virgules)")]
	public string MortarOnlyTurretNames = "TurretGreen (6)";
	[Tooltip("Période de réévaluation de la cible de chaque drone (s)")]
	public float RetargetPeriod = 0.5f;

	[Header("Drones : chasse aux drones verts (quand aucune tourelle n'est accessible)")]
	[Tooltip("Pénalité par mètre de distance")]
	public float DistancePenalty = 0.15f;
	[Tooltip("Bonus maximal pour une cible blessée (proportionnel aux PV perdus)")]
	public float WoundedBonus = 0.3f;
	[Tooltip("Bonus quand un allié vise déjà la cible (tir concentré)")]
	public float FocusBonus = 0.2f;
	[Tooltip("Pénalité par tireur au-delà du maximum utile")]
	public float OverFocusPenalty = 0.4f;
	public int MaxShootersOnDrone = 3;
	[Tooltip("Bonus de fidélité à la cible actuelle")]
	public float StickBonus = 0.25f;
	[Tooltip("Distance de tir préférée contre un drone")]
	public float PreferredFiringDistance = 9f;
	[Tooltip("En deçà de cette distance, avec une ligne de tir dégagée, le drone ne bouge pas pour tirer")]
	public float EngageRange = 14f;
	public float NoLineOfFireCost = 4f;
	public float GrenadeZoneCost = 8f;
	public float CrowdingCost = 2f;
	public int FiringPositionCandidates = 12;
	public float MoveToFiringPositionTimeout = 10f;

	[Header("Mortiers")]
	[Tooltip("Distance maximale entre deux tourelles vertes pour qu'une grenade tombée au milieu les touche toutes les deux")]
	public float OpeningPairMaxDistance = 9f;
	[Tooltip("Chance qu'une grenade touche un drone immobile (il repart souvent avant l'impact)")]
	public float GrenadeHitChanceStaticDrone = 0.25f;
	[Tooltip("Chance qu'une grenade touche un drone en mouvement")]
	public float GrenadeHitChanceMovingDrone = 0.05f;
	public float StaticSpeedThreshold = 0.5f;
	[Tooltip("Horizon maximal d'extrapolation de la position d'un drone pour la visée des mortiers (s)")]
	public float TurretDronePredictionHorizon = 1f;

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
}
