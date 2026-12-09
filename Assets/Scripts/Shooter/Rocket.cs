using UnityEngine;

namespace Shooter
{
    /// <summary>Rocket from the launcher: flies straight, explodes on the first thing it touches.</summary>
    public class Rocket : MonoBehaviour
    {
        public float speed = 48f;
        public float radius = 6.5f;
        public float maxDamage = 420f;
        public float maxPlayerDamage = 80f;
        /// <summary>Multiplayer copy of another player's rocket: shows the blast but deals no damage here.</summary>
        public bool visualOnly;
        /// <summary>Fired by an enemy soldier: it can hit the player, and its blast spares the enemy's own side.</summary>
        public bool hostile;
        /// <summary>Whoever fired it. The rocket passes through their own body on the way out.</summary>
        public Transform owner;

        private float dieAt;
        private float nextPuffTime;

        /// <summary>Creates and fires a rocket.</summary>
        public static Rocket Launch(Vector3 origin, Vector3 direction, bool visualOnly)
        {
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(body.GetComponent<Collider>());
            body.name = "Rocket";
            body.layer = 2;
            body.transform.position = origin;
            body.transform.rotation = Quaternion.LookRotation(direction) * Quaternion.Euler(90f, 0f, 0f);
            body.transform.localScale = new Vector3(0.09f, 0.26f, 0.09f);
            WeaponController weapons = WeaponController.Instance;
            Renderer source = weapons != null && weapons.grenadePrefab != null ? weapons.grenadePrefab.GetComponent<Renderer>() : null;
            if (source != null) body.GetComponent<Renderer>().sharedMaterial = source.sharedMaterial;

            Light glow = body.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.6f, 0.25f);
            glow.range = 6f;
            glow.intensity = 4f;

            if (weapons != null && weapons.arcMaterial != null)
            {
                TrailRenderer trail = body.AddComponent<TrailRenderer>();
                trail.sharedMaterial = weapons.arcMaterial;
                trail.time = 0.35f;
                trail.startWidth = 0.22f;
                trail.endWidth = 0f;
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            Rocket rocket = body.AddComponent<Rocket>();
            rocket.visualOnly = visualOnly;
            rocket.direction = direction.normalized;
            rocket.dieAt = Time.time + 4f;
            return rocket;
        }

        private Vector3 direction;

        private void Update()
        {
            float step = speed * Time.deltaTime;
            Vector3 position = transform.position;
            RaycastHit[] hits = Physics.SphereCastAll(position, 0.12f, direction, step, ~(1 << 2), QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            RaycastHit best = default;
            bool found = false;
            foreach (RaycastHit hit in hits)
            {
                // Never go off on the player who fired it, or on the jeep they are sitting in.
                bool friendly = !visualOnly && !hostile;
                if (owner != null && hit.collider.transform.IsChildOf(owner)) continue;
                if (friendly && hit.collider.GetComponentInParent<PlayerController>() != null) continue;
                if (friendly && Vehicle.Local != null && hit.collider.GetComponentInParent<Vehicle>() == Vehicle.Local) continue;
                if (friendly && Chopper.Local != null && hit.collider.GetComponentInParent<Chopper>() == Chopper.Local) continue;
                if (hit.distance >= nearest) continue;
                nearest = hit.distance;
                best = hit;
                found = true;
            }

            if (found)
            {
                Vector3 point = best.distance > 0f ? best.point : position;
                Drone drone = best.collider.GetComponentInParent<Drone>();
                if (drone != null && !visualOnly && !hostile)
                {
                    bool killed = drone.TakeDamage(650f, point);
                    if (GameManager.Instance != null) GameManager.Instance.RegisterHit(false, killed);
                }
                Helicopter gunship = best.collider.GetComponentInParent<Helicopter>();
                if (gunship != null && !visualOnly && !hostile)
                {
                    bool killed = gunship.TakeDamage(650f, point);
                    if (GameManager.Instance != null) GameManager.Instance.RegisterHit(false, killed);
                }
                Explode(point - direction * 0.2f);
                return;
            }

            transform.position = position + direction * step;
            if (Time.time >= dieAt) Explode(transform.position);
        }

        private void Explode(Vector3 centre)
        {
            Effects.Explosion(centre, radius);
            Grenade.Shake(centre, radius);
            if (!visualOnly) Grenade.Blast(centre, radius, maxDamage, maxPlayerDamage, hostile);
            Destroy(gameObject);
        }
    }
}
