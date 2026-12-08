using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>A supply crate hidden in the forest. Opening it (F) throws out a weapon or supplies.</summary>
    public class LootCrate : MonoBehaviour
    {
        public static readonly List<LootCrate> All = new List<LootCrate>();

        /// <summary>Marker that shows the crate has not been opened yet.</summary>
        public GameObject glow;
        public Renderer[] renderers;

        public bool Opened { get; private set; }

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Update()
        {
            if (glow != null && glow.activeSelf)
                glow.transform.localRotation = Quaternion.Euler(0f, Time.time * 80f, 0f);
            if (Opened) return;

            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null || game == null || game.IsHalted || Vehicle.Local != null) return;
            Vector3 gap = player.transform.position - transform.position;
            if (Mathf.Abs(gap.y) > 2.5f) return;
            gap.y = 0f;
            if (gap.sqrMagnitude > 2.8f * 2.8f) return;

            game.SetPrompt("F   -   Open the supply crate");
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.fKey.wasPressedThisFrame) Open();
        }

        public void Open()
        {
            if (Opened) return;
            Opened = true;
            if (glow != null) glow.SetActive(false);

            // Opened crates look used: darker wood.
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", new Color(0.5f, 0.48f, 0.45f));
            if (renderers != null)
                foreach (Renderer target in renderers)
                    if (target != null) target.SetPropertyBlock(block);

            LootManager loot = LootManager.Instance;
            if (loot == null) return;
            Vector3 centre = transform.position;

            // The first thing out is a weapon the player does not have yet, if there is one left.
            WeaponController weapons = WeaponController.Instance;
            int locked = weapons != null ? weapons.NextLockedWeapon() : -1;
            int count = 3;
            for (int i = 0; i < count; i++)
            {
                float angle = (i * 360f / count + Random.Range(-20f, 20f)) * Mathf.Deg2Rad;
                Vector3 toss = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 1.9f;
                Pickup pickup;
                if (i == 0 && locked >= 0) pickup = loot.Spawn(Pickup.Type.Weapon, centre, locked);
                else if (i == 0) pickup = loot.Spawn(Pickup.Type.Ammo, centre);
                else pickup = loot.Spawn(RandomSupply(), centre);
                if (pickup != null) pickup.Toss(toss);
            }
            Effects.Play2D(Effects.KillClip, 0.5f, 0.7f);
            if (GameManager.Instance != null) GameManager.Instance.Notify("SUPPLY CRATE OPENED");
        }

        private static Pickup.Type RandomSupply()
        {
            float roll = Random.value;
            if (roll < 0.3f) return Pickup.Type.Ammo;
            if (roll < 0.55f) return Pickup.Type.Health;
            if (roll < 0.8f) return Pickup.Type.Grenade;
            return Pickup.Type.Materials;
        }
    }
}
