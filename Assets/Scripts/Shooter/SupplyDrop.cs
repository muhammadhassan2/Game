using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// A supply container coming down under a parachute. When it reaches the ground it is
    /// replaced by a supply crate the player can open.
    /// </summary>
    public class SupplyDrop : MonoBehaviour
    {
        public Transform canopy;
        public float fallSpeed = 9f;

        /// <summary>Where it should land (set by the aircraft).</summary>
        [System.NonSerialized] public Vector3 landing;
        /// <summary>Sideways speed carried over from the aircraft; it dies away as the parachute opens.</summary>
        [System.NonSerialized] public Vector3 drift;

        private float age;

        private void Update()
        {
            GameManager game = GameManager.Instance;
            if (game != null && game.IsHalted) return;
            float dt = Time.deltaTime;
            age += dt;

            // The parachute opens over the first second, then the container swings gently beneath it.
            float open = Mathf.Clamp01(age / 1.1f);
            if (canopy != null) canopy.localScale = Vector3.one * Mathf.Lerp(0.15f, 1f, open);
            drift = Vector3.Lerp(drift, Vector3.zero, 1.6f * dt);

            Vector3 position = transform.position + drift * dt;
            // Steer toward the landing point so the crate arrives where it was called.
            Vector3 flat = new Vector3(landing.x - position.x, 0f, landing.z - position.z);
            position += Vector3.ClampMagnitude(flat, 6f * dt * open);
            position.y -= Mathf.Lerp(22f, fallSpeed, open) * dt;
            transform.position = position;
            transform.rotation = Quaternion.Euler(Mathf.Sin(age * 1.9f) * 5f * open, transform.eulerAngles.y + 14f * dt, Mathf.Sin(age * 1.4f + 1f) * 6f * open);

            float ground = MissionManager.GroundHeight(position.x, position.z);
            if (position.y > ground + 0.4f) return;

            Vector3 spot = new Vector3(position.x, ground, position.z);
            LootManager loot = LootManager.Instance;
            LootCrate crate = loot != null ? loot.SpawnCrate(spot, 2.5f) : null;
            if (crate == null && loot != null) crate = loot.SpawnCrate(landing, 6f);
            Effects.BodyFall(spot);
            if (game != null) game.Notify(crate != null ? "SUPPLY DROP landed  -  F to open" : "The supply drop was lost");
            Destroy(gameObject);
        }
    }
}
