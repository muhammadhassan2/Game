using UnityEngine;
using UnityEngine.AI;

namespace Shooter
{
    /// <summary>
    /// Spawns hostile soldiers for the current mission: a steady stream up to a cap,
    /// out of the player's sight where possible, plus guards placed at specific spots.
    /// </summary>
    public class EnemySpawner : MonoBehaviour
    {
        public static EnemySpawner Instance { get; private set; }

        public Enemy enemyPrefab;
        public Helicopter helicopterPrefab;
        public Drone dronePrefab;
        /// <summary>How many combat drones may be in the air at once. Missions set this after Begin; zero means none.</summary>
        public int MaxDrones { get; set; }
        private float nextDroneTime;
        public float mapHalfSize = 40f;
        public float minDistanceFromPlayer = 26f;
        /// <summary>On large maps: reinforcements arrive around wherever the player is, not around the camp.</summary>
        [System.NonSerialized] public bool aroundPlayer;
        /// <summary>With aroundPlayer: how far from the middle of the map soldiers may appear.</summary>
        [System.NonSerialized] public Rect playArea = new Rect(-160f, -160f, 320f, 320f);

        /// <summary>Most soldiers alive at once. Missions can change this while running.</summary>
        public int MaxAlive { get; set; }
        /// <summary>True once every soldier of a counted wave has been sent in.</summary>
        public bool Finished => remaining == 0;
        /// <summary>Soldiers of the current wave that have not arrived yet (negative when endless).</summary>
        public int Remaining => remaining;

        private bool running;
        private int remaining;      // Soldiers left to spawn; negative means endless.
        private float interval;
        private int difficulty;
        private float nextSpawnTime;

        private void Awake()
        {
            Instance = this;
        }

        /// <summary>Starts reinforcements. total &lt; 0 keeps them coming for the whole mission.</summary>
        public void Begin(int total, int maxAlive, float spawnInterval, int missionDifficulty)
        {
            running = true;
            remaining = total;
            MaxAlive = maxAlive;
            interval = spawnInterval;
            difficulty = missionDifficulty;
            nextSpawnTime = Time.time + 3f;
            MaxDrones = 0;
            nextDroneTime = Time.time + 12f;
        }

        public void StopSpawning()
        {
            running = false;
        }

        public void ClearEnemies()
        {
            running = false;
            foreach (Enemy enemy in FindObjectsByType<Enemy>())
                if (enemy != null) Destroy(enemy.gameObject);
            Enemy.All.Clear();
            MaxDrones = 0;
            foreach (Drone drone in FindObjectsByType<Drone>())
                if (drone != null) Destroy(drone.gameObject);
            Drone.All.Clear();
            foreach (Helicopter gunship in FindObjectsByType<Helicopter>())
                if (gunship != null) Destroy(gunship.gameObject);
        }

        /// <summary>Sends in the gunship. It arrives from beyond the tree line.</summary>
        public Helicopter SpawnHelicopter(float health)
        {
            if (helicopterPrefab == null) return null;
            float angle = Random.Range(0f, Mathf.PI * 2f);
            Vector3 start = new Vector3(Mathf.Cos(angle) * 130f, 45f, Mathf.Sin(angle) * 130f);
            Helicopter gunship = Instantiate(helicopterPrefab, start, Quaternion.LookRotation(-new Vector3(start.x, 0f, start.z)));
            gunship.maxHealth = health;
            return gunship;
        }

        /// <summary>Sends in a combat drone from high up and some way off.</summary>
        public Drone SpawnDrone()
        {
            if (dronePrefab == null) return null;
            PlayerController player = PlayerController.Instance;
            Vector3 centre = player != null ? player.transform.position : Vector3.zero;
            float angle = Random.Range(0f, Mathf.PI * 2f);
            Vector3 start = centre + new Vector3(Mathf.Cos(angle) * 55f, 28f, Mathf.Sin(angle) * 55f);
            return Instantiate(dronePrefab, start, Quaternion.LookRotation(new Vector3(centre.x - start.x, 0f, centre.z - start.z)));
        }

        /// <summary>Chooses a soldier type. Harder missions and later waves mix in more special soldiers.</summary>
        private Enemy.Kind PickKind()
        {
            if (difficulty <= 0) return Enemy.Kind.Rifleman;
            float roll = Random.value;
            float rusher = Mathf.Min(0.26f, 0.1f + 0.04f * difficulty);
            float heavy = difficulty >= 2 ? Mathf.Min(0.16f, 0.03f * difficulty) : 0f;
            float sniper = difficulty >= 3 ? Mathf.Min(0.12f, 0.025f * difficulty) : 0f;
            float rocketeer = difficulty >= 2 ? Mathf.Min(0.1f, 0.025f * difficulty) : 0f;
            if (roll < rusher) return Enemy.Kind.Rusher;
            if (roll < rusher + heavy) return Enemy.Kind.Heavy;
            if (roll < rusher + heavy + sniper) return Enemy.Kind.Sniper;
            if (roll < rusher + heavy + sniper + rocketeer) return Enemy.Kind.Rocketeer;
            return Enemy.Kind.Rifleman;
        }

        private void Update()
        {
            if (!running || enemyPrefab == null) return;
            GameManager game = GameManager.Instance;
            if (game != null && game.IsHalted) return;
            // Drones come in while soldiers are still arriving, never as the last thing standing between waves.
            if (dronePrefab != null && remaining != 0 && Drone.All.Count < MaxDrones && Time.time >= nextDroneTime)
            {
                nextDroneTime = Time.time + 11f;
                SpawnDrone();
            }
            if (remaining == 0 || Enemy.All.Count >= MaxAlive || Time.time < nextSpawnTime) return;

            nextSpawnTime = Time.time + interval;
            if (SpawnHidden() != null && remaining > 0) remaining--;
        }

        /// <summary>Spawns a soldier somewhere away from the player, preferring a spot the player cannot see.</summary>
        private Enemy SpawnHidden()
        {
            PlayerController player = PlayerController.Instance;
            Vector3 playerPosition = player != null ? player.transform.position : Vector3.zero;
            Vector3 playerEye = player != null ? player.AimPoint : Vector3.up;

            bool found = false;
            Vector3 best = Vector3.zero;

            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vector3 candidate = new Vector3(Random.Range(-mapHalfSize, mapHalfSize), 0f, Random.Range(-mapHalfSize, mapHalfSize));
                if (aroundPlayer)
                {
                    candidate.x = Mathf.Clamp(candidate.x + playerPosition.x, playArea.xMin, playArea.xMax);
                    candidate.z = Mathf.Clamp(candidate.z + playerPosition.z, playArea.yMin, playArea.yMax);
                }
                candidate.y = MissionManager.GroundHeight(candidate.x, candidate.z);
                if (!OnForestFloor(candidate, out Vector3 position)) continue;
                if ((position - playerPosition).sqrMagnitude < minDistanceFromPlayer * minDistanceFromPlayer) continue;

                best = position;
                found = true;

                Vector3 head = position + Vector3.up * 1.6f;
                if (Physics.Linecast(playerEye, head, out RaycastHit block, ~0, QueryTriggerInteraction.Ignore) &&
                    block.collider.GetComponentInParent<PlayerController>() == null)
                    break;
            }

            return found ? Create(best, playerPosition, false, false) : null;
        }

        /// <summary>Spawns a soldier near a point, for guards and the commander. They stand watch there, unaware of the player.</summary>
        public Enemy SpawnAt(Vector3 centre, float radius, bool commander)
        {
            if (enemyPrefab == null) return null;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 candidate = new Vector3(centre.x + offset.x, 0f, centre.z + offset.y);
                candidate.y = MissionManager.GroundHeight(candidate.x, candidate.z);
                if (!OnForestFloor(candidate, out Vector3 position)) continue;
                PlayerController player = PlayerController.Instance;
                return Create(position, player != null ? player.transform.position : centre, commander, true);
            }
            return null;
        }

        /// <summary>Spawns a standard soldier near a point with no special type (used for friendly reinforcements).</summary>
        public Enemy SpawnPlain(Vector3 centre, float radius)
        {
            if (enemyPrefab == null) return null;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 candidate = new Vector3(centre.x + offset.x, 0f, centre.z + offset.y);
                candidate.y = MissionManager.GroundHeight(candidate.x, candidate.z);
                if (!OnForestFloor(candidate, out Vector3 position)) continue;
                return Instantiate(enemyPrefab, position, Quaternion.identity);
            }
            return null;
        }

        /// <summary>True if the point is on the navigation mesh and on open ground, not on top of a rock or crate.</summary>
        public static bool OnForestFloor(Vector3 candidate, out Vector3 position)
        {
            position = candidate;
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) return false;
            if (!Physics.Raycast(hit.position + Vector3.up * 0.6f, Vector3.down, out RaycastHit floor, 2f, ~0, QueryTriggerInteraction.Ignore)
                || floor.collider.name != "Ground") return false;
            position = hit.position;
            return true;
        }

        private Enemy Create(Vector3 position, Vector3 lookTarget, bool commander, bool guard)
        {
            Vector3 lookAt = lookTarget - position;
            lookAt.y = 0f;
            Quaternion rotation = lookAt.sqrMagnitude > 0.01f ? Quaternion.LookRotation(lookAt) : Quaternion.identity;
            // Guards are not expecting anyone, so they face any which way.
            if (guard) rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            Enemy enemy = Instantiate(enemyPrefab, position, rotation);
            enemy.health += 8f * difficulty;
            enemy.accuracy = Mathf.Min(0.6f, enemy.accuracy + 0.025f * difficulty);
            enemy.moveSpeed += 0.08f * difficulty;
            if (commander)
            {
                enemy.isCommander = true;
                enemy.health = 420f;
                enemy.accuracy = Mathf.Min(0.7f, enemy.accuracy + 0.12f);
                enemy.scoreValue = 1000;
                enemy.transform.localScale = Vector3.one * 1.06f;
            }
            else
            {
                Enemy.Kind type = PickKind();
                if (type != Enemy.Kind.Rifleman) enemy.Setup(type);
            }
            if (guard) enemy.BecomeGuard(position);
            else enemy.BecomeHunter(lookTarget);
            return enemy;
        }
    }
}
