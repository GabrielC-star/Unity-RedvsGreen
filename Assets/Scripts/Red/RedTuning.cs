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
	public const int VERSION = 4;

	[Header("Caractéristiques du jeu (Annexe A, ne pas modifier)")]
	public float DroneSpeed = 10f;
	public float DroneAngularSpeed = 180f;
	public float DroneArriveDistance = 6f;
	public float DroneSlerpCoef = 4f;
	public float DroneArrivalAngle = 5f;
	[Tooltip("Rechargement du drone = attente aléatoire de fin de boucle (Annexe A)")]
	public float DroneReloadMin = 1f;
	public float DroneReloadMax = 2f;
	[Tooltip("Rechargement du mortier = attente aléatoire de fin de boucle (Annexe A)")]
	public float TurretReloadMin = 1f;
	public float TurretReloadMax = 3f;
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

	[Header("Priorités")]
	[Tooltip("Phase tourelles : les drones cherchent d'abord une tourelle accessible, puis combattent les drones verts")]
	public bool DestroyTurretsFirst = true;
	[Tooltip("Tourelles réservées à l'artillerie, en plus de celles détectées inaccessibles (noms séparés par des virgules)")]
	public string MortarOnlyTurretNames = "TurretGreen (6)";
	[Tooltip("Période de réévaluation de la cible de chaque drone (s)")]
	public float RetargetPeriod = 0.5f;
	[Tooltip("Durée pendant laquelle une cible impossible à rejoindre est écartée pour ce drone (s)")]
	public float UnreachableMemory = 4f;

	[Header("Drones : choix entre tourelles accessibles (coût en secondes, le plus bas gagne)")]
	[Tooltip("Bonus par allié qui attaque déjà la tourelle (regroupement)")]
	public float AllyBonusPerAttacker = 1f;
	[Tooltip("Nombre d'attaquants préféré par tourelle (préférence, pas une interdiction)")]
	public int PreferredMaxAttackers = 3;
	[Tooltip("Coût ajouté au-delà du nombre d'attaquants préféré")]
	public float OverAttackersCost = 5f;
	[Tooltip("Coût d'une tourelle intacte (proportionnel aux PV encore utiles à retirer)")]
	public float UsefulHealthCost = 2f;
	[Tooltip("Bonus de fidélité à la tourelle actuelle")]
	public float CurrentTargetBonus = 1f;

	[Header("Drones : positions de tir au pied des tourelles")]
	[Tooltip("Rayons testés autour d'une tourelle (sous son rayon minimal de 5 m : elle ne peut pas tirer dessus)")]
	public float[] TurretSlotRadii = { 2.8f, 4f };
	public int TurretSlotAngles = 12;
	[Tooltip("Dénivelé maximal entre une position de tir et la tourelle (même niveau de terrasse)")]
	public float MaxSlotHeightDifference = 1f;
	[Tooltip("Distance minimale entre deux positions de tir")]
	public float SlotSpacing = 1.5f;
	[Tooltip("Durée pendant laquelle une position dont la ligne de tir s'est révélée bloquée est écartée (s)")]
	public float BlockedSlotMemory = 5f;

	[Header("Drones : combat contre les drones verts")]
	[Tooltip("En deçà de cette distance, avec une ligne de tir dégagée, l'approche est terminée")]
	public float EngageDistanceVsDrone = 10f;
	[Tooltip("Distance visée quand il faut se repositionner")]
	public float PreferredFiringDistance = 8f;
	public float DistancePenalty = 0.15f;
	public float WoundedBonus = 0.3f;
	public float FocusBonus = 0.2f;
	public float OverFocusPenalty = 0.4f;
	[Tooltip("Nombre maximal d'attaquants sur un drone vert")]
	public int MaxShootersOnDrone = 3;
	[Tooltip("Un attaquant par tranche de PV encore utiles (les missiles en vol sont déduits)")]
	public float HealthPerAttacker = 20f;
	public float StickBonus = 0.25f;
	public float NoLineOfFireCost = 4f;
	public float GrenadeZoneCost = 8f;
	public float CrowdingCost = 2f;
	public int FiringPositionCandidates = 12;
	[Tooltip("Court déplacement défensif pendant le rechargement si un drone vert est plus proche que cette distance")]
	public float DefensiveStepTriggerRange = 15f;
	public float DefensiveStepDistance = 3f;

	[Header("Drones : approche et tir")]
	public float ApproachTimeout = 10f;
	public float ShootTimeout = 3f;
	public float MaxFireRangeVsDrone = 18f;
	public float MaxFireRangeVsTurret = 22f;
	[Tooltip("Rayon de la ligne de tir « épaisse » (les deux missiles partent à ±0,35 m du centre)")]
	public float LineOfFireRadius = 0.45f;
	[Tooltip("Marche de terrain maximale franchissable par un missile")]
	public float MaxMissileStep = 2.5f;
	[Tooltip("Chance de toucher estimée (pour compter les dégâts encore utiles)")]
	public float MissileHitChanceMoving = 0.5f;
	public float MissileHitChanceStatic = 0.9f;

	[Header("Esquive des grenades")]
	[Tooltip("Marge ajoutée au rayon de dégâts des grenades")]
	public float GrenadeDodgeMargin = 1.6f;
	[Tooltip("Distance de fuite supplémentaire au-delà de la zone d'impact")]
	public float FleeExtraDistance = 3f;
	public int EvadeDirections = 12;
	public float EvadeReplanPeriod = 0.25f;

	[Header("Artillerie")]
	[Tooltip("Distance maximale entre deux tourelles vertes pour qu'une même explosion les touche (ouverture)")]
	public float OpeningPairMaxDistance = 9f;
	[Tooltip("Écart à partir duquel le mortier corrige sa rotation avant de tirer (m)")]
	public float AimCorrectionThreshold = 1.5f;
	public int MaxAimCorrections = 2;
	[Tooltip("Chance qu'une grenade touche un drone immobile")]
	public float GrenadeHitChanceStaticDrone = 0.25f;
	[Tooltip("Chance qu'une grenade touche un drone en mouvement")]
	public float GrenadeHitChanceMovingDrone = 0.05f;
	public float StaticSpeedThreshold = 0.5f;
	[Tooltip("Horizon maximal d'extrapolation de la position d'un drone pour la visée de l'artillerie (s)")]
	public float TurretDronePredictionHorizon = 1f;
}
