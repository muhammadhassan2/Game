using UnityEngine;

namespace Shooter
{
    /// <summary>Creates pickups and supply crates: drops from dead soldiers, crates around the forest.</summary>
    public class LootManager : MonoBehaviour
    {
        public static LootManager Instance { get; private set; }

        [Header("Assigned by the scene builder")]
        public Pickup ammoPrefab;
        public Pickup healthPrefab;
        public Pickup grenadePrefab;
        public Pickup materialsPrefab;
        /// <summary>One entry per weapon in WeaponController.weapons; empty for weapons that are never dropped.</summary>
        public Pickup[] weaponPrefabs = new Pickup[0];
        public LootCrate cratePrefab;

        private void Awake()
        {
            Instance = this;
        }

        public Pickup Spawn(Pickup.Type type, Vector3 position, int weaponIndex = -1)
        {
            Pickup prefab = null;
            switch (type)
            {
                case Pickup.Type.Ammo: prefab = ammoPrefab; break;
                case Pickup.Type.Health: prefab = healthPrefab; break;
                case Pickup.Type.Grenade: prefab = grenadePrefab; break;
                case Pickup.Type.Materials: prefab = materialsPrefab; break;
                case Pickup.Type.Weapon:
                    if (weaponIndex >= 0 && weaponIndex < weaponPrefabs.Length) prefab = weaponPrefabs[weaponIndex];
                    if (prefab == null) { prefab = ammoPrefab; type = Pickup.Type.Ammo; }
                    break;
            }
            if (prefab == null) return null;

            position.y = MissionManager.GroundHeight(position.x, position.z);
            Pickup pickup = Instantiate(prefab, position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            pickup.type = type;
            pickup.weaponIndex = weaponIndex;
            return pickup;
        }

        /// <summary>What a soldier leaves behind. Special soldiers always drop something good.</summary>
        public void DropFromEnemy(Enemy enemy)
        {
            if (enemy == null) return;
            Vector3 position = enemy.transform.position;
            WeaponController weapons = WeaponController.Instance;

            switch (enemy.kind)
            {
                case Enemy.Kind.Heavy:
                    Toss(Spawn(Pickup.Type.Weapon, position, FindWeapon(weapons, "AK")));
                    Toss(Spawn(Pickup.Type.Materials, position));
                    return;
                case Enemy.Kind.Sniper:
                    Toss(Spawn(Pickup.Type.Weapon, position, FindWeapon(weapons, "Marksman")));
                    return;
            }
            if (enemy.isCommander)
            {
                Toss(Spawn(Pickup.Type.Health, position));
                Toss(Spawn(Pickup.Type.Ammo, position));
                return;
            }

            float roll = Random.value;
            if (roll < 0.3f) Spawn(Pickup.Type.Ammo, position);
            else if (roll < 0.42f) Spawn(Pickup.Type.Health, position);
            else if (roll < 0.5f) Spawn(Pickup.Type.Grenade, position);
            else if (roll < 0.58f) Spawn(Pickup.Type.Materials, position);
        }

        private static void Toss(Pickup pickup)
        {
            if (pickup == null) return;
            Vector2 offset = Random.insideUnitCircle.normalized * Random.Range(0.8f, 1.5f);
            pickup.Toss(new Vector3(offset.x, 0f, offset.y));
        }

        private static int FindWeapon(WeaponController weapons, string namePart)
        {
            if (weapons == null) return -1;
            for (int i = 0; i < weapons.weapons.Length; i++)
                if (weapons.weapons[i].displayName.Contains(namePart)) return i;
            return -1;
        }

        /// <summary>Hides supply crates around the forest, away from the camp and from each other.</summary>
        public void SpawnCrates(int count)
        {
            for (int i = 0; i < count; i++)
            {
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    Vector3 candidate = new Vector3(Random.Range(-38f, 38f), 0f, Random.Range(-38f, 38f));
                    if (candidate.magnitude < 16f) continue;
                    if (!ClearOfCrates(candidate, 18f)) continue;
                    if (SpawnCrate(candidate, 0.5f) != null) break;
                }
            }
        }

        /// <summary>Drops one crate close to a point (the reward between survival waves).</summary>
        public LootCrate SpawnCrate(Vector3 near, float radius)
        {
            if (cratePrefab == null) return null;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 candidate = new Vector3(near.x + offset.x, 0f, near.z + offset.y);
                candidate.y = MissionManager.GroundHeight(candidate.x, candidate.z);
                if (!EnemySpawner.OnForestFloor(candidate, out Vector3 position)) continue;
                // Leave room around the crate so it does not sit inside a tree or rock.
                if (Physics.CheckBox(position + Vector3.up * 1.1f, new Vector3(0.9f, 0.6f, 0.9f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) continue;
                position.y = MissionManager.GroundHeight(position.x, position.z);
                return Instantiate(cratePrefab, position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            }
            return null;
        }

        private static bool ClearOfCrates(Vector3 point, float distance)
        {
            foreach (LootCrate crate in LootCrate.All)
            {
                Vector3 gap = crate.transform.position - point;
                gap.y = 0f;
                if (gap.sqrMagnitude < distance * distance) return false;
            }
            return true;
        }

        /// <summary>Removes every pickup and crate (mission end, multiplayer start).</summary>
        public static void ClearAll()
        {
            foreach (Pickup pickup in Pickup.All.ToArray())
                if (pickup != null) Destroy(pickup.gameObject);
            foreach (LootCrate crate in LootCrate.All.ToArray())
                if (crate != null) Destroy(crate.gameObject);
            // Forget them straight away, so new crates placed this frame do not avoid the old ones.
            Pickup.All.Clear();
            LootCrate.All.Clear();
        }
    }
}
