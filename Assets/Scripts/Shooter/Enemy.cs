using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Shooter
{
    /// <summary>
    /// Hostile soldier: paths to the player on the navigation mesh, holds at range,
    /// strafes, and fires bursts when it has line of sight.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Enemy : MonoBehaviour
    {
        public static readonly List<Enemy> All = new List<Enemy>();

        /// <summary>Rifleman: the standard soldier. Rusher: fast, weak, fights up close.
        /// Heavy: slow, armoured, long bursts. Sniper: stays far away, one hard-hitting shot.</summary>
        public enum Kind { Rifleman, Rusher, Heavy, Sniper }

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

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.speed = moveSpeed;
            nextBurstTime = Time.time + Random.Range(0.3f, 1.2f);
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
            }
            if (agent != null) agent.speed = moveSpeed;
            if (rig != null && rig.body != null && tint != Color.white)
            {
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", tint);
                rig.body.SetPropertyBlock(block);
            }
        }

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); }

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
            agent.speed = moveSpeed;

            Vector3 target = player.AimPoint;
            Vector3 eyePosition = eye != null ? eye.position : transform.position + Vector3.up * 1.6f;
            float distance = Vector3.Distance(eyePosition, target);

            // Line of sight, checked a few times per second.
            if (Time.time >= nextSightCheck)
            {
                nextSightCheck = Time.time + 0.15f;
                bool sees = false;
                if (distance <= engageRange &&
                    Physics.Raycast(eyePosition, (target - eyePosition).normalized, out RaycastHit hit, Vehicle.Local != null ? distance : engageRange, ~0, QueryTriggerInteraction.Ignore))
                {
                    sees = hit.collider.GetComponentInParent<PlayerController>() != null;
                    // A player sitting in the jeep is seen when the jeep itself is what the eye line reaches.
                    if (!sees && Vehicle.Local != null && hit.collider.GetComponentInParent<Vehicle>() == Vehicle.Local) sees = true;
                    // Something the player built is in the way: shoot through it.
                    coverPiece = sees ? null : hit.collider.GetComponentInParent<BuildPiece>();
                    coverPoint = hit.point;
                }
                else
                {
                    coverPiece = null;
                    // Nothing in the way at all: the player is in the open-topped jeep.
                    if (Vehicle.Local != null && distance <= engageRange) sees = true;
                }
                if (sees && !hasLineOfSight) sightStartTime = Time.time;
                hasLineOfSight = sees;
            }

            if (hasLineOfSight)
            {
                // Face the player.
                agent.updateRotation = false;
                Vector3 flat = target - transform.position;
                flat.y = 0f;
                if (flat.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 10f * Time.deltaTime);

                if (distance > preferredRange)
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
            }
            else
            {
                agent.updateRotation = true;
                if (coverPiece != null) ShootCover(eyePosition);
                else shotsLeftInBurst = 0;
                if (Time.time >= nextPathTime)
                {
                    nextPathTime = Time.time + 0.4f;
                    agent.SetDestination(player.transform.position);
                }
            }

            // Animation.
            float speed = agent.velocity.magnitude;
            bool running = speed > 0.5f;
            PlayAnimation(running ? "Run" : "Idle");
            if (rig != null)
            {
                rig.SetMoveSpeed(speed, running);
                // Shoulder the rifle once the soldier has reacted to seeing the player.
                rig.SetAim(hasLineOfSight && Time.time - sightStartTime >= reactionTime * 0.5f, target);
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

            if (shotsLeftInBurst == 0 && Time.time >= nextBurstTime)
            {
                shotsLeftInBurst = burstSize;
                nextShotTime = Time.time + aimWarning;
                nextBurstTime = Time.time + aimWarning + burstInterval + Random.Range(-0.3f, 0.5f);
                if (aimWarning > 0f)
                {
                    // Snipers give themselves away: a red beam and a click just before they fire.
                    Vector3 lens = muzzle != null ? muzzle.position : eyePosition;
                    Effects.Tracer(lens, target, new Color(1f, 0.1f, 0.1f, 0.9f));
                    Effects.Play2D(Effects.ClickClip, 0.7f, 1.6f);
                }
            }

            if (shotsLeftInBurst <= 0 || Time.time < nextShotTime) return;
            shotsLeftInBurst--;
            lastShotTime = Time.time;
            nextShotTime = Time.time + shotInterval;

            float chance = accuracy * Mathf.Clamp01(1.25f - distance / rangeFalloff);
            if (player.IsSprinting) chance *= 0.55f;
            else if (player.IsMoving) chance *= 0.8f;
            if (player.IsCrouching) chance *= 0.8f;

            Vector3 from = muzzle != null ? muzzle.position : eyePosition;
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

        /// <summary>Fires bursts into the built piece the player is hiding behind until it breaks.</summary>
        private void ShootCover(Vector3 eyePosition)
        {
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
            health -= amount;

            // Being shot alerts the soldier immediately.
            nextBurstTime = Mathf.Min(nextBurstTime, Time.time + 0.4f);

            if (health > 0f) return false;

            IsDead = true;
            All.Remove(this);
            if (GameManager.Instance != null) GameManager.Instance.AddKill(headshot ? scoreValue + 50 : scoreValue, headshot);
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
