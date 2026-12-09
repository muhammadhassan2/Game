using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Shooter
{
    /// <summary>
    /// Hostile soldier. Unaware soldiers patrol; something seen or heard makes them suspicious and they
    /// go and look; once sure, they fight: path to the player, hold at range, strafe and fire bursts.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Enemy : MonoBehaviour
    {
        public static readonly List<Enemy> All = new List<Enemy>();

        /// <summary>Rifleman: the standard soldier. Rusher: fast, weak, fights up close.
        /// Heavy: slow, armoured, long bursts. Sniper: stays far away, one hard-hitting shot.
        /// Rocketeer: keeps its distance and fires slow rockets that can be dodged.</summary>
        public enum Kind { Rifleman, Rusher, Heavy, Sniper, Rocketeer }

        /// <summary>Unaware: patrolling. Suspicious: saw or heard something and is looking for it. Combat: knows where the player is.</summary>
        public enum Alert { Unaware, Suspicious, Combat }

        public Transform eye;
        public Transform muzzle;
        public Animator animator;
        public SoldierRig rig;
        public float health = 100f;
        public float moveSpeed = 3.6f;
        public float preferredRange = 15f;
        public float engageRange = 45f;
        public float reactionTime = 0.55f;
        public float burstInterval = 1.5f;
        public int burstSize = 3;
        public float shotInterval = 0.11f;
        public float damage = 7f;
        public float accuracy = 0.45f;
        public int scoreValue = 100;
        public bool isCommander;
        public Kind kind = Kind.Rifleman;
        /// <summary>Distance at which accuracy has dropped to nothing.</summary>
        public float rangeFalloff = 45f;
        /// <summary>Seconds a sniper's aiming beam shows before the shot.</summary>
        public float aimWarning;

        public bool IsDead { get; private set; }
        public Alert State { get; private set; } = Alert.Combat;
        /// <summary>How close this soldier is to spotting the player: 0 = no idea, 1 = spotted.</summary>
        public float Awareness { get; private set; } = 1f;

        private NavMeshAgent agent;
        private bool hasLineOfSight;
        private float nextSightCheck;
        private float sightStartTime = -1f;
        private float nextPathTime;
        private float nextStrafeTime;
        private float nextBurstTime;
        private int shotsLeftInBurst;
        private float nextShotTime;
        private float lastShotTime = -10f;
        private string currentAnimation = "";
        private BuildPiece coverPiece;
        private Vector3 coverPoint;

        // Alert state.
        /// <summary>Hunters are sent in to find the player and keep sweeping; guards go back to their post.</summary>
        private bool hunter = true;
        private Vector3 post;
        private Vector3 lastKnown;
        private float lastSeenTime = -100f;
        private Vector3 searchCentre;
        private Vector3 investigatePoint;
        private float searchUntil;
        private float lookUntil;
        private float lookDirection = 1f;
        private float nextPatrolTime;

        private const float SightInterval = 0.15f;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.speed = moveSpeed;
            nextBurstTime = Time.time + Random.Range(0.3f, 1.2f);
            post = lastKnown = searchCentre = investigatePoint = transform.position;
            gameObject.AddComponent<Footsteps>();
        }

        /// <summary>Turns a freshly spawned rifleman into one of the special soldier types.</summary>
        public void Setup(Kind type)
        {
            kind = type;
            Color tint = Color.white;
            switch (type)
            {
                case Kind.Rusher:
                    health *= 0.6f;
                    moveSpeed = 6.2f;
                    preferredRange = 5f;
                    burstSize = 5;
                    burstInterval = 1.1f;
                    damage *= 0.8f;
                    reactionTime *= 0.6f;
                    scoreValue = 120;
                    transform.localScale = Vector3.one * 0.94f;
                    tint = new Color(1f, 0.62f, 0.5f);
                    break;
                case Kind.Heavy:
                    health = health * 3f + 60f;
                    moveSpeed = 2.3f;
                    preferredRange = 12f;
                    burstSize = 9;
                    burstInterval = 2.6f;
                    shotInterval = 0.085f;
                    scoreValue = 300;
                    transform.localScale = Vector3.one * 1.16f;
                    tint = new Color(0.42f, 0.42f, 0.48f);
                    break;
                case Kind.Sniper:
                    health *= 0.7f;
                    moveSpeed = 3f;
                    preferredRange = 34f;
                    engageRange = 75f;
                    rangeFalloff = 400f;
                    burstSize = 1;
                    burstInterval = 3.6f;
                    damage = 28f;
                    accuracy = 0.55f;
                    reactionTime = 1.3f;
                    aimWarning = 0.9f;
                    scoreValue = 250;
                    tint = new Color(0.55f, 0.78f, 0.42f);
                    break;
                case Kind.Rocketeer:
                    health *= 1.1f;
                    moveSpeed = 3.2f;
                    preferredRange = 24f;
                    engageRange = 60f;
                    burstSize = 1;
                    burstInterval = 5f;
                    damage = 55f;
                    accuracy = 0.6f;
                    reactionTime = 1f;
                    aimWarning = 0.8f;
                    scoreValue = 280;
                    tint = new Color(0.95f, 0.72f, 0.3f);
                    AddLauncherTube();
                    break;
            }
            if (agent != null) agent.speed = moveSpeed;
            if (rig != null && rig.body != null && tint != Color.white)
            {
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", tint);
                rig.body.SetPropertyBlock(block);
            }
        }

        /// <summary>A launcher tube over the rifle, so a rocketeer can be told apart at a glance.</summary>
        private void AddLauncherTube()
        {
            Transform anchor = muzzle != null ? muzzle : eye;
            if (anchor == null) return;
            GameObject tube = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(tube.GetComponent<Collider>());
            tube.name = "Launcher Tube";
            tube.transform.SetParent(anchor, false);
            tube.transform.localPosition = new Vector3(0f, 0.07f, -0.35f);
            tube.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Vector3 parentScale = anchor.lossyScale;
            tube.transform.localScale = new Vector3(0.1f / Mathf.Max(0.01f, parentScale.x), 0.5f / Mathf.Max(0.01f, parentScale.y), 0.1f / Mathf.Max(0.01f, parentScale.z));
            WeaponController weapons = WeaponController.Instance;
            Renderer source = weapons != null && weapons.grenadePrefab != null ? weapons.grenadePrefab.GetComponent<Renderer>() : null;
            if (source != null) tube.GetComponent<Renderer>().sharedMaterial = source.sharedMaterial;
        }

        /// <summary>Guard: stands watch around a spot, unaware of the player until something gives them away.</summary>
        public void BecomeGuard(Vector3 guardPost)
        {
            hunter = false;
            post = guardPost;
            State = Alert.Unaware;
            Awareness = 0f;
            hasLineOfSight = false;
            nextPatrolTime = Time.time + Random.Range(0.5f, 4f);
        }

        /// <summary>Hunter: sent in to find the player. Knows roughly where to look, not exactly where they are.</summary>
        public void BecomeHunter(Vector3 roughPlayerPosition)
        {
            hunter = true;
            State = Alert.Suspicious;
            Awareness = 0f;
            hasLineOfSight = false;
            searchCentre = investigatePoint = Scatter(roughPlayerPosition, 10f);
            searchUntil = float.MaxValue;
            lookUntil = 0f;
        }

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        // ---------- Noise and the stealth summary ----------

        /// <summary>A loud sound (gunshot, explosion): every soldier in earshot who is not already fighting comes to look.</summary>
        public static void Noise(Vector3 position, float radius)
        {
            for (int i = 0; i < All.Count; i++)
            {
                Enemy enemy = All[i];
                if (enemy == null || enemy.IsDead || enemy.State == Alert.Combat) continue;
                float distance = Vector3.Distance(enemy.transform.position, position);
                if (distance > radius) continue;
                enemy.Awareness = Mathf.Max(enemy.Awareness, 0.5f);
                enemy.BecomeSuspicious(Scatter(position, Mathf.Min(6f, distance * 0.15f)));
            }
        }

        /// <summary>How the enemy as a whole stands: counts of fighting and searching soldiers, and the one closest to spotting the player.</summary>
        public static void Summary(out int fighting, out int searching, out Enemy closestToSpotting)
        {
            fighting = 0;
            searching = 0;
            closestToSpotting = null;
            for (int i = 0; i < All.Count; i++)
            {
                Enemy enemy = All[i];
                if (enemy == null || enemy.IsDead) continue;
                if (enemy.State == Alert.Combat) { fighting++; continue; }
                if (enemy.State == Alert.Suspicious) searching++;
                if (enemy.Awareness > 0.02f && (closestToSpotting == null || enemy.Awareness > closestToSpotting.Awareness)) closestToSpotting = enemy;
            }
        }

        private static Vector3 Scatter(Vector3 centre, float radius)
        {
            Vector2 offset = Random.insideUnitCircle * radius;
            Vector3 point = centre + new Vector3(offset.x, 0f, offset.y);
            return NavMesh.SamplePosition(point, out NavMeshHit hit, 4f, NavMesh.AllAreas) ? hit.position : centre;
        }

        private void BecomeSuspicious(Vector3 point)
        {
            if (State == Alert.Combat) return;
            State = Alert.Suspicious;
            searchCentre = investigatePoint = point;
            if (!hunter) searchUntil = Time.time + 14f;
            lookUntil = 0f;
            nextPathTime = 0f;
        }

        /// <summary>The soldier is now sure where the player is. With shout, nearby soldiers are told too.</summary>
        private void EnterCombat(bool shout)
        {
            if (State == Alert.Combat) return;
            bool first = true;
            for (int i = 0; i < All.Count; i++)
                if (All[i] != null && All[i].State == Alert.Combat) { first = false; break; }

            State = Alert.Combat;
            Awareness = 1f;
            hasLineOfSight = false;
            nextSightCheck = 0f;
            lastSeenTime = Time.time;
            PlayerController player = PlayerController.Instance;
            if (player != null) lastKnown = player.transform.position;
            nextBurstTime = Mathf.Max(nextBurstTime, Time.time + 0.3f);

            if (first && GameManager.Instance != null) GameManager.Instance.Notify("YOU HAVE BEEN SPOTTED");
            if (!shout) return;
            foreach (Enemy other in All.ToArray())
            {
                if (other == null || other == this || other.IsDead || other.State == Alert.Combat) continue;
                if (Vector3.Distance(other.transform.position, transform.position) <= 28f) other.EnterCombat(false);
            }
        }

        // ---------- Update ----------

        private void Update()
        {
            if (IsDead) return;

            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null || game == null || game.IsHalted || !agent.isOnNavMesh)
            {
                if (agent.isOnNavMesh) agent.isStopped = true;
                PlayAnimation("Idle");
                if (rig != null) { rig.SetAim(false, Vector3.zero); rig.SetMoveSpeed(0f, false); }
                return;
            }
            agent.isStopped = false;

            Vector3 target = player.AimPoint;
            Vector3 eyePosition = eye != null ? eye.position : transform.position + Vector3.up * 1.6f;
            float distance = Vector3.Distance(eyePosition, target);

            // Eyes and ears, checked a few times per second.
            if (Time.time >= nextSightCheck)
            {
                nextSightCheck = Time.time + SightInterval;
                Sense(player, eyePosition, target, distance);
            }

            switch (State)
            {
                case Alert.Combat: UpdateCombat(player, game, eyePosition, target, distance); break;
                case Alert.Suspicious: UpdateSearch(player); break;
                default: UpdatePatrol(); break;
            }

            // Animation.
            float speed = agent.velocity.magnitude;
            bool running = speed > 0.5f;
            PlayAnimation(running ? "Run" : "Idle");
            if (rig != null)
            {
                rig.SetMoveSpeed(speed, running);
                // Shoulder the rifle once the soldier has reacted to seeing the player.
                rig.SetAim(State == Alert.Combat && hasLineOfSight && Time.time - sightStartTime >= reactionTime * 0.5f, target);
            }
        }

        /// <summary>Can the soldier see the player right now? Darkness, weather, crouching and facing all count until the fight is on.</summary>
        private void Sense(PlayerController player, Vector3 eyePosition, Vector3 target, float distance)
        {
            bool fighting = State == Alert.Combat;
            float range = engageRange * (fighting ? Mathf.Max(0.6f, Atmosphere.VisionScale) : Atmosphere.VisionScale);
            if (!fighting && player.IsCrouching) range *= 0.65f;

            bool sees = false;
            coverPiece = null;
            if (distance <= range &&
                Physics.Raycast(eyePosition, (target - eyePosition).normalized, out RaycastHit hit, Vehicle.Local != null ? distance : range, ~0, QueryTriggerInteraction.Ignore))
            {
                sees = hit.collider.GetComponentInParent<PlayerController>() != null;
                // A player sitting in the jeep is seen when the jeep itself is what the eye line reaches.
                if (!sees && Vehicle.Local != null && hit.collider.GetComponentInParent<Vehicle>() == Vehicle.Local) sees = true;
                // Something the player built is in the way: shoot through it.
                if (!sees && fighting)
                {
                    coverPiece = hit.collider.GetComponentInParent<BuildPiece>();
                    coverPoint = hit.point;
                }
            }
            else if (Vehicle.Local != null && distance <= range)
            {
                // Nothing in the way at all: the player is in the open-topped jeep.
                sees = true;
            }

            if (fighting)
            {
                if (sees && !hasLineOfSight) sightStartTime = Time.time;
                hasLineOfSight = sees;
                if (sees) lastSeenTime = Time.time;
                // For a moment after losing sight the soldier still knows which way the player went.
                if (Time.time - lastSeenTime < 2f) lastKnown = player.transform.position;
                return;
            }

            // Not fighting yet: the player has to be in front of the soldier, or very close.
            Vector3 flat = target - eyePosition;
            flat.y = 0f;
            float facing = Vector3.Angle(transform.forward, flat);
            if (sees && distance > 2.5f && facing > (State == Alert.Suspicious ? 100f : 65f)) sees = false;

            if (sees)
            {
                // Close and in the open is spotted almost at once; far away takes a couple of seconds.
                float gain = SightInterval / Mathf.Lerp(0.3f, 2.4f, distance / Mathf.Max(1f, range));
                if (player.IsCrouching) gain *= 0.6f;
                if (State == Alert.Suspicious) gain *= 1.5f;
                Awareness += gain;
                if (State == Alert.Suspicious) searchCentre = investigatePoint = player.transform.position;
            }
            else
            {
                Awareness = Mathf.Max(0f, Awareness - SightInterval * 0.2f);
            }

            // Footsteps and engines carry.
            float earshot = Vehicle.Local != null || Chopper.Local != null ? 32f
                : player.IsSprinting ? 11f
                : player.IsMoving && !player.IsCrouching && !player.IsSwimming ? 5.5f : 0f;
            if (earshot > 0f && distance < earshot)
            {
                Awareness += SightInterval * 0.8f;
                if (State == Alert.Unaware) BecomeSuspicious(player.transform.position);
                else investigatePoint = player.transform.position;
            }

            if (Awareness >= 1f) EnterCombat(true);
            else if (State == Alert.Unaware && Awareness >= 0.4f) BecomeSuspicious(player.transform.position);
        }

        /// <summary>Unaware: stroll between spots around the post, stopping to look about.</summary>
        private void UpdatePatrol()
        {
            agent.updateRotation = true;
            agent.speed = moveSpeed * 0.4f;
            shotsLeftInBurst = 0;
            bool arrived = !agent.pathPending && (!agent.hasPath || agent.remainingDistance <= agent.stoppingDistance + 0.4f);
            if (!arrived || Time.time < nextPatrolTime) return;
            nextPatrolTime = Time.time + Random.Range(4f, 9f);
            agent.SetDestination(Scatter(post, 7f));
        }

        /// <summary>Suspicious: go to where the sound or movement was, look around, then try somewhere close by.</summary>
        private void UpdateSearch(PlayerController player)
        {
            agent.speed = hunter ? moveSpeed : moveSpeed * 0.6f;
            shotsLeftInBurst = 0;

            Vector3 gap = investigatePoint - transform.position;
            gap.y = 0f;
            float reach = agent.stoppingDistance + 1.5f;
            if (gap.sqrMagnitude > reach * reach)
            {
                agent.updateRotation = true;
                lookUntil = 0f;
                if (Time.time >= nextPathTime)
                {
                    nextPathTime = Time.time + 0.5f;
                    agent.SetDestination(investigatePoint);
                }
                return;
            }

            // On the spot: stand and scan from side to side.
            if (lookUntil <= 0f)
            {
                lookUntil = Time.time + Random.Range(1.5f, 3.5f);
                lookDirection = Random.value < 0.5f ? -1f : 1f;
                agent.ResetPath();
            }
            agent.updateRotation = false;
            transform.Rotate(0f, lookDirection * 55f * Time.deltaTime, 0f);
            if (Time.time < lookUntil) return;

            lookUntil = 0f;
            if (hunter)
            {
                // Sweep on towards where the player is, without knowing the exact spot.
                searchCentre = investigatePoint = Scatter(player.transform.position, 14f);
            }
            else if (Time.time >= searchUntil)
            {
                // Nothing found: back to the post.
                State = Alert.Unaware;
                Awareness = 0f;
                nextPatrolTime = 0f;
            }
            else investigatePoint = Scatter(searchCentre, 7f);
        }

        private void UpdateCombat(PlayerController player, GameManager game, Vector3 eyePosition, Vector3 target, float distance)
        {
            agent.speed = moveSpeed;
            if (hasLineOfSight)
            {
                // Face the player.
                agent.updateRotation = false;
                Vector3 flat = target - transform.position;
                flat.y = 0f;
                if (flat.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 10f * Time.deltaTime);

                if (kind == Kind.Rocketeer && distance < 11f)
                {
                    // Too close for a rocket: back off to get room to fire.
                    if (Time.time >= nextPathTime)
                    {
                        nextPathTime = Time.time + 0.6f;
                        Vector3 away = transform.position - flat.normalized * 9f;
                        if (NavMesh.SamplePosition(away, out NavMeshHit awayHit, 4f, NavMesh.AllAreas)) agent.SetDestination(awayHit.position);
                    }
                }
                else if (distance > preferredRange)
                {
                    if (Time.time >= nextPathTime)
                    {
                        nextPathTime = Time.time + 0.4f;
                        agent.SetDestination(player.transform.position);
                    }
                }
                else if (Time.time >= nextStrafeTime)
                {
                    // Sidestep so the soldier is not a stationary target.
                    nextStrafeTime = Time.time + Random.Range(1.5f, 3.5f);
                    Vector3 side = transform.right * (Random.value < 0.5f ? -1f : 1f) * Random.Range(2.5f, 6f);
                    Vector3 back = -transform.forward * Random.Range(-1f, 2f);
                    if (NavMesh.SamplePosition(transform.position + side + back, out NavMeshHit navHit, 2f, NavMesh.AllAreas))
                        agent.SetDestination(navHit.position);
                }

                UpdateShooting(player, game, eyePosition, target, distance);
                return;
            }

            agent.updateRotation = true;
            if (coverPiece != null) ShootCover(eyePosition);
            else shotsLeftInBurst = 0;
            if (Time.time >= nextPathTime)
            {
                nextPathTime = Time.time + 0.4f;
                agent.SetDestination(lastKnown);
            }

            // Out of sight for a while: the trail has gone cold, so search around the last place the player was seen.
            if (coverPiece == null && Time.time - lastSeenTime > 9f)
            {
                State = Alert.Suspicious;
                Awareness = 0.6f;
                searchCentre = investigatePoint = lastKnown;
                searchUntil = hunter ? float.MaxValue : Time.time + 16f;
                lookUntil = 0f;
            }
        }

        private void PlayAnimation(string state)
        {
            if (animator == null || currentAnimation == state) return;
            currentAnimation = state;
            animator.CrossFadeInFixedTime(state, 0.12f);
        }

        private void UpdateShooting(PlayerController player, GameManager game, Vector3 eyePosition, Vector3 target, float distance)
        {
            if (Time.time - sightStartTime < reactionTime) return;
            // A rocket at arm's length would catch the soldier who fired it.
            if (kind == Kind.Rocketeer && distance < 4f) return;

            if (shotsLeftInBurst == 0 && Time.time >= nextBurstTime)
            {
                shotsLeftInBurst = burstSize;
                nextShotTime = Time.time + aimWarning;
                nextBurstTime = Time.time + aimWarning + burstInterval + Random.Range(-0.3f, 0.5f);
                if (aimWarning > 0f)
                {
                    // Snipers and rocketeers give themselves away: a beam and a click just before they fire.
                    Vector3 lens = muzzle != null ? muzzle.position : eyePosition;
                    Effects.Tracer(lens, target, kind == Kind.Rocketeer ? new Color(1f, 0.6f, 0.1f, 0.9f) : new Color(1f, 0.1f, 0.1f, 0.9f));
                    Effects.Play2D(Effects.ClickClip, 0.7f, kind == Kind.Rocketeer ? 0.8f : 1.6f);
                }
            }

            if (shotsLeftInBurst <= 0 || Time.time < nextShotTime) return;
            shotsLeftInBurst--;
            lastShotTime = Time.time;
            nextShotTime = Time.time + shotInterval;

            Vector3 from = muzzle != null ? muzzle.position : eyePosition;
            if (kind == Kind.Rocketeer)
            {
                FireRocket(player, from);
                return;
            }

            float chance = accuracy * Mathf.Clamp01(1.25f - distance / rangeFalloff);
            if (player.IsSprinting) chance *= 0.55f;
            else if (player.IsMoving) chance *= 0.8f;
            if (player.IsCrouching) chance *= 0.8f;

            Vector3 end;
            if (Random.value < chance)
            {
                end = target;
                game.DamagePlayer(damage, transform.position);
            }
            else
            {
                Vector3 missPoint = target + Random.onUnitSphere * Random.Range(0.6f, 1.4f);
                Vector3 direction = (missPoint - from).normalized;
                end = Physics.Raycast(from, direction, out RaycastHit hit, 120f, ~0, QueryTriggerInteraction.Ignore)
                    ? hit.point
                    : from + direction * 120f;
            }

            Effects.Tracer(from, end, new Color(1f, 0.45f, 0.3f));
            Effects.MuzzleFlash(from, end - from, null, 0.32f);
            Effects.PlayAt(Effects.EnemyShotClip, from, 0.85f, Random.Range(0.94f, 1.06f));
        }

        /// <summary>Rocketeer: a slow rocket at the ground by the player's feet. It can be seen coming and sidestepped.</summary>
        private void FireRocket(PlayerController player, Vector3 from)
        {
            Vector3 aim = player.transform.position + Vector3.up * 0.4f + Random.insideUnitSphere * (1f - accuracy) * 5f;
            Vector3 direction = (aim - from).normalized;
            Rocket rocket = Rocket.Launch(from + direction * 0.5f, direction, false);
            rocket.hostile = true;
            rocket.owner = transform;
            rocket.speed = 24f;
            rocket.radius = 5f;
            rocket.maxDamage = 160f;
            rocket.maxPlayerDamage = damage;
            Effects.MuzzleFlash(from, direction, null, 0.5f);
            Effects.PlayAt(Effects.RocketLaunchClip, from, Effects.HasRocketLaunch ? 1f : 0.6f, Effects.RocketLaunchPitch, 140f);
        }

        /// <summary>Fires bursts into the built piece the player is hiding behind until it breaks.</summary>
        private void ShootCover(Vector3 eyePosition)
        {
            if (kind == Kind.Rocketeer) return;
            if (shotsLeftInBurst == 0 && Time.time >= nextBurstTime)
            {
                shotsLeftInBurst = burstSize;
                nextShotTime = Time.time;
                nextBurstTime = Time.time + burstInterval + Random.Range(-0.3f, 0.5f);
            }
            if (shotsLeftInBurst <= 0 || Time.time < nextShotTime) return;
            shotsLeftInBurst--;
            lastShotTime = Time.time;
            nextShotTime = Time.time + shotInterval;

            Vector3 from = muzzle != null ? muzzle.position : eyePosition;
            Vector3 end = coverPoint + Random.insideUnitSphere * 0.35f;
            Effects.Tracer(from, end, new Color(1f, 0.45f, 0.3f));
            Effects.MuzzleFlash(from, end - from, null, 0.32f);
            Effects.PlayAt(Effects.EnemyShotClip, from, 0.85f, Random.Range(0.94f, 1.06f));
            Effects.Impact(end, (from - end).normalized, false);
            BuildController.Damage(coverPiece, damage * 2f, end);
        }

        /// <summary>Applies damage; returns true if this hit killed the soldier.</summary>
        public bool TakeDamage(float amount, Vector3 hitDirection, bool headshot)
        {
            if (IsDead) return false;
            // A soldier who has not seen it coming is caught off guard.
            bool unaware = State == Alert.Unaware;
            if (State != Alert.Combat) amount *= 2f;
            health -= amount;

            // Being shot alerts the soldier immediately, and those near enough to hear the shout.
            nextBurstTime = Mathf.Min(nextBurstTime, Time.time + 0.4f);

            if (health > 0f)
            {
                EnterCombat(true);
                return false;
            }

            IsDead = true;
            All.Remove(this);
            // Soldiers close by notice a comrade drop and come to look.
            foreach (Enemy other in All.ToArray())
            {
                if (other == null || other.IsDead || other.State == Alert.Combat) continue;
                if (Vector3.Distance(other.transform.position, transform.position) > 14f) continue;
                other.Awareness = Mathf.Max(other.Awareness, 0.5f);
                other.BecomeSuspicious(transform.position);
            }
            if (GameManager.Instance != null)
            {
                GameManager.Instance.AddKill((headshot ? scoreValue + 50 : scoreValue) + (unaware ? 50 : 0), headshot);
                if (unaware) GameManager.Instance.Notify("SILENT KILL  +50");
            }
            if (LootManager.Instance != null) LootManager.Instance.DropFromEnemy(this);

            agent.enabled = false;
            foreach (Collider collider in GetComponentsInChildren<Collider>()) collider.enabled = false;

            if (rig != null)
            {
                rig.Ragdoll(hitDirection * 4f + Vector3.up * 1.2f);
            }
            else
            {
                Rigidbody body = GetComponent<Rigidbody>();
                if (body != null)
                {
                    body.isKinematic = false;
                    body.AddForce(hitDirection * 3.5f + Vector3.up * 1.5f, ForceMode.VelocityChange);
                }
            }
            Destroy(gameObject, 8f);
            return true;
        }
    }
}
