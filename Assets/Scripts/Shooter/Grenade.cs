using UnityEngine;

namespace Shooter
{
    /// <summary>Thrown frag grenade: bounces, then explodes and damages everything nearby.</summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Grenade : MonoBehaviour
    {
        public float fuseTime = 2.6f;
        public float radius = 7f;
        public float maxDamage = 160f;
        public float maxPlayerDamage = 70f;
        /// <summary>Multiplayer copy of another player's grenade: shows the blast but deals no damage here.</summary>
        public bool visualOnly;

        private float explodeTime;
        private float nextBeepTime;
        private float lastBounceTime;
        private Light warningLight;
        private GUIStyle warningStyle;

        public void Throw(Vector3 velocity)
        {
            Rigidbody body = GetComponent<Rigidbody>();
            body.AddForce(velocity, ForceMode.VelocityChange);
            body.AddTorque(Random.insideUnitSphere * 4f, ForceMode.VelocityChange);
            explodeTime = Time.time + fuseTime;
        }

        private void Awake()
        {
            explodeTime = Time.time + fuseTime;

            // Bounces a little, then settles instead of rolling away.
            Collider shell = GetComponent<Collider>();
            if (shell != null) shell.material = new PhysicsMaterial("Grenade") { bounciness = 0.32f, dynamicFriction = 0.8f, staticFriction = 0.8f };
            Rigidbody body = GetComponent<Rigidbody>();
            body.angularDamping = 2.5f;
            body.linearDamping = 0.05f;

            // Red light that blinks faster as the fuse runs down.
            warningLight = gameObject.AddComponent<Light>();
            warningLight.type = LightType.Point;
            warningLight.color = new Color(1f, 0.15f, 0.1f);
            warningLight.range = 3f;
            warningLight.intensity = 0f;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.relativeVelocity.magnitude < 1.5f || Time.time - lastBounceTime < 0.12f) return;
            lastBounceTime = Time.time;
            float volume = Mathf.Clamp01(collision.relativeVelocity.magnitude / 12f);
            Effects.PlayAt(Effects.ClickClip, transform.position, 0.4f + volume * 0.6f, Random.Range(0.55f, 0.7f));
        }

        /// <summary>Warns the player when a live grenade is close enough to hurt them.</summary>
        private void OnGUI()
        {
            PlayerController player = PlayerController.Instance;
            Camera view = Camera.main;
            MissionManager missions = MissionManager.Instance;
            if (player == null || view == null || (missions != null && !missions.IsPlaying)) return;
            float distance = Vector3.Distance(player.AimPoint, transform.position);
            if (distance > radius + 1f) return;
            Vector3 screen = view.WorldToScreenPoint(transform.position + Vector3.up * 0.3f);
            if (screen.z < 0f) return;
            if (warningStyle == null)
            {
                warningStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter, font = missions != null ? missions.bodyFont : null };
                warningStyle.normal.textColor = Color.white;
            }
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float x = screen.x / scale, y = (Screen.height - screen.y) / scale;
            GUI.color = new Color(1f, 0.25f, 0.15f, 0.95f);
            GUI.DrawTexture(new Rect(x - 7, y - 7, 14, 14), Texture2D.whiteTexture);
            GUI.Label(new Rect(x - 100, y - 38, 200, 28), "GRENADE  " + Mathf.Max(0f, explodeTime - Time.time).ToString("0.0"), warningStyle);
            GUI.color = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }

        /// <summary>The blast shakes the view of a player who is near it.</summary>
        private void ShakeView(Vector3 center)
        {
            Shake(center, radius);
        }

        public static void Shake(Vector3 center, float radius)
        {
            PlayerController player = PlayerController.Instance;
            if (player == null) return;
            float strength = 1f - Vector3.Distance(center, player.AimPoint) / (radius * 3.5f);
            if (strength > 0f) player.AddRecoil(3f * strength, Random.Range(-3f, 3f) * strength);
        }

        /// <summary>
        /// Damage of an explosion to everything around it: soldiers, other players, the gunship,
        /// vehicles, built pieces and the player. Used by grenades, rockets and airstrikes.
        /// </summary>
        public static void Blast(Vector3 center, float radius, float maxDamage, float maxPlayerDamage, bool hostile = false)
        {
            GameManager game = GameManager.Instance;

            // An explosion is heard a long way off.
            if (!hostile) Enemy.Noise(center, 70f);

            // Multiplayer: the thrower reports who the blast caught; the host applies the damage.
            if (NetPlayer.Local != null && !hostile)
            {
                foreach (NetPlayer other in NetPlayer.All.ToArray())
                {
                    if (other == null || other == NetPlayer.Local || other.IsDead) continue;
                    Vector3 chest = other.transform.position + Vector3.up;
                    float gap = Vector3.Distance(center, chest);
                    if (gap > radius) continue;
                    if (NetPlayer.ReportLocalHit(other, maxDamage * (1f - gap / radius), false, (chest - center).normalized) && game != null)
                        game.RegisterHit(false, false);
                }
            }

            // Built pieces close to the blast are smashed.
            float breakRadius = radius * 0.6f;
            foreach (BuildPiece piece in BuildPiece.All.ToArray())
            {
                if (piece == null) continue;
                Collider body = piece.GetComponentInChildren<Collider>();
                float gap = Vector3.Distance(center, body != null ? body.ClosestPoint(center) : piece.transform.position);
                if (gap < breakRadius) BuildController.Damage(piece, 260f * (1f - gap / breakRadius), center);
            }

            // An enemy's own rocket spares its side: only the player, vehicles and built pieces are hurt.
            foreach (Enemy enemy in hostile ? new Enemy[0] : Enemy.All.ToArray())
            {
                if (enemy == null || enemy.IsDead) continue;
                Vector3 target = enemy.transform.position + Vector3.up;
                float distance = Vector3.Distance(center, target);
                if (distance > radius) continue;
                bool killed = enemy.TakeDamage(maxDamage * (1f - distance / radius), (target - center).normalized, false);
                if (game != null) game.RegisterHit(false, killed);
            }

            foreach (Drone drone in hostile ? new Drone[0] : Drone.All.ToArray())
            {
                if (drone == null || drone.IsDead) continue;
                float distance = Vector3.Distance(center, drone.transform.position);
                float reach = radius + 1.5f;
                if (distance > reach) continue;
                bool killed = drone.TakeDamage(maxDamage * (1f - distance / reach), drone.transform.position);
                if (game != null) game.RegisterHit(false, killed);
            }

            Helicopter gunship = Helicopter.Active;
            if (gunship != null && !gunship.IsDead && !hostile)
            {
                float distance = Vector3.Distance(center, gunship.transform.position);
                float reach = radius + 3f;
                if (distance < reach)
                {
                    bool killed = gunship.TakeDamage(maxDamage * (1f - distance / reach), gunship.transform.position);
                    if (game != null) game.RegisterHit(false, killed);
                }
            }

            foreach (Vehicle vehicle in Vehicle.All)
            {
                float distance = Vector3.Distance(center, vehicle.transform.position + Vector3.up * 0.8f);
                if (distance < radius) Vehicle.Damage(vehicle, maxDamage * 0.6f * (1f - distance / radius));
            }

            PlayerController player = PlayerController.Instance;
            if (player != null && game != null)
            {
                float distance = Vector3.Distance(center, player.AimPoint);
                if (distance < radius) game.DamagePlayer(maxPlayerDamage * (1f - distance / radius), center);
            }
        }

        private void Update()
        {
            if (Time.time >= explodeTime) { Explode(); return; }

            // Beep and blink: slow at first, rapid just before it goes off.
            float left = explodeTime - Time.time;
            if (Time.time >= nextBeepTime)
            {
                nextBeepTime = Time.time + Mathf.Clamp(left * 0.22f, 0.07f, 0.45f);
                Effects.PlayAt(Effects.HitClip, transform.position, 0.5f, 1.2f);
                if (warningLight != null) warningLight.intensity = 3.5f;
            }
            else if (warningLight != null) warningLight.intensity = Mathf.MoveTowards(warningLight.intensity, 0f, 30f * Time.deltaTime);
        }

        private void Explode()
        {
            Vector3 center = transform.position;
            ShakeView(center);
            if (visualOnly)
            {
                Effects.Explosion(center, radius);
                Destroy(gameObject);
                return;
            }

            Blast(center, radius, maxDamage, maxPlayerDamage);

            Effects.Explosion(center, radius);
            Destroy(gameObject);
        }
    }
}
