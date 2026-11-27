# Guide de reproduction — IA de l'armée ROUGE (projet RTS Wargame, Unity + Behavior Designer)

Destinataire : un assistant de programmation qui a accès au projet Unity de base et doit reconstruire, à partir de zéro,
une IA rouge capable de battre l'IA verte par défaut. Lis d'abord le projet (`Assets/Scripts/Army/*`,
`Assets/Scripts/MyBehaviorTrees/*`, les prefabs `DroneRed`/`TurretRed`), puis suis ce guide dans l'ordre.

---

## 0. Règles à respecter (non négociables)

- **Ne pas modifier l'armée verte** : ni `ArmyManagerGreen`, ni `DroneGreenBehavior.asset`, ni `TurretGreenBehavior.asset`, ni les prefabs verts.
- **Ne pas modifier les caractéristiques (Annexe A)** ni le code « physique » partagé : `Health`, `Drone`, `Turret`, `Missile`, `Rocket`, prefabs, colliders, NavMeshAgent (accélération 8 m/s²).
- Valeurs imposées à reproduire dans les tâches rouges :
  - drone : vitesse 10 m/s, vitesse angulaire 180 °/s, **distance d'arrivée 6 m** (My Seek) ; rotation par **slerp coef 4**, **angle d'arrivée 5°** (My Slerp Rotate Around Y) ;
  - attente en fin de boucle d'action : **Wait aléatoire 1-2 s** (drone), **1-3 s** (tourelle) ;
  - tourelle : rayon d'action **5-50 m**.
- Le chef d'état-major peut tout voir (positions, vitesses, PV, projectiles, terrain) mais **ne doit pas lire les intentions ennemies** : ne jamais lire la cible, la destination (`NavMeshAgent.destination`/`path`) ou l'arbre d'un vert.
- Seule modification tolérée du code de base : un accesseur en lecture seule dans `ArmyManager` :
  `public string ArmyTag => m_ArmyTag;`
- Les tirs passent uniquement par `Drone.Shoot()` et `Turret.Shoot(Vector3)` existants.

---

## 1. Faits du projet à connaître (vérifiés dans le code)

| Fait | Conséquence |
|---|---|
| Tag rouge = `"1"`, tag vert = `"2"` (champ `m_ArmyTag` des managers, tags des prefabs) | Filtrer amis/ennemis par `CompareTag`. |
| `FlyingDroneGreen` est présent dans la scène mais **inactif** | Seuls `Drone` et `Turret` comptent. |
| `Drone.Shoot()` tire **un missile par point de départ**, et le prefab en a **2** (±0,35 m du centre) | Une salve = 2 × 5 dégâts. Ce n'est pas un bug. |
| Missile : vitesse de départ = `NavMeshAgent.speed` (10), accélération 40 m/s² jusqu'à 20 m/s, durée de vie 3 s, vol horizontal dans `forward` projeté, suit le relief | Temps de vol calculable → visée prédictive. |
| Missile : détruit au `OnTriggerEnter` avec tout collider dont le **tag** diffère du sien ; détruit aussi s'il n'y a plus de terrain sous lui | Les alliés (collider taggé « 1 ») sont traversés ; un collider enfant **non taggé** (même d'un allié) le détruit. |
| `Rocket` (grenade) : vole **exactement 4 s**, dégâts via `OverlapSphere(endPos, 5)` au **point visé**, pas au point d'arrivée physique | Tir sur tourelle = dégâts certains. Point d'impact prédictible. |
| `Turret.Shoot(targetPos)` : la grenade tombe sur `targetPos` passé **au moment du tir** ; la rotation (`RotateTowards`, 90 °/s) est seulement visuelle | Recalculer le point visé au moment du tir. |
| IA verte drone : `SelectEnemy` (drone ou tourelle **au hasard**) → `MySeek` (destination fixée **une seule fois** dans `OnStart`) → slerp → tir → attente 1-2 s | Elle vise la position **actuelle**, sans anticipation, et s'arrête pour tirer. |
| IA verte tourelle : **priorité aux tourelles rouges** (5-50 m), sinon drone ; vise la position actuelle | Tant qu'une tourelle rouge est à portée, nos drones sont ignorés par l'artillerie verte. |
| Missiles et grenades ignorent leur propre camp (vérification du tag) | **Pas de tir ami.** |
| `ArmyManager.Start()` attend une frame avant d'injecter `ArmyManager` dans les unités | Les tâches doivent renvoyer `Running` tant que `ArmyManager == null`. |
| Fin de bataille : l'event `m_OnArmyIsDead` du manager vert appelle `ArmyManagerRed.GreenArmyIsDead(string)` (câblé dans la scène) | Garder cette méthode publique et sa signature. Garder l'écriture des stats dans le presse-papiers (format Annexe B). |
| `ArmyManagerRed.cs` est référencé dans la scène par son GUID (`.meta`) | Modifier le fichier en gardant le nom de classe et le `.meta`. |
| Layer `Terrain` = terrain ; caisses/obstacles sur `Default` | Exclure `Terrain`, `Ignore Raycast` et `UI` des tests de ligne de tir ; traiter le relief à part. |

### Format des arbres Behavior Designer (1.7.4)

Les `.asset` (`DroneRedBehavior.asset`, `TurretRedBehavior.asset`) contiennent un champ YAML `JSONSerialization: '...'` (scalaire entre quotes simples, les `'` internes doublées en `''`). On peut le régénérer par script en gardant l'en-tête YAML. Conventions :

- nœud : `{"Type":"<NomComplet>","NodeData":{"Offset":"(x,y)"},"ID":n,"Name":"<libellé>","Instant":true, ...champs..., "Children":[...]}` ;
- tâches du projet dans le namespace global : `"Type":"RedDroneShoot"` ; tâches BD : `BehaviorDesigner.Runtime.Tasks.Sequence`, `Selector`, `Parallel`, `Repeater`, `Wait` ;
- composites : `"AbortTypeabortType":"None"` ou `"LowerPriority"` ;
- champ = `<TypeCourt><nomDuChamp>` : `"SharedTransformtarget":{"Type":"BehaviorDesigner.Runtime.SharedTransform","Name":"Target","IsShared":true}`,
  `"SharedVector3aimPoint":{"Type":"BehaviorDesigner.Runtime.SharedVector3","Name":"AimPoint","IsShared":true}` ;
- valeurs littérales : `{"Type":"BehaviorDesigner.Runtime.SharedFloat","Name":null,"SinglemValue":1}`, `SharedBool` → `"BooleanmValue"`, `SharedInt` → `"Int32mValue"` ;
- Repeater : `SharedIntcount` (0), `SharedBoolrepeatForever` (true), `SharedBoolendOnFailure` (false) ;
- Wait : `SharedFloatwaitTime`, `SharedBoolrandomWait`, `SharedFloatrandomWaitMin`, `SharedFloatrandomWaitMax` ;
- en fin d'objet : `"Variables":[{"Type":"BehaviorDesigner.Runtime.SharedTransform","Name":"Target","IsShared":true}, {"Type":"BehaviorDesigner.Runtime.SharedVector3","Name":"AimPoint","IsShared":true,"Vector3mValue":"(0,0,0)"}]`.

Les noms de champs C# des tâches doivent correspondre (`public SharedTransform target;`, `public SharedVector3 aimPoint;`).

---

## 2. Architecture à construire

```
Assets/Scripts/Army/ArmyManagerRed.cs        chef d'état-major (garde le GUID existant)
Assets/Scripts/Red/RedTuning.cs              tous les réglages + numéro de VERSION
Assets/Scripts/Red/RedPerception.cs          suivi des unités, grenades et missiles ennemis
Assets/Scripts/Red/RedBallistics.cs          calculs : temps de vol, interception, impact, ligne de tir
Assets/Scripts/Red/RedBattleSeries.cs        banc d'essai : N batailles → CSV Annexe B
Assets/Scripts/MyBehaviorTrees/Red/*.cs      tâches Behavior Designer (catégorie "RedTasks")
```

Principe : **les décisions sont centralisées** dans `ArmyManagerRed` ; les tâches sont minces et l'interrogent
(`RedTaskUtility.GetManager(element) => element.ArmyManager as ArmyManagerRed`).

Tâches :

| Tâche | Type | Rôle |
|---|---|---|
| `RedDroneRequestTarget` | Action | `target = manager.GetDroneTarget(transform)` ; Success si non nul. |
| `RedDroneMoveToFiringPosition` | Action | Rejoint `manager.GetFiringPosition(...)`. Success à l'arrivée ou si la cible attribuée change ; Failure si cible morte ou après 10 s. |
| `RedDroneFaceTarget` | Action, toujours Running | Oriente le drone vers le point d'interception (slerp coef 4) ; `agent.updateRotation = false`. |
| `RedDroneCanFire` | Conditional | Aligné (≤ 5°), à portée, cible non condamnée, ligne de tir dégagée. |
| `RedDroneShoot` | Action | `drone.Shoot()` puis `manager.RegisterDroneSalvo(...)`. |
| `RedDroneIsThreatened` | Conditional | `manager.IsDroneThreatened(transform, agent.velocity.magnitude)`. |
| `RedDroneEvade` | Action | Fuit vers `manager.ComputeEvasionPoint(...)`, replanifie toutes les 0,25 s, Success quand la menace disparaît. |
| `RedTurretSelectFireSolution` | Action | `manager.GetTurretFireSolution(...)` → `target`, `aimPoint`. |
| `RedTurretRotateTowardsPoint` | Action | Réserve l'impact (`ReserveGrenade`) puis `turret.RotateTowards(aimPoint, callback)`. |
| `RedTurretShootAtPoint` | Action | Recalcule le point (`RefreshTurretAimPoint`), vérifie 5-50 m, `turret.Shoot(point)`, `RegisterGrenadeShot`. |

---

## 3. Structure exacte des arbres

### DroneRedBehavior (variable partagée : `Target`)

```
Parallel
├─ Repeater (forever) ── RedDroneFaceTarget(Target)                       // visée permanente
├─ Repeater (forever) ── Selector                                          // conduite de tir
│                         ├─ Sequence
│                         │   ├─ RedDroneCanFire(Target)
│                         │   ├─ RedDroneShoot(Target)
│                         │   └─ Wait random 1-2 s                         // cadence Annexe A
│                         └─ Wait 0.1 s
└─ Repeater (forever) ── Selector                                          // manœuvre
                          ├─ Sequence  [abort = LowerPriority]            // survie
                          │   ├─ RedDroneIsThreatened
                          │   └─ RedDroneEvade
                          ├─ Sequence                                      // attaque
                          │   ├─ RedDroneRequestTarget(Target)
                          │   ├─ RedDroneMoveToFiringPosition(Target)
                          │   └─ Wait 0.3 s
                          └─ Wait 0.5 s
```

### TurretRedBehavior (variables partagées : `Target`, `AimPoint`)

```
Repeater (forever)
└─ Selector
   ├─ Sequence
   │   ├─ RedTurretSelectFireSolution(Target, AimPoint)
   │   ├─ RedTurretRotateTowardsPoint(Target, AimPoint)
   │   ├─ RedTurretShootAtPoint(Target, AimPoint)
   │   └─ Wait random 1-3 s                                                // cadence Annexe A
   └─ Wait 0.5 s
```

---

## 4. Les 15 comportements (algorithmes et valeurs)

### 4.1 Perception centralisée (`RedPerception.Refresh()` à chaque `Update` du manager)
- `FindObjectsByType<Drone>`, `<Turret>` → listes alliés/ennemis par tag. Vitesse d'un drone = `NavMeshAgent.velocity`. PV max : 50 (drone), 100 (tourelle).
- Grenades ennemies (`Rocket` au tag ≠ rouge) : mémoriser l'instant où on la voit pour la première fois (`SpawnTime`).
- Missiles ennemis : position, direction = `forward` projeté horizontalement, vitesse supposée 20 m/s.

### 4.2 Prédiction d'impact des grenades
`T = max(0, 4 − (now − SpawnTime))` ; `impact = p + v·T + ½·g·T²` (`p`, `v` = position et `linearVelocity` du Rigidbody).
**Ne prédire que si la vitesse est non nulle** (au premier frame elle vaut 0).
Une position est « en zone » si sa distance 3D à un impact futur est < 5 + 1,6 m.

### 4.3 Esquive intelligente des grenades (`ComputeEvasionPoint`)
- Menace si la position du drone est en zone (4.2).
- Distance de fuite `D = max(3, 5 + 1,6 − d_impact + 3)` dans la direction opposée à l'impact le plus proche, plus 11 autres directions tous les 30° avec `D + 2`.
- Pour chaque direction : `end = pos + dir·(D + 6)` ; `NavMesh.Raycast(pos, end)` → si touché, `end = hit`. Point d'arrêt réel `stop = pos + dir·max(0, |end − pos| − 6)` (l'agent s'arrête à 6 m).
- Coût = `trajet/10` + 2 (si trajet < D) + **100 si `stop` est encore en zone d'une grenade quelconque** + `0,5·angle(vitesse, dir)/180`.
- Destination = `end` de la direction de coût minimal.

### 4.4 Esquive des missiles seulement à l'arrêt
Seulement si la vitesse du drone est < 3 m/s : un missile menace si `0 < along < 20 × 1,2` et `lateral < 1,2 m`
(`along`/`lateral` = projection de `drone − missile` sur la direction du missile). Pas de côté de 3,5 m (4 candidats : ±perpendiculaire et deux diagonales vers l'arrière), même évaluation que 4.3.

### 4.5 Priorité à la survie
Sequence de survie avec **abort LowerPriority** en tête du Selector de manœuvre (voir arbre).

### 4.6 Tir en mouvement
Les trois branches du Parallel. La visée et le tir continuent pendant l'esquive et l'approche ; la cadence reste imposée par le Wait 1-2 s.

### 4.7 Visée prédictive des missiles
Temps de vol : `t_acc = (20 − 10)/40 = 0,25 s`, `d_acc = 3,75 m` ; si `d ≤ d_acc`, `t = (−10 + √(100 + 80·d))/40`, sinon `t = 0,25 + (d − 3,75)/20`.
Interception (plan horizontal) : 4 itérations de `aim = pos_cible + v_cible·t(|aim − tireur|)`. Pour une tourelle : sa position.

### 4.8 Ligne de tir « épaisse »
`SphereCastAll` horizontal de rayon 0,45 m vers le point visé, masque `~(Terrain | Ignore Raycast | UI)`, triggers ignorés. On ignore : son propre corps, la cible, les colliders au tag rouge, et les colliders au tag d'un `ArmyElement` ennemi. Tout autre collider bloque (caisses, **colliders enfants non taggés**).
Relief : échantillonner le terrain tous les 1 m (`TerrainManager.GetVerticallyAlignedPositionOnTerrain`) ; bloqué si une marche dépasse 2,5 m ou si on sort de la carte.

### 4.9 Choix de cible utilitaire (`ScoreTarget`)
```
score = (drone ? 1 : 2)                                       // tourelles visées dès le début
      − 0,15 × distance        (0,025 en phase d'assaut)
      + 0,8  si drone ennemi à < 8 m                          // auto-défense
      + 0,3 × (1 − PVeffectifs / PVmax)                       // blessé
      + concentration (4.10) + 0,25 si c'est la cible actuelle
      − 5    si tourelle ≠ tourelle désignée (phases 4.14)
```
Réévaluation toutes les 0,5 s × aléa [0,8 ; 1,2] (désynchronise les drones), ou immédiatement si la cible meurt.
Les cibles condamnées (4.11) ne sont choisies que s'il n'y a rien d'autre.

### 4.10 Tir concentré plafonné
`n` = nombre d'autres drones rouges ayant cette cible ; `max` = 3 (drone), 5 (tourelle), illimité hors phase de chasse.
Si `n ≥ max` : `− 0,4 × (n − max + 1)` ; sinon si `n > 0` : `+ 0,2`.

### 4.11 Anti-overkill
- Chaque salve partie enregistre `2 × 5 × p` dégâts attendus sur la cible (`p = 0,9` si la cible est immobile ou est une tourelle, `0,5` si c'est un drone en mouvement), avec une expiration à `now + temps de vol + 0,2 s`.
- Chaque grenade réservée ou tirée enregistre un impact planifié (point, heure) ; une unité à < 5 m reçoit `10 × p_grenade` (4.15).
- `PVeffectifs = PV − dégâts engagés` ; condamnée si ≤ 0. `RedDroneCanFire` refuse de tirer sur une cible condamnée.

### 4.12 Positions de tir (`GetFiringPosition`, cache 0,5 s par drone)
- Contre un drone à ≤ 14 m avec une ligne de tir dégagée : **rester sur place**.
- Sinon : 13 candidats (1 dans l'axe tireur → cible + 12 autour de la cible) à 9 m (drone) ou 3,5 m (tourelle), projetés sur le NavMesh (`SamplePosition`, 2 m).
- Coût = distance au drone + 4 (pas de ligne de tir depuis le candidat, origine = candidat + `baseOffset`) + 8 (en zone de grenade) + 2 par allié dont la position de tir est à < 2 m.
- Prendre le moins cher dont `agent.CalculatePath` est `PathComplete` (essayer les 4 meilleurs).
- Recalculer aussi si la position mémorisée tombe en zone de grenade.

### 4.13 Assaut au contact des tourelles
Candidats à 3,5 m de la tourelle (sous son rayon minimal de 5 m) ; + 10 par mètre de dénivelé (même terrasse) ; + 15 si la position est à ≥ 5 m (horizontal) de la tourelle.

### 4.14 Phases
- `Hunt` : plus de 2 drones verts.
- `Concentrate` : ≤ 2 drones verts → une **tourelle désignée** (minimise `distance au barycentre de nos drones + 0,1 × PVeffectifs`), conservée tant qu'elle vit ; toute l'armée s'y concentre.
- `Assault` : 0 drone vert → pénalité de distance 0,025.

### 4.15 Artillerie utilitaire
- Pour chaque ennemi candidat, point visé `P` = position (tourelle) ou `position + v × 1 s` (drone). Garder `P` si `5 < |P − tourelle| < 50`.
- `valeur(P) = Σ_u à < 5 m de P : p(u) × min(10, max(0, PVeffectifs(u)))` avec `p = 1` (tourelle), `0,25` (drone à < 0,5 m/s), `0,05` (drone en mouvement).
- Maximiser la valeur ; si tout est condamné, tirer quand même sur le meilleur point sans tenir compte des dégâts engagés.
- `ReserveGrenade` pendant la rotation (expiration `now + angle/90 + 4`) ; au tir, recalculer `P`, remplacer la réservation par un impact à `now + 4`.

---

## 5. Réglages (`RedTuning`, valeurs par défaut)

| Groupe | Réglage | Valeur |
|---|---|---|
| Annexe A | DroneSpeed / DroneAngularSpeed / DroneArriveDistance | 10 / 180 / 6 |
| | DroneSlerpCoef / DroneArrivalAngle | 4 / 5 |
| | TurretMinRadius / TurretMaxRadius | 5 / 50 |
| | Grenade : durée / rayon / dégâts | 4 s / 5 m / 10 |
| | Missile : dégâts × nombre / départ / accél. / max / durée de vie | 5 × 2 / 10 / 40 / 20 / 3 s |
| Cibles | DroneTargetWeight / TurretTargetWeight | 1 / 2 |
| | DistancePenalty / AssaultDistancePenalty | 0,15 / 0,025 |
| | SelfDefenseBonus / SelfDefenseRange | 0,8 / 8 m |
| | WoundedBonus / FocusBonus / OverFocusPenalty / StickBonus | 0,3 / 0,2 / 0,4 / 0,25 |
| | MaxShootersOnDrone / MaxShootersOnTurret | 3 / 5 |
| | RetargetPeriod | 0,5 s |
| | FocusTurretWhenEnemyDronesAtMost / AssaultWhenEnemyDronesAtMost | 2 / 0 |
| Positions | PreferredFiringDistance / EngageRange / ContactAssaultDistance | 9 / 14 / 3,5 m |
| | HeightCostPerMeter / NoLineOfFireCost / GrenadeZoneCost / CrowdingCost | 10 / 4 / 8 / 2 |
| | FiringPositionCandidates / MoveToFiringPositionTimeout | 12 / 10 s |
| Tir | MaxFireRangeVsDrone / VsTurret | 18 / 22 m |
| | LineOfFireRadius / MaxMissileStep | 0,45 / 2,5 m |
| | MissileHitChanceMoving / Static | 0,5 / 0,9 |
| Esquive | GrenadeDodgeMargin / FleeExtraDistance / EvadeDirections | 1,6 m / 3 m / 12 |
| | MissileDodgeMaxOwnSpeed / LateralDistance / Horizon / Sidestep | 3 m/s / 1,2 m / 1,2 s / 3,5 m |
| | EvadeReplanPeriod | 0,25 s |
| Artillerie | GrenadeHitChanceStaticDrone / MovingDrone | 0,25 / 0,05 |
| | StaticSpeedThreshold / TurretDronePredictionHorizon | 0,5 m/s / 1 s |

---

## 6. Pièges connus (chacun a cassé un comportement à un moment)

1. **Valeurs sérialisées** : Unity garde dans la scène les valeurs des champs `[SerializeField]` ; changer une valeur par défaut dans le code ne change rien. Mettre les réglages dans une classe `[Serializable] RedTuning` avec une constante `VERSION`, et dans `Awake`/`OnValidate` : si la version sérialisée ≠ `VERSION`, faire `m_Tuning = new RedTuning()`. Incrémenter `VERSION` à chaque changement de valeur par défaut. Logguer les réglages actifs au démarrage.
2. **Distance d'arrivée de 6 m** : l'agent (`stoppingDistance = 6`) s'arrête 6 m avant sa destination. Pour s'arrêter sur un point `W`, viser `W + axe(déplacement) × 6` (NavMesh.Raycast depuis `W` ; si c'est bloqué, essayer l'axe pivoté de ±30°, ±60°, ±90°). Arrivée = `!pathPending && (!hasPath || remainingDistance ≤ 6)`. Si `W` est à < 1,5 m, `ResetPath()`. Sans cela, l'esquive et l'assaut au contact échouent.
3. **Slerp et cible qui traverse** : avec un slerp de coef 4, le retard de visée sur un drone qui traverse peut dépasser les 5° (≈ 16° à 9 m et 10 m/s) ; le tir ne part alors pas sur ces cibles. C'est une limite connue, imposée par l'Annexe A. On la réduit en visant le **point d'interception** et en tournant en permanence (branche dédiée), pas seulement juste avant le tir : le drone tire dès que la cible ralentit ou s'éloigne dans l'axe.
4. **Vitesse nulle des grenades au premier frame** : ignorer la grenade tant que sa vitesse est nulle.
5. **Colliders enfants non taggés** : ils détruisent les missiles (y compris ceux d'un allié) ; ne pas les considérer comme traversables.
6. **`agent.updateRotation`** doit rester à `false` (sinon l'agent et la visée se disputent l'orientation). Ne pas réutiliser `MySeek`/`NavMeshMovement` pour le rouge : `OnEnd` restaure la rotation et arrête l'agent.
7. **Manager pas encore injecté** pendant la première frame : renvoyer `Running`, pas `Failure`.
8. **Accélération du temps** : au-delà de ×3, la physique des grenades est faussée et les résultats aussi. Plafonner à ×3.
9. **Une seule bataille ne prouve rien** : le hasard (cibles et attentes aléatoires) pèse autant que les réglages. Comparer sur des séries d'au moins 10 batailles, en alternant les variantes.
10. **Fichier `ArmyManagerRed.cs`** : il est encodé en Windows-1252 dans le projet d'origine ; le réécrire entièrement en UTF-8 en gardant le `.meta`.

---

## 7. Ordre de mise en œuvre conseillé

1. `RedTuning`, `RedPerception`, `RedBallistics` ; accesseur `ArmyTag`.
2. `ArmyManagerRed` : perception + stats de fin de bataille (garder `GreenArmyIsDead` et le presse-papiers).
3. Arbre tourelle + artillerie utilitaire (4.15). Tester.
4. Arbre drone sans esquive : cible (4.9-4.11), positions (4.12-4.13), visée et tir (4.6-4.8). Tester.
5. Esquive (4.2-4.5). Tester.
6. Phases (4.14).
7. `RedBattleSeries` : N batailles enchaînées (rechargement de scène, compteurs `static`), une ligne par bataille dans `BattleResults/<label>_annexeB.csv` avec l'en-tête `INDEX_BATTLE	IS_VICTORY	DURATION	ALIVE_DRONES	ALIVE_TURRETS	REMAINING_CUMULATED_HEALTH_POINTS` (tabulations), impasse (> 300 s) relancée sans être comptée.
8. Série de 20 batailles ; ajuster d'abord `TurretTargetWeight`, `DistancePenalty`, `FleeExtraDistance` et le seuil d'assaut si le taux de victoire est faible.

## 8. Résultats de référence

- IA rouge d'origine : 0 % de victoires, environ 23,6 unités vertes restantes en moyenne.
- Stratégie décrite ici, version d'un autre groupe, mesurée sur environ 100 batailles : **environ 78 % de victoires**.
- Notre réimplémentation : victoires observées lors des premiers essais, taux non encore mesuré sur une série.
