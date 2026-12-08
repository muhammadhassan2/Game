using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>First-person soldier movement: WASD, mouse look, sprint, crouch, jump, weapon recoil.</summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : MonoBehaviour
    {
        public static PlayerController Instance { get; private set; }

        public Transform cameraPivot;
        public float walkSpeed = 5f;
        public float sprintSpeed = 8f;
        public float crouchSpeed = 2.6f;
        public float aimSpeed = 3.2f;
        public float jumpHeight = 1.1f;
        public float gravity = -22f;
        public float mouseSensitivity = 0.11f;
        public bool invertY;
        /// <summary>Extra slow-down of the mouse, used by zoomed sights outside the player's own weapons (1 = normal).</summary>
        public static float LookScale = 1f;
        public float standHeight = 1.8f;
        public float crouchHeight = 1.15f;
        public float swimSpeed = 4.6f;
        public float swimSprintSpeed = 6.8f;
        /// <summary>Seconds of air for a dive.</summary>
        public float maxBreath = 25f;

        public bool IsSprinting { get; private set; }
        public bool IsCrouching { get; private set; }
        public bool IsMoving { get; private set; }
        public bool IsAiming { get; set; }
        /// <summary>True while sitting in a vehicle: the mouse still looks around, but the legs do nothing.</summary>
        public bool Seated { get; private set; }
        /// <summary>True while the water is too deep to stand in: the player floats and swims.</summary>
        public bool IsSwimming { get; private set; }
        /// <summary>True while the eyes are below the surface. Weapons cannot be used and air runs down.</summary>
        public bool Underwater { get; private set; }
        public float Breath { get; private set; }

        /// <summary>Depth of water at the feet at which the player starts to swim, and the depth they float at (head and shoulders out).</summary>
        private const float SwimDepth = 1.35f;
        private const float FloatDepth = 1.2f;
        private Vector3 swimVelocity;
        /// <summary>For automated tests: stands in for the keys while swimming (x = strafe, y = up/down, z = forward).</summary>
        [System.NonSerialized] public Vector3 testSwim;
        /// <summary>For automated tests: sets how far the view is tilted down.</summary>
        public void TestSetPitch(float degrees) { pitch = degrees; }
        private float nextStrokeTime;
        private float nextChokeTime;

        /// <summary>World position enemies aim at (chest height).</summary>
        public Vector3 AimPoint => transform.position + Vector3.up * (controller.height * 0.65f);

        private CharacterController controller;
        private float pitch;
        private float verticalVelocity;
        private Vector2 recoilOffset;
        private float bobTime;
        private Vector3 spawnPosition;
        private Quaternion spawnRotation;

        private void Awake()
        {
            Instance = this;
            controller = GetComponent<CharacterController>();
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
            SetHeight(standHeight);
            gameObject.AddComponent<Footsteps>().local = true;
        }

        /// <summary>Sits the player on a vehicle seat, or (seat = null) puts them back on their feet.</summary>
        public void SetSeat(Transform seat)
        {
            Seated = seat != null;
            controller.enabled = false;
            if (Seated)
            {
                transform.SetParent(seat, false);
                transform.localPosition = Vector3.zero;
                transform.localRotation = Quaternion.identity;
                IsCrouching = false;
                SetHeight(standHeight);
                IsMoving = false;
                IsSprinting = false;
                StopSwimming();
                verticalVelocity = 0f;
            }
            else
            {
                float yaw = transform.eulerAngles.y;
                transform.SetParent(null, true);
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                transform.localScale = Vector3.one;
                controller.enabled = true;
            }
        }

        public void ResetToSpawn()
        {
            if (Vehicle.Local != null) Vehicle.Local.ExitLocal(false);
            if (Boat.Local != null) Boat.Local.Exit(false);
            if (Chopper.Local != null) Chopper.Local.Exit(false);
            controller.enabled = false;
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            controller.enabled = true;
            pitch = 0f;
            verticalVelocity = 0f;
            recoilOffset = Vector2.zero;
            StopSwimming();
            IsCrouching = false;
            SetHeight(standHeight);
        }

        /// <summary>Moves the player to a position, facing a compass direction (used for multiplayer spawns).</summary>
        public void TeleportTo(Vector3 position, float yaw)
        {
            if (Vehicle.Local != null) Vehicle.Local.ExitLocal(false);
            if (Boat.Local != null) Boat.Local.Exit(false);
            if (Chopper.Local != null) Chopper.Local.Exit(false);
            controller.enabled = false;
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            controller.enabled = true;
            verticalVelocity = 0f;
            swimVelocity = Vector3.zero;
        }

        /// <summary>Kicks the view up and sideways; part of the climb stays, the rest settles back.</summary>
        public void AddRecoil(float pitchDegrees, float yawDegrees)
        {
            pitch = Mathf.Clamp(pitch - pitchDegrees * 0.35f, -85f, 85f);
            recoilOffset.y += pitchDegrees * 0.65f;
            recoilOffset.x += yawDegrees;
        }

        private void SetHeight(float height)
        {
            controller.height = height;
            controller.center = new Vector3(0f, height / 2f, 0f);
        }

        private void StopSwimming()
        {
            IsSwimming = false;
            swimVelocity = Vector3.zero;
            SetUnderwater(false);
        }

        /// <summary>Going under: the world turns murky blue. Coming up: the map's own haze returns.</summary>
        private void SetUnderwater(bool under)
        {
            if (under == Underwater) return;
            Underwater = under;
            Camera view = cameraPivot != null ? cameraPivot.GetComponent<Camera>() : null;
            if (under)
            {
                Color murk = new Color(0.04f, 0.26f, 0.36f);
                RenderSettings.fogColor = murk;
                RenderSettings.fogDensity = 0.07f;
                // The sky is not touched by fog, so it is swapped for plain murk while under water.
                if (view != null)
                {
                    view.clearFlags = CameraClearFlags.SolidColor;
                    view.backgroundColor = murk;
                }
            }
            else
            {
                if (view != null) view.clearFlags = CameraClearFlags.Skybox;
                if (MapManager.Instance != null) MapManager.Instance.ApplyFog();
                // Came up with little air left: a gasp.
                if (Breath < maxBreath * 0.5f) Effects.Play2D(Effects.HurtClip, 0.25f, 1.6f);
            }
        }

        /// <summary>
        /// Swimming: W goes where you look, so look down to dive and up to surface. Space rises, C or Ctrl sinks.
        /// At the surface the body floats with head and shoulders out of the water.
        /// </summary>
        private void Swim(Keyboard keyboard, float depth)
        {
            float dt = Time.deltaTime;
            if (IsCrouching)
            {
                IsCrouching = false;
                SetHeight(standHeight);
            }
            float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            float z = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
            float lift = (keyboard.spaceKey.isPressed ? 1f : 0f) - (keyboard.cKey.isPressed || keyboard.leftCtrlKey.isPressed ? 1f : 0f);

            if (testSwim != Vector3.zero) { x = testSwim.x; lift = testSwim.y; z = testSwim.z; }

            Vector3 lookForward = cameraPivot != null ? cameraPivot.forward : transform.forward;
            bool atSurface = depth < FloatDepth + 0.25f;
            // On the surface a level or upward look keeps you on the surface; a clear downward look dives.
            if (atSurface && lookForward.y > -0.3f) lookForward = transform.forward;
            Vector3 wish = Vector3.ClampMagnitude(transform.right * x + lookForward * z + Vector3.up * lift, 1f);
            IsMoving = wish.sqrMagnitude > 0.01f;
            bool fast = keyboard.leftShiftKey.isPressed && z > 0f;
            IsSprinting = false;
            float speed = fast ? swimSprintSpeed : swimSpeed;

            // Water has drag: speed builds up and dies away smoothly instead of starting and stopping dead.
            swimVelocity = Vector3.MoveTowards(swimVelocity, wish * speed, (IsMoving ? 14f : 7f) * dt);

            Vector3 velocity = swimVelocity;
            bool diving = wish.y < -0.15f;
            if (depth < FloatDepth)
            {
                // Too high out of the water: settle back down, and never climb above floating height.
                velocity.y = Mathf.Min(velocity.y, 0f) + (depth - FloatDepth) * 6f;
                swimVelocity.y = Mathf.Min(swimVelocity.y, 0f);
            }
            else if (!diving && depth < FloatDepth + 0.9f)
            {
                // Near the surface with no wish to dive: float up to it.
                velocity.y += Mathf.Min(2.2f, (depth - FloatDepth) * 3.5f);
            }
            else if (!diving && lift <= 0f && Mathf.Abs(z) < 0.1f)
            {
                // Deeper down and not swimming anywhere: the body drifts slowly up on its own.
                velocity.y += 0.9f;
            }
            controller.Move(velocity * dt);

            // Eyes under the water?
            float eye = cameraPivot != null ? cameraPivot.position.y : transform.position.y + controller.height - 0.15f;
            SetUnderwater(Water.Active && eye < Water.Level - 0.04f);
            if (Underwater)
            {
                Breath = Mathf.Max(0f, Breath - dt);
                if (Breath <= 0f && Time.time >= nextChokeTime && GameManager.Instance != null)
                {
                    nextChokeTime = Time.time + 1f;
                    GameManager.Instance.DamagePlayer(12f, transform.position + Vector3.up);
                }
            }
            else Breath = Mathf.Min(maxBreath, Breath + dt * maxBreath / 3f);

            // The sound of each stroke.
            if (IsMoving && Time.time >= nextStrokeTime)
            {
                nextStrokeTime = Time.time + (fast ? 0.55f : 0.8f);
                Effects.Play2D(Effects.ReloadClip, Underwater ? 0.05f : 0.12f, Underwater ? 0.35f : 0.5f);
            }

            if (cameraPivot != null)
            {
                bobTime += dt * (IsMoving ? (fast ? 7.5f : 5.5f) : 1.8f);
                // Bob with the swell at the surface; steady when under it.
                float bob = Underwater ? 0f : Mathf.Sin(bobTime) * (IsMoving ? 0.035f : 0.02f);
                float roll = Mathf.Sin(bobTime * 0.5f) * (IsMoving ? 1.4f : 0.5f);
                Vector3 local = cameraPivot.localPosition;
                local.y = Mathf.Lerp(local.y, controller.height - 0.15f + bob, 8f * dt);
                cameraPivot.localPosition = local;
                cameraPivot.localRotation = Quaternion.Euler(pitch - recoilOffset.y, recoilOffset.x, roll);
            }
        }

        private void OnGUI()
        {
            if (!IsSwimming || (GameManager.Instance != null && GameManager.Instance.IsHalted)) return;
            MissionManager missions = MissionManager.Instance;
            if (missions != null && !missions.IsPlaying) return;

            GUI.matrix = Matrix4x4.identity;
            Texture2D white = Texture2D.whiteTexture;
            if (Underwater)
            {
                // A blue wash over the whole view, darker toward the edges as air runs out.
                GUI.color = new Color(0.03f, 0.22f, 0.32f, 0.38f);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), white);
                float low = 1f - Mathf.Clamp01(Breath / (maxBreath * 0.35f));
                if (low > 0f)
                {
                    GUI.color = new Color(0f, 0f, 0.02f, 0.5f * low);
                    GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), white);
                }
            }

            float scale = Screen.height / 1080f;
            float width = 360f * scale, height = 12f * scale;
            float left = (Screen.width - width) / 2f, top = Screen.height - 150f * scale;
            if (Underwater || Breath < maxBreath - 0.1f)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.55f);
                GUI.DrawTexture(new Rect(left - 3f, top - 3f, width + 6f, height + 6f), white);
                float air = Mathf.Clamp01(Breath / maxBreath);
                GUI.color = air > 0.3f ? new Color(0.45f, 0.8f, 1f) : new Color(1f, 0.4f, 0.3f);
                GUI.DrawTexture(new Rect(left, top, width * air, height), white);
            }
            GUI.color = Color.white;
            GUIStyle label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(20f * scale) };
            label.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            string hint = Underwater ? "AIR     Space: up     look up + W: surface" : "SWIMMING     W: swim     Shift: faster     look down + W or C: dive";
            GUI.Label(new Rect(0, top + 16f * scale, Screen.width, 30f * scale), hint, label);
        }

        private void Update()
        {
            if (GameManager.Instance != null && GameManager.Instance.IsHalted) return;

            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (keyboard == null) return;

            // Look.
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                bool scoped = WeaponController.Instance != null && WeaponController.Instance.IsScoped;
                float sensitivity = mouseSensitivity * LookScale * (scoped ? WeaponController.Instance.ScopeSensitivity : IsAiming ? 0.6f : 1f);
                Vector2 delta = mouse.delta.ReadValue() * sensitivity;
                transform.Rotate(0f, delta.x, 0f);
                pitch = Mathf.Clamp(pitch + (invertY ? delta.y : -delta.y), -85f, 85f);
            }
            recoilOffset = Vector2.Lerp(recoilOffset, Vector2.zero, 9f * Time.deltaTime);

            if (Seated)
            {
                // The vehicle carries the player; only the view moves.
                if (cameraPivot != null)
                {
                    Vector3 seatedLocal = cameraPivot.localPosition;
                    seatedLocal.y = Mathf.Lerp(seatedLocal.y, controller.height - 0.15f, 12f * Time.deltaTime);
                    cameraPivot.localPosition = seatedLocal;
                    cameraPivot.localRotation = Quaternion.Euler(pitch - recoilOffset.y, recoilOffset.x, 0f);
                }
                return;
            }

            // Deep water: start swimming once it is over the chest; stand up again when the feet find shallow ground.
            float depth = Water.Depth(transform.position);
            if (!IsSwimming && depth > SwimDepth)
            {
                IsSwimming = true;
                swimVelocity = new Vector3(0f, Mathf.Min(0f, verticalVelocity) * 0.3f, 0f);
                Breath = maxBreath;
                Effects.BodyFall(transform.position);
            }
            else if (IsSwimming && (depth <= 0.2f || (controller.isGrounded && depth < SwimDepth - 0.05f)))
            {
                StopSwimming();
                verticalVelocity = -2f;
            }
            if (IsSwimming)
            {
                Swim(keyboard, depth);
                return;
            }

            // Crouch.
            bool wantsCrouch = keyboard.cKey.isPressed || keyboard.leftCtrlKey.isPressed;
            if (wantsCrouch != IsCrouching)
            {
                bool canStand = wantsCrouch || !Physics.SphereCast(
                    transform.position + Vector3.up * crouchHeight * 0.5f, controller.radius * 0.9f,
                    Vector3.up, out _, standHeight - crouchHeight * 0.5f, ~0, QueryTriggerInteraction.Ignore);
                if (canStand)
                {
                    IsCrouching = wantsCrouch;
                    SetHeight(IsCrouching ? crouchHeight : standHeight);
                }
            }

            // Move.
            float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            float z = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
            Vector3 move = Vector3.ClampMagnitude(transform.right * x + transform.forward * z, 1f);
            IsMoving = move.sqrMagnitude > 0.01f;
            IsSprinting = keyboard.leftShiftKey.isPressed && z > 0f && !IsCrouching && !IsAiming && controller.isGrounded;

            float speed = IsSprinting ? sprintSpeed : IsCrouching ? crouchSpeed : IsAiming ? aimSpeed : walkSpeed;
            if (depth > 0.35f) speed *= Mathf.Lerp(1f, 0.6f, Mathf.InverseLerp(0.35f, SwimDepth, depth));

            if (controller.isGrounded)
            {
                verticalVelocity = -2f;
                if (keyboard.spaceKey.wasPressedThisFrame && !IsCrouching)
                    verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }
            verticalVelocity += gravity * Time.deltaTime;
            controller.Move((move * speed + Vector3.up * verticalVelocity) * Time.deltaTime);

            // Camera height, head bob and recoil.
            if (cameraPivot != null)
            {
                if (IsMoving && controller.isGrounded) bobTime += Time.deltaTime * speed * 1.9f;
                float bobAmount = IsAiming ? 0.004f : IsSprinting ? 0.045f : 0.022f;
                float bob = IsMoving && controller.isGrounded ? Mathf.Sin(bobTime) * bobAmount : 0f;
                float eyeHeight = controller.height - 0.15f;
                Vector3 local = cameraPivot.localPosition;
                local.y = Mathf.Lerp(local.y, eyeHeight + bob, 12f * Time.deltaTime);
                cameraPivot.localPosition = local;
                cameraPivot.localRotation = Quaternion.Euler(pitch - recoilOffset.y, recoilOffset.x, 0f);
            }
        }
    }
}
