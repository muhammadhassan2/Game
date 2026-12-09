using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Boss: a gunship that circles above the player and rakes them with its nose gun.
    /// It can be shot down; walls and roofs built by the player stop its bullets.
    /// </summary>
    public class Helicopter : MonoBehaviour
    {
        public static Helicopter Active { get; private set; }

        public Transform mainRotor;
        public Transform tailRotor;
        public Transform gun;
        public float maxHealth = 1400f;
        public float altitude = 26f;
        public float orbitRadius = 16f;
        public float orbitSpeed = 8f;
        public float burstInterval = 4.2f;
        public int burstSize = 14;
        public float shotDamage = 8f;

        public float Health { get; private set; }
        public bool IsDead { get; private set; }

        private float angle;
        private Vector3 velocity;
        private float nextBurstTime;
        private int shotsLeft;
        private float nextShotTime;
        private float fallSpeed;
        private float crashAt;
        private AudioSource rotorSound;
        private GUIStyle labelStyle;

        private void Start()
        {
            Active = this;
            Health = maxHealth;
            angle = Mathf.Atan2(transform.position.z, transform.position.x);
            nextBurstTime = Time.time + 7f;

            rotorSound = gameObject.AddComponent<AudioSource>();
            rotorSound.clip = RotorClip();
            rotorSound.loop = true;
            rotorSound.spatialBlend = 1f;
            rotorSound.rolloffMode = AudioRolloffMode.Linear;
            rotorSound.minDistance = 25f;
            rotorSound.maxDistance = 260f;
            rotorSound.volume = 0.9f;
            rotorSound.dopplerLevel = 0.6f;
            rotorSound.Play();
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        /// <summary>Short looping "chop" made of filtered noise pulses.</summary>
        public static AudioClip RotorClip()
        {
            if (Effects.RealRotor != null) return Effects.RealRotor;
            const int rate = 22050;
            int length = rate / 5;
            float[] samples = new float[length];
            System.Random random = new System.Random(7);
            float low = 0f;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)length;
                float envelope = Mathf.Exp(-t * 7f);
                low = Mathf.Lerp(low, (float)random.NextDouble() * 2f - 1f, 0.12f);
                samples[i] = (low * 1.6f + Mathf.Sin(t * Mathf.PI * 2f * 9f) * 0.25f) * envelope;
            }
            AudioClip clip = AudioClip.Create("Rotor", length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void Update()
        {
            if (mainRotor != null) mainRotor.Rotate(0f, (IsDead ? 500f : 1300f) * Time.deltaTime, 0f, Space.Self);
            if (tailRotor != null) tailRotor.Rotate(1600f * Time.deltaTime, 0f, 0f, Space.Self);

            if (IsDead) { UpdateCrash(); return; }

            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null) return;
            bool halted = game != null && game.IsHalted;

            // Circle the player above the tree tops.
            Vector3 centre = player.transform.position;
            angle += orbitSpeed / orbitRadius * Time.deltaTime;
            Vector3 wanted = centre + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * orbitRadius;
            wanted.y = centre.y + altitude + Mathf.Sin(Time.time * 0.6f) * 1.5f;
            transform.position = Vector3.SmoothDamp(transform.position, wanted, ref velocity, 1.5f, 26f);

            // Nose follows the flight path, tipped toward the player while firing.
            Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
            Vector3 toPlayer = centre - transform.position;
            toPlayer.y = 0f;
            Vector3 facing = shotsLeft > 0 || flat.sqrMagnitude < 4f ? toPlayer : Vector3.Slerp(flat.normalized, toPlayer.normalized, 0.35f);
            if (facing.sqrMagnitude > 0.01f)
            {
                Quaternion look = Quaternion.LookRotation(facing.normalized) * Quaternion.Euler(8f, 0f, 0f);
                transform.rotation = Quaternion.Slerp(transform.rotation, look, 2.5f * Time.deltaTime);
            }

            if (halted) return;
            UpdateGun(player, game, toPlayer.magnitude);
        }

        private void UpdateGun(PlayerController player, GameManager game, float flatDistance)
        {
            if (shotsLeft == 0 && Time.time >= nextBurstTime && flatDistance < 60f)
            {
                shotsLeft = burstSize;
                nextShotTime = Time.time;
                nextBurstTime = Time.time + burstInterval + Random.Range(-0.5f, 0.8f);
            }
            if (shotsLeft <= 0 || Time.time < nextShotTime) return;
            shotsLeft--;
            nextShotTime = Time.time + 0.08f;

            Vector3 from = gun != null ? gun.position : transform.position - transform.up * 1.4f;
            Vector3 aim = player.AimPoint + Random.insideUnitSphere * 1.5f;
            Vector3 direction = (aim - from).normalized;
            Vector3 end = from + direction * 160f;
            if (Physics.Raycast(from, direction, out RaycastHit hit, 160f, ~0, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                BuildPiece piece = hit.collider.GetComponentInParent<BuildPiece>();
                bool hitPlayer = hit.collider.GetComponentInParent<PlayerController>() != null
                    || (Vehicle.Local != null && hit.collider.GetComponentInParent<Vehicle>() == Vehicle.Local);
                if (piece != null) BuildController.Damage(piece, 16f, hit.point);
                else if (hitPlayer && game != null) game.DamagePlayer(shotDamage, transform.position);
                Effects.Impact(hit.point, hit.normal, hitPlayer);
            }
            Effects.Tracer(from, end, new Color(1f, 0.5f, 0.25f));
            Effects.MuzzleFlash(from, direction, null, 0.5f);
            Effects.PlayAt(Effects.HeavyShotClip, from, 1f, Random.Range(0.92f, 1f), 220f);
        }

        /// <summary>Applies damage; returns true if this hit brought the gunship down.</summary>
        public bool TakeDamage(float amount, Vector3 point)
        {
            if (IsDead) return false;
            Health -= amount;
            // The crew reacts to being hit by firing back sooner.
            nextBurstTime = Mathf.Min(nextBurstTime, Time.time + 1.5f);
            if (Health > 0f) return false;

            Health = 0f;
            IsDead = true;
            shotsLeft = 0;
            crashAt = Time.time + 5f;
            Effects.Explosion(point, 4f);
            if (rotorSound != null) rotorSound.pitch = 0.7f;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.AddKill(2000, false);
                GameManager.Instance.ShowBanner("GUNSHIP DESTROYED");
            }
            return true;
        }

        private void UpdateCrash()
        {
            fallSpeed += 14f * Time.deltaTime;
            velocity = Vector3.Lerp(velocity, Vector3.zero, Time.deltaTime);
            transform.position += (new Vector3(velocity.x, 0f, velocity.z) + Vector3.down * fallSpeed) * Time.deltaTime;
            transform.Rotate(0f, 260f * Time.deltaTime, 0f, Space.World);
            transform.Rotate(25f * Time.deltaTime, 0f, 12f * Time.deltaTime, Space.Self);

            float ground = MissionManager.GroundHeight(transform.position.x, transform.position.z);
            if (transform.position.y > ground + 1.2f && Time.time < crashAt) return;

            Vector3 site = new Vector3(transform.position.x, ground + 1f, transform.position.z);
            Effects.Explosion(site, 13f);
            PlayerController player = PlayerController.Instance;
            if (player != null && GameManager.Instance != null)
            {
                float distance = Vector3.Distance(site, player.AimPoint);
                if (distance < 9f) GameManager.Instance.DamagePlayer(50f * (1f - distance / 9f), site);
            }
            foreach (Enemy enemy in Enemy.All.ToArray())
            {
                if (enemy == null || enemy.IsDead) continue;
                if (Vector3.Distance(site, enemy.transform.position) < 9f) enemy.TakeDamage(300f, (enemy.transform.position - site).normalized, false);
            }
            LootManager loot = LootManager.Instance;
            if (loot != null)
            {
                Pickup.Type[] rewards = { Pickup.Type.Health, Pickup.Type.Ammo, Pickup.Type.Grenade, Pickup.Type.Materials };
                for (int i = 0; i < rewards.Length; i++)
                {
                    Pickup pickup = loot.Spawn(rewards[i], site);
                    float spread = i * Mathf.PI * 0.5f;
                    if (pickup != null) pickup.Toss(new Vector3(Mathf.Cos(spread), 0f, Mathf.Sin(spread)) * 2.5f);
                }
            }
            Destroy(gameObject);
        }

        private void OnGUI()
        {
            MissionManager missions = MissionManager.Instance;
            if (IsDead || missions == null || missions.CurrentView != MissionManager.View.Playing) return;
            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, font = missions.bodyFont, alignment = TextAnchor.MiddleCenter };
                labelStyle.normal.textColor = Color.white;
            }
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float cx = Screen.width / scale / 2f;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(cx - 310, 150, 620, 56), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.2f);
            GUI.DrawTexture(new Rect(cx - 290, 188, 580, 8), Texture2D.whiteTexture);
            GUI.color = new Color(0.95f, 0.25f, 0.18f);
            GUI.DrawTexture(new Rect(cx - 290, 188, 580f * Mathf.Clamp01(Health / maxHealth), 8), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(cx - 300, 152, 600, 34), "MERIDIAN GUNSHIP", labelStyle);
            GUI.matrix = Matrix4x4.identity;
        }
    }
}
