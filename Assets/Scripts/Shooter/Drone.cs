using System.Collections.Generic;
using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Enemy combat drone: hovers above the ground, circles the player and fires short bursts.
    /// It is fragile, so a few rifle rounds bring it down, but it is a small, moving target.
    /// </summary>
    public class Drone : MonoBehaviour
    {
        public static readonly List<Drone> All = new List<Drone>();

        public Transform visual;
        public Transform muzzle;
        public float maxHealth = 70f;
        public float hoverHeight = 7f;
        public float standOff = 17f;
        public float orbitSpeed = 5f;
        public float burstInterval = 2.8f;
        public int burstSize = 4;
        public float shotDamage = 5f;
        public int scoreValue = 150;

        public float Health { get; private set; }
        public bool IsDead { get; private set; }

        private float angle;
        private float direction = 1f;
        private Vector3 velocity;
        private float nextBurstTime;
        private int shotsLeft;
        private float nextShotTime;
        private float nextTurnTime;
        private AudioSource hum;
        private static AudioClip humClip;

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Start()
        {
            Health = maxHealth;
            PlayerController player = PlayerController.Instance;
            Vector3 from = player != null ? transform.position - player.transform.position : transform.position;
            angle = Mathf.Atan2(from.z, from.x);
            direction = Random.value < 0.5f ? -1f : 1f;
            nextBurstTime = Time.time + Random.Range(3f, 5f);
            nextTurnTime = Time.time + Random.Range(5f, 10f);

            hum = gameObject.AddComponent<AudioSource>();
            hum.clip = HumClip();
            hum.loop = true;
            hum.spatialBlend = 1f;
            hum.rolloffMode = AudioRolloffMode.Linear;
            hum.minDistance = 4f;
            hum.maxDistance = 60f;
            hum.volume = 0.45f;
            hum.pitch = Random.Range(0.92f, 1.1f);
            hum.Play();
        }

        /// <summary>A looping electric whine: two close tones that beat against each other.</summary>
        private static AudioClip HumClip()
        {
            if (humClip != null) return humClip;
            const int rate = 22050;
            int length = rate / 2;
            float[] samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                samples[i] = (Mathf.Sin(t * Mathf.PI * 2f * 220f) * 0.45f + Mathf.Sin(t * Mathf.PI * 2f * 226f) * 0.35f
                              + Mathf.Sin(t * Mathf.PI * 2f * 440f) * 0.15f) * 0.6f;
            }
            humClip = AudioClip.Create("DroneHum", length, 1, rate, false);
            humClip.SetData(samples, 0);
            return humClip;
        }

        private void Update()
        {
            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null) return;
            bool halted = game != null && game.IsHalted;

            // Circle the player, changing direction now and then so it is harder to lead.
            if (Time.time >= nextTurnTime)
            {
                direction = -direction;
                nextTurnTime = Time.time + Random.Range(4f, 9f);
            }
            Vector3 centre = player.transform.position;
            angle += direction * orbitSpeed / standOff * Time.deltaTime;
            Vector3 wanted = centre + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * standOff;
            float ground = MissionManager.GroundHeight(wanted.x, wanted.z);
            wanted.y = Mathf.Max(ground + hoverHeight, centre.y + hoverHeight * 0.6f) + Mathf.Sin(Time.time * 1.7f + angle) * 0.5f;
            transform.position = Vector3.SmoothDamp(transform.position, wanted, ref velocity, 0.9f, 14f);

            // Nose on the player, body tipped into its own movement.
            Vector3 toPlayer = player.AimPoint - transform.position;
            Vector3 flat = new Vector3(toPlayer.x, 0f, toPlayer.z);
            if (flat.sqrMagnitude > 0.01f)
            {
                Quaternion look = Quaternion.LookRotation(flat.normalized);
                Vector3 local = Quaternion.Inverse(look) * velocity;
                Quaternion tilt = Quaternion.Euler(Mathf.Clamp(local.z * 1.6f, -18f, 18f) + 10f, 0f, Mathf.Clamp(-local.x * 2.2f, -25f, 25f));
                transform.rotation = Quaternion.Slerp(transform.rotation, look * tilt, 5f * Time.deltaTime);
            }

            if (halted) return;
            Fire(player, game, toPlayer);
        }

        private void Fire(PlayerController player, GameManager game, Vector3 toPlayer)
        {
            if (shotsLeft == 0 && Time.time >= nextBurstTime && toPlayer.magnitude < 45f)
            {
                shotsLeft = burstSize;
                nextShotTime = Time.time;
                nextBurstTime = Time.time + burstInterval + Random.Range(-0.4f, 0.9f);
            }
            if (shotsLeft <= 0 || Time.time < nextShotTime) return;
            shotsLeft--;
            nextShotTime = Time.time + 0.11f;

            Vector3 from = muzzle != null ? muzzle.position : transform.position;
            Vector3 aim = player.AimPoint + Random.insideUnitSphere * 1.3f;
            Vector3 shot = (aim - from).normalized;
            Vector3 end = from + shot * 90f;
            if (Physics.Raycast(from, shot, out RaycastHit hit, 90f, ~0, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                BuildPiece piece = hit.collider.GetComponentInParent<BuildPiece>();
                bool hitPlayer = hit.collider.GetComponentInParent<PlayerController>() != null
                    || (Vehicle.Local != null && hit.collider.GetComponentInParent<Vehicle>() == Vehicle.Local);
                if (piece != null) BuildController.Damage(piece, 8f, hit.point);
                else if (hitPlayer && game != null) game.DamagePlayer(shotDamage, transform.position);
                Effects.Impact(hit.point, hit.normal, hitPlayer);
            }
            Effects.Tracer(from, end, new Color(0.4f, 0.9f, 1f));
            Effects.MuzzleFlash(from, shot, null, 0.25f);
            Effects.PlayAt(Effects.EnemyShotClip, from, 0.7f, Random.Range(1.25f, 1.4f));
        }

        /// <summary>Applies damage; returns true if this hit destroyed the drone.</summary>
        public bool TakeDamage(float amount, Vector3 point)
        {
            if (IsDead) return false;
            Health -= amount;
            // A hit drone jinks away and answers sooner.
            direction = -direction;
            nextBurstTime = Mathf.Min(nextBurstTime, Time.time + 0.8f);
            if (Health > 0f) return false;

            IsDead = true;
            Vector3 site = transform.position;
            Effects.Explosion(site, 3.5f);
            if (GameManager.Instance != null) GameManager.Instance.AddKill(scoreValue, false);
            LootManager loot = LootManager.Instance;
            if (loot != null && Random.value < 0.45f)
            {
                Vector3 ground = new Vector3(site.x, MissionManager.GroundHeight(site.x, site.z), site.z);
                loot.Spawn(Random.value < 0.7f ? Pickup.Type.Ammo : Pickup.Type.Materials, ground);
            }
            Destroy(gameObject);
            return true;
        }
    }
}
