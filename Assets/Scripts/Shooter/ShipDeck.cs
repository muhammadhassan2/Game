using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// A large ship the player can board: swim (or bring a boat) alongside and press F to climb
    /// to the nearest part of the deck. To leave, walk off the edge into the sea.
    /// </summary>
    public class ShipDeck : MonoBehaviour
    {
        public string displayName = "SHIP";
        /// <summary>Height of the deck above the ship's own origin (its waterline).</summary>
        public float deckHeight = 4f;
        /// <summary>How far in from the rail a boarder lands.</summary>
        public float inset = 1.1f;

        private BoxCollider hull;

        private void Awake()
        {
            hull = GetComponent<BoxCollider>();
        }

        private void Update()
        {
            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null || game == null || game.IsHalted || hull == null || Vehicle.Local != null) return;

            // From the water, or from the helm of a boat brought alongside.
            bool onBoat = Boat.Local != null;
            if (!onBoat && !player.IsSwimming) return;
            Vector3 chest = player.transform.position + Vector3.up;
            float reach = onBoat ? 9f : 3f;
            if ((hull.ClosestPoint(chest) - chest).sqrMagnitude > reach * reach) return;
            if (onBoat && Mathf.Abs(Boat.Local.Speed) > 2.5f) return;

            game.SetPrompt("E   -   Climb aboard the " + displayName.ToLower());
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.eKey.wasPressedThisFrame) return;
            Board();
        }

        /// <summary>Puts the player on the nearest part of the deck.</summary>
        public void Board()
        {
            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (player == null || hull == null) return;
            bool onBoat = Boat.Local != null;

            // The nearest spot on deck, a step in from the rail.
            Vector3 local = transform.InverseTransformPoint(player.transform.position);
            Vector3 half = hull.size * 0.5f;
            local.x = Mathf.Clamp(local.x, hull.center.x - half.x + inset, hull.center.x + half.x - inset);
            local.z = Mathf.Clamp(local.z, hull.center.z - half.z + inset, hull.center.z + half.z - inset);
            local.y = deckHeight + 0.2f;
            Vector3 spot = transform.TransformPoint(local);
            Vector3 inward = transform.position - spot;
            float yaw = Mathf.Atan2(inward.x, inward.z) * Mathf.Rad2Deg;

            if (onBoat) Boat.Local.Exit(false);
            player.TeleportTo(spot, yaw);
            Effects.Play2D(Effects.ClickClip, 0.6f, 0.7f);
            if (game != null) game.Notify("ABOARD THE " + displayName + "  -  walk off the edge to leave");
        }
    }
}
