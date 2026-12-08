using System.Collections.Generic;
using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Something lying on the ground that the player collects by walking (or driving) over it:
    /// ammunition, a medkit, a grenade, building materials or a weapon.
    /// </summary>
    public class Pickup : MonoBehaviour
    {
        public enum Type { Ammo, Health, Grenade, Materials, Weapon }

        public static readonly List<Pickup> All = new List<Pickup>();

        public Type type;
        /// <summary>Which weapon this is, for Type.Weapon (index into WeaponController.weapons).</summary>
        public int weaponIndex;
        /// <summary>The part that spins and bobs.</summary>
        public Transform visual;
        public float lifetime = 60f;

        private float spawnTime;
        private float baseHeight;
        private Vector3 hop;

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Start()
        {
            spawnTime = Time.time;
            if (visual != null) baseHeight = visual.localPosition.y;
        }

        /// <summary>Makes the pickup pop out sideways when it is dropped.</summary>
        public void Toss(Vector3 offset)
        {
            hop = offset;
        }

        private void Update()
        {
            float age = Time.time - spawnTime;
            if (age > lifetime) { Destroy(gameObject); return; }

            // Slide out from where it was dropped, then settle on the ground.
            if (hop.sqrMagnitude > 0.0001f)
            {
                Vector3 step = hop * Mathf.Min(1f, 5f * Time.deltaTime);
                hop -= step;
                Vector3 position = transform.position + step;
                position.y = MissionManager.GroundHeight(position.x, position.z);
                transform.position = position;
            }

            if (visual != null)
            {
                visual.Rotate(0f, 90f * Time.deltaTime, 0f, Space.World);
                Vector3 local = visual.localPosition;
                local.y = baseHeight + Mathf.Sin(age * 2.4f) * 0.06f;
                visual.localPosition = local;
                // Blink shortly before it disappears.
                bool show = lifetime - age > 6f || Mathf.Repeat(age * 4f, 1f) > 0.35f;
                if (visual.gameObject.activeSelf != show) visual.gameObject.SetActive(show);
            }

            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null || game == null || game.IsHalted || age < 0.4f) return;
            Vector3 gap = player.transform.position - transform.position;
            if (Mathf.Abs(gap.y) > 3f) return;
            gap.y = 0f;
            if (gap.sqrMagnitude > 1.7f * 1.7f) return;
            if (Collect(game)) Destroy(gameObject);
        }

        /// <summary>Gives the player what this is. Returns false if they have no room for it, so it stays.</summary>
        private bool Collect(GameManager game)
        {
            WeaponController weapons = WeaponController.Instance;
            switch (type)
            {
                case Type.Ammo:
                    if (weapons == null || !weapons.RefillReserve(0.3f)) return false;
                    game.Notify("+ AMMUNITION");
                    break;
                case Type.Health:
                    if (!game.Heal(45f)) return false;
                    game.Notify("+ 45 HEALTH");
                    break;
                case Type.Grenade:
                    if (weapons == null || weapons.Grenades >= weapons.MaxGrenades) return false;
                    weapons.AddGrenade();
                    game.Notify("+ GRENADE");
                    break;
                case Type.Materials:
                    if (BuildController.Instance == null) return false;
                    BuildController.Instance.AddMaterials(30);
                    game.Notify("+ 30 MATERIALS");
                    break;
                case Type.Weapon:
                    if (weapons == null || weaponIndex < 0 || weaponIndex >= weapons.weapons.Length) return false;
                    string name = weapons.weapons[weaponIndex].displayName.ToUpper();
                    if (weapons.Give(weaponIndex)) game.ShowBanner("NEW WEAPON:  " + name);
                    else game.Notify("+ " + name + " AMMUNITION");
                    break;
            }
            Effects.Play2D(Effects.ReloadClip, 0.35f, 1.5f);
            return true;
        }
    }
}
