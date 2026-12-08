using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// A patrol boat the player can take: swim up to it and press F to stand at the helm,
    /// steer with W A S D, press F again to jump back into the water. It keeps to deep water
    /// and stops against ships and the edge of the map.
    /// </summary>
    public class Boat : MonoBehaviour
    {
        public static readonly List<Boat> All = new List<Boat>();
        /// <summary>The boat the player is steering, if any.</summary>
        public static Boat Local { get; private set; }

        public Transform seat;
        public string displayName = "PATROL BOAT";
        public float maxSpeed = 13f;
        public float reverseSpeed = 4f;
        public float acceleration = 4.5f;
        public float turnRate = 48f;
        /// <summary>The boat needs this much water under it.</summary>
        public float minDepth = 1.3f;

        public float Speed => speed;
        /// <summary>For automated tests: stands in for the keys (x = steer, y = throttle).</summary>
        [System.NonSerialized] public Vector2 testInput;

        private BoxCollider hull;
        private float speed;
        private float yaw;
        private float lean;
        private Vector3 homePosition;
        private float homeYaw;
        private float bobOffset;
        private float nextWakeTime;

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); if (Local == this) Local = null; }

        private void Awake()
        {
            hull = GetComponent<BoxCollider>();
            yaw = homeYaw = transform.eulerAngles.y;
            homePosition = transform.position;
            bobOffset = (homePosition.x * 0.37f + homePosition.z * 0.61f) % 10f;
        }

        /// <summary>Puts every boat back at its mooring with nobody aboard.</summary>
        public static void ResetAll()
        {
            foreach (Boat boat in All)
            {
                if (Local == boat) boat.Exit(false);
                boat.speed = 0f;
                boat.yaw = boat.homeYaw;
                boat.transform.position = boat.homePosition;
            }
        }

        private void Update()
        {
            GameManager game = GameManager.Instance;
            if (game != null && game.IsHalted)
            {
                if (Local == this && game.IsGameOver) Exit(false);
                return;
            }

            float dt = Time.deltaTime;
            if (Local == this) Drive(dt, game);
            else
            {
                speed = Mathf.MoveTowards(speed, 0f, 3f * dt);
                Move(dt);
                TryBoard(game);
            }
            Float(dt);
        }

        private void TryBoard(GameManager game)
        {
            PlayerController player = PlayerController.Instance;
            if (player == null || game == null || player.Seated || Local != null || Vehicle.Local != null || hull == null) return;
            Vector3 chest = player.transform.position + Vector3.up;
            if ((hull.ClosestPoint(chest) - chest).sqrMagnitude > 3.2f * 3.2f) return;

            game.SetPrompt("F   -   Take the helm of the patrol boat");
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.fKey.wasPressedThisFrame) Enter();
        }

        public void Enter()
        {
            PlayerController player = PlayerController.Instance;
            if (player == null || seat == null) return;
            Local = this;
            player.SetSeat(seat);
            Effects.Play2D(Effects.ClickClip, 0.6f, 0.8f);
            if (GameManager.Instance != null) GameManager.Instance.Notify(displayName + "  -  W A S D to steer");
        }

        /// <summary>Leaves the helm. With intoWater the player goes over the side and swims.</summary>
        public void Exit(bool intoWater)
        {
            if (Local != this) return;
            Local = null;
            PlayerController player = PlayerController.Instance;
            if (player == null) return;
            player.SetSeat(null);
            if (!intoWater) return;

            // Over whichever side has open water.
            float side = hull != null ? hull.size.x / 2f + 1.3f : 3.5f;
            Vector3 spot = transform.position + transform.right * side;
            if (Physics.CheckSphere(spot + Vector3.up * 0.5f, 0.6f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                spot = transform.position - transform.right * side;
            spot.y = Water.Active ? Water.Level - 1.2f : transform.position.y;
            player.TeleportTo(spot, yaw);
            Effects.BodyFall(spot);
        }

        private void Drive(float dt, GameManager game)
        {
            Keyboard keyboard = Keyboard.current;
            float steer = 0f, throttle = 0f;
            if (keyboard != null)
            {
                steer = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
                throttle = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
                if (keyboard.fKey.wasPressedThisFrame)
                {
                    Exit(true);
                    return;
                }
            }
            if (testInput != Vector2.zero) { steer = testInput.x; throttle = testInput.y; }

            float target = throttle > 0f ? maxSpeed : throttle < 0f ? -reverseSpeed : 0f;
            // Slow to gather way, slower still to lose it: a boat has no brakes.
            float rate = Mathf.Abs(target) > Mathf.Abs(speed) || Mathf.Sign(target) != Mathf.Sign(speed) ? acceleration : 2.2f;
            speed = Mathf.MoveTowards(speed, target, rate * dt);
            float grip = Mathf.Clamp(speed / 4f, -1f, 1f);
            yaw += steer * turnRate * grip * dt;
            lean = Mathf.Lerp(lean, -steer * Mathf.Abs(grip) * 7f, 3f * dt);

            Move(dt);
            if (game != null)
                game.SetPrompt(displayName + "   " + Mathf.RoundToInt(Mathf.Abs(speed) * 3.6f) + " km/h   -   F  jump off");

            // Spray and slap of the hull at speed.
            if (Mathf.Abs(speed) > 5f && Time.time >= nextWakeTime)
            {
                nextWakeTime = Time.time + 0.9f;
                Effects.Play2D(Effects.ReloadClip, 0.07f, 0.4f);
            }
        }

        private void Move(float dt)
        {
            if (Mathf.Abs(speed) < 0.01f) return;
            Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 step = forward * speed * dt;
            if (Blocked(step, forward * Mathf.Sign(speed)))
            {
                speed = -speed * 0.2f;
                return;
            }
            transform.position += step;
        }

        /// <summary>True if the way ahead is too shallow, or a ship or the edge of the map is in the way.</summary>
        private bool Blocked(Vector3 step, Vector3 heading)
        {
            float reach = hull != null ? hull.size.z / 2f : 8f;
            if (SeaDepth(transform.position + heading * (reach + 1.5f)) < minDepth) return true;
            if (hull == null) return false;

            Vector3 centre = transform.TransformPoint(hull.center);
            Quaternion level = Quaternion.Euler(0f, yaw, 0f);
            RaycastHit[] hits = Physics.BoxCastAll(centre, hull.size * 0.5f, heading, level, step.magnitude + 0.15f, ~(1 << 2), QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                Collider other = hit.collider;
                if (other.transform.IsChildOf(transform) || other.name == "Ground") continue;
                if (other.GetComponentInParent<PlayerController>() != null) continue;
                return true;
            }
            return false;
        }

        /// <summary>Depth of water over the sea bed at a point; very deep where there is no sea bed below.</summary>
        private static float SeaDepth(Vector3 point)
        {
            if (!Water.Active) return 0f;
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(point.x, 60f, point.z), Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
                if (hit.collider.name == "Ground") return Water.Level - hit.point.y;
            return 99f;
        }

        /// <summary>Keeps the boat on the surface, rocking with the swell and lifting its bow at speed.</summary>
        private void Float(float dt)
        {
            float t = (Time.time + bobOffset) * Mathf.PI * 2f / 3.6f;
            float planing = Mathf.Clamp01(Mathf.Abs(speed) / maxSpeed);
            Vector3 position = transform.position;
            if (Water.Active) position.y = Water.Level + Mathf.Sin(t) * 0.12f + planing * 0.12f;
            float pitch = Mathf.Sin(t * 0.7f + 1f) * 1.1f - planing * 3.5f * Mathf.Sign(speed);
            float roll = Mathf.Sin(t * 0.5f) * 2.2f * (1f - planing * 0.5f) + lean;
            transform.SetPositionAndRotation(position, Quaternion.Euler(pitch, yaw, roll));
        }
    }
}
