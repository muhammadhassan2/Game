using UnityEngine;
using UnityEngine.AI;

namespace Shooter
{
    /// <summary>
    /// Friendly soldier called in as a killstreak reward. Stays near the player,
    /// shoots hostile soldiers he can see, and leaves after a while.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Ally : MonoBehaviour
    {
        public Transform eye;
        public Transform muzzle;
        public Animator animator;
        public SoldierRig rig;
        public float lifetime = 75f;
        public float range = 40f;
        public float damage = 24f;
        public float accuracy = 0.65f;

        private NavMeshAgent agent;
        private Enemy target;
        private float leaveAt;
        private float nextScanTime;
        private float nextBurstTime;
        private float nextShotTime;
        private float nextPathTime;
        private int shotsLeft;
        private string currentAnimation = "";

        /// <summary>Turns a freshly spawned hostile soldier into an ally.</summary>
        public static Ally Convert(Enemy soldier)
        {
            GameObject body = soldier.gameObject;
            Transform eye = soldier.eye, muzzle = soldier.muzzle;
            Animator animator = soldier.animator;
            SoldierRig rig = soldier.rig;
            soldier.enabled = false;
            Enemy.All.Remove(soldier);
            Destroy(soldier);

            Ally ally = body.AddComponent<Ally>();
            ally.eye = eye;
            ally.muzzle = muzzle;
            ally.animator = animator;
            ally.rig = rig;
            body.name = "Ally";

            // Friendly soldiers wear a lighter, blue-grey uniform.
            if (rig != null && rig.body != null)
            {
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", new Color(0.6f, 0.78f, 1f));
                rig.body.SetPropertyBlock(block);
            }
            return ally;
        }

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.speed = 5.2f;
            agent.stoppingDistance = 3.5f;
            leaveAt = Time.time + lifetime;
        }

        private void Update()
        {
            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null || game == null || !agent.isOnNavMesh) return;
            if (game.IsHalted)
            {
                agent.isStopped = true;
                Play("Idle");
                return;
            }
            agent.isStopped = false;

            if (Time.time >= leaveAt)
            {
                game.Notify("Your reinforcement has pulled back");
                Destroy(gameObject);
                return;
            }

            Vector3 eyePosition = eye != null ? eye.position : transform.position + Vector3.up * 1.6f;

            // Pick the nearest hostile soldier in sight a few times per second.
            if (Time.time >= nextScanTime)
            {
                nextScanTime = Time.time + 0.3f;
                target = null;
                float best = range * range;
                foreach (Enemy enemy in Enemy.All)
                {
                    if (enemy == null || enemy.IsDead) continue;
                    Vector3 chest = enemy.transform.position + Vector3.up * 1.2f;
                    float gap = (chest - eyePosition).sqrMagnitude;
                    if (gap >= best) continue;
                    if (Physics.Linecast(eyePosition, chest, out RaycastHit hit, ~(1 << 2), QueryTriggerInteraction.Ignore)
                        && hit.collider.GetComponentInParent<Enemy>() != enemy) continue;
                    best = gap;
                    target = enemy;
                }
            }

            // Keep close to the player.
            if (Time.time >= nextPathTime)
            {
                nextPathTime = Time.time + 0.5f;
                agent.SetDestination(player.transform.position);
            }

            if (target != null && !target.IsDead)
            {
                Vector3 chest = target.transform.position + Vector3.up * 1.2f;
                agent.updateRotation = false;
                Vector3 flat = chest - transform.position;
                flat.y = 0f;
                if (flat.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 10f * Time.deltaTime);
                Shoot(eyePosition, chest);
            }
            else
            {
                agent.updateRotation = true;
                shotsLeft = 0;
            }

            float speed = agent.velocity.magnitude;
            bool running = speed > 0.5f;
            Play(running ? "Run" : "Idle");
            if (rig != null)
            {
                rig.SetMoveSpeed(speed, running);
                rig.SetAim(target != null, target != null ? target.transform.position + Vector3.up * 1.2f : Vector3.zero);
            }
        }

        private void Shoot(Vector3 eyePosition, Vector3 chest)
        {
            if (shotsLeft == 0 && Time.time >= nextBurstTime)
            {
                shotsLeft = 3;
                nextShotTime = Time.time;
                nextBurstTime = Time.time + Random.Range(1f, 1.5f);
            }
            if (shotsLeft <= 0 || Time.time < nextShotTime) return;
            shotsLeft--;
            nextShotTime = Time.time + 0.11f;

            Vector3 from = muzzle != null ? muzzle.position : eyePosition;
            Vector3 end = chest + Random.insideUnitSphere * 0.5f;
            if (Random.value < accuracy)
            {
                end = chest;
                target.TakeDamage(damage, (chest - from).normalized, false);
                Effects.Impact(chest, (from - chest).normalized, true);
            }
            Effects.Tracer(from, end, new Color(0.6f, 0.85f, 1f));
            Effects.MuzzleFlash(from, end - from, null, 0.3f);
            Effects.PlayAt(Effects.ShotClip, from, 0.7f, Random.Range(0.95f, 1.05f));
        }

        private void Play(string state)
        {
            if (animator == null || currentAnimation == state) return;
            currentAnimation = state;
            animator.CrossFadeInFixedTime(state, 0.12f);
        }
    }
}
