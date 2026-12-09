using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// A helicopter the player can fly. F beside it to climb in; W/S fly forward and back,
    /// A/D turn, Space climbs, C or Ctrl descends, the left mouse button fires the nose gun
    /// at whatever the pilot is looking at. Land and press F to get out.
    /// </summary>
    public class Chopper : MonoBehaviour
    {
        public static readonly List<Chopper> All = new List<Chopper>();
        /// <summary>The helicopter the player is flying, if any.</summary>
        public static Chopper Local { get; private set; }

        public Transform seat;
        public Transform mainRotor;
        public Transform tailRotor;
        public Transform gunMuzzle;
        /// <summary>The crew figures in the cockpit, shown only while the player is flying.</summary>
        public GameObject pilots;
        /// <summary>Third-person camera: how far behind and above the helicopter it sits.</summary>
        public float cameraDistance = 15f;
        public float cameraHeight = 3.2f;
        /// <summary>Top speed in level flight, metres per second (about 135 km/h).</summary>
        public float maxSpeed = 38f;
        public float climbSpeed = 11f;
        /// <summary>How fast the nose can swing round to follow the pilot's view, degrees per second.</summary>
        public float turnRate = 95f;
        /// <summary>Height of the helicopter's origin above the ground when its skids are down.</summary>
        public float restHeight = 1.8f;
        public float ceiling = 75f;
        public float gunDamage = 42f;
        public float fireRate = 12f;
        public int maxRockets = 8;

        public int Rockets { get; private set; }

        public float Altitude { get; private set; }
        public bool Landed => Altitude < 0.35f;

        /// <summary>For automated tests: x = turn, y = climb, z = forward.</summary>
        [System.NonSerialized] public Vector3 testInput;

        private Vector3 velocity;
        private float yaw;
        private float rotorSpeed;      // 0 = stopped, 1 = flying speed.
        private float pitchTilt, rollTilt;
        private float nextShotTime;
        private float nextRocketTime;
        private float nextRocketRefill;
        private bool rocketLeft;
        private float yawSpeed;
        private float lookYaw;          // Where the pilot is looking, as a compass direction.
        private float lastLocalYaw;
        private float wobble;
        private GUIStyle hudStyle;
        private Vector3 homePosition;
        private float homeYaw;
        private AudioSource rotorSound;
        // What was hidden or moved for the outside view, so it can be put back.
        private readonly List<Renderer> hidden = new List<Renderer>();
        private Vector3 cameraHome;
        private Vector3 cameraSmoothed;

        /// <summary>True while looking through the nose gun's sight (right mouse button switches it on and off).</summary>
        public bool Sighted { get; private set; }
        /// <summary>For automated tests: switches the gun sight on or off.</summary>
        public void TestSetSight(bool on) { SetSight(on); }
        private static readonly float[] zoomFov = { 26f, 13f, 6.5f };
        private static readonly string[] zoomLabel = { "2x", "4x", "8x" };
        private int zoomStep = 1;
        private float sightRange;
        private GUIStyle sightStyle, sightSmall;

        private void SetSight(bool on)
        {
            if (Sighted == on) return;
            Sighted = on;
            PlayerController.LookScale = on ? zoomFov[zoomStep] / 60f : 1f;
            Effects.Play2D(Effects.ClickClip, 0.5f, on ? 1.3f : 0.9f);
        }

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); if (Local == this) Local = null; }

        private void Awake()
        {
            yaw = homeYaw = transform.eulerAngles.y;
            homePosition = transform.position;

            rotorSound = gameObject.AddComponent<AudioSource>();
            rotorSound.clip = Helicopter.RotorClip();
            rotorSound.loop = true;
            rotorSound.spatialBlend = 1f;
            rotorSound.rolloffMode = AudioRolloffMode.Linear;
            rotorSound.minDistance = 14f;
            rotorSound.maxDistance = 200f;
            rotorSound.dopplerLevel = 0f;
            rotorSound.volume = 0f;
            if (pilots != null) pilots.SetActive(false);
        }

        /// <summary>Puts every helicopter back on its pad, empty, with the rotors stopped.</summary>
        public static void ResetAll()
        {
            foreach (Chopper chopper in All)
            {
                if (Local == chopper) chopper.Exit(false);
                chopper.velocity = Vector3.zero;
                chopper.yawSpeed = 0f;
                chopper.Rockets = chopper.maxRockets;
                chopper.rotorSpeed = 0f;
                chopper.yaw = chopper.homeYaw;
                chopper.pitchTilt = chopper.rollTilt = 0f;
                Vector3 pad = chopper.homePosition;
                pad.y = Floor(pad) + chopper.restHeight;
                chopper.transform.SetPositionAndRotation(pad, Quaternion.Euler(0f, chopper.homeYaw, 0f));
            }
        }

        /// <summary>The lowest the helicopter can go at a spot: the ground, or the sea where there is one.</summary>
        private static float Floor(Vector3 point)
        {
            float ground = MissionManager.GroundHeight(point.x, point.z);
            return Water.Active && point.x > Water.MinX ? Mathf.Max(ground, Water.Level) : ground;
        }

        private void Update()
        {
            GameManager game = GameManager.Instance;
            float dt = Time.deltaTime;
            bool flying = Local == this;
            if (game != null && game.IsHalted)
            {
                if (flying && game.IsGameOver) Exit(false);
                return;
            }

            // Rotors spin up with a pilot aboard and wind down without one.
            rotorSpeed = Mathf.MoveTowards(rotorSpeed, flying ? 1f : 0f, dt / (flying ? 2.2f : 5f));
            if (mainRotor != null) mainRotor.Rotate(0f, 1300f * rotorSpeed * dt, 0f, Space.Self);
            if (tailRotor != null) tailRotor.Rotate(1700f * rotorSpeed * dt, 0f, 0f, Space.Self);
            if (rotorSound != null)
            {
                rotorSound.volume = rotorSpeed * 0.8f;
                rotorSound.pitch = Mathf.Lerp(0.55f, 1f, rotorSpeed);
                if (Effects.RealRotor != null && rotorSound.clip != Effects.RealRotor) rotorSound.clip = Effects.RealRotor;
                if (rotorSpeed > 0.01f && !rotorSound.isPlaying) rotorSound.Play();
                else if (rotorSpeed <= 0.01f && rotorSound.isPlaying) rotorSound.Stop();
            }

            if (flying) Fly(dt, game);
            else
            {
                Settle(dt);
                TryBoard(game);
            }
        }

        private void TryBoard(GameManager game)
        {
            PlayerController player = PlayerController.Instance;
            if (player == null || game == null || player.Seated || Local != null || Vehicle.Local != null || Boat.Local != null) return;
            Vector3 gap = player.transform.position - transform.position;
            if (Mathf.Abs(gap.y) > 4f) return;
            gap.y = 0f;
            if (gap.sqrMagnitude > 4.5f * 4.5f) return;

            game.SetPrompt("F   -   Fly the helicopter");
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.fKey.wasPressedThisFrame) Enter();
        }

        public void Enter()
        {
            PlayerController player = PlayerController.Instance;
            if (player == null || seat == null) return;
            Local = this;
            player.SetSeat(seat);
            lookYaw = yaw;
            lastLocalYaw = 0f;
            player.transform.localRotation = Quaternion.identity;
            if (Rockets <= 0 && nextRocketRefill <= 0f) Rockets = maxRockets;
            // The view moves outside: the player is now the figure in the cockpit, so the first-person arms and weapon are put away.
            if (pilots != null) pilots.SetActive(true);
            hidden.Clear();
            if (player.cameraPivot != null)
            {
                cameraHome = player.cameraPivot.localPosition;
                cameraSmoothed = transform.position - transform.forward * cameraDistance + Vector3.up * cameraHeight;
                List<Renderer> viewModel = new List<Renderer>(player.cameraPivot.GetComponentsInChildren<Renderer>());
                FirstPersonArms arms = player.cameraPivot.GetComponent<FirstPersonArms>();
                if (arms != null && arms.body != null) viewModel.AddRange(arms.body.GetComponentsInChildren<Renderer>());
                foreach (Renderer renderer in viewModel)
                {
                    if (renderer == null || !renderer.enabled) continue;
                    renderer.enabled = false;
                    hidden.Add(renderer);
                }
            }
            Effects.Play2D(Effects.ClickClip, 0.6f, 0.8f);
            if (GameManager.Instance != null)
                GameManager.Instance.Notify("HELICOPTER  -  the nose follows your mouse; Space to take off");
        }

        /// <summary>Leaves the cockpit. With beside, the player is set down next to the helicopter.</summary>
        public void Exit(bool beside)
        {
            if (Local != this) return;
            Local = null;
            if (pilots != null) pilots.SetActive(false);
            Sighted = false;
            PlayerController.LookScale = 1f;
            foreach (Renderer renderer in hidden)
                if (renderer != null) renderer.enabled = true;
            hidden.Clear();
            PlayerController player = PlayerController.Instance;
            if (player == null) return;
            if (player.cameraPivot != null) player.cameraPivot.localPosition = cameraHome;
            player.SetSeat(null);
            if (!beside) return;

            Vector3 spot = transform.position - transform.right * 3.2f;
            spot.y = Floor(spot) + 0.1f;
            if (Water.Active && Water.Depth(new Vector3(spot.x, MissionManager.GroundHeight(spot.x, spot.z), spot.z)) > 1.3f) spot.y = Water.Level - 1.2f;
            player.TeleportTo(spot, yaw);
        }

        /// <summary>
        /// Third-person view: the camera rides behind and above the helicopter and swings round it with the mouse.
        /// Runs after the player's own camera code, which has already turned the camera to where the mouse points.
        /// </summary>
        private void LateUpdate()
        {
            if (Local != this) return;
            PlayerController player = PlayerController.Instance;
            if (player == null || player.cameraPivot == null) return;
            Transform view = player.cameraPivot;

            // Keep the horizon level however the helicopter banks.
            Vector3 angles = view.rotation.eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, angles.x), Sighted ? -50f : -35f, Sighted ? 85f : 70f);
            Quaternion look = Quaternion.Euler(pitch, angles.y, 0f);

            if (Sighted)
            {
                // Gun sight: the view from the gun under the nose, zoomed in.
                Vector3 eye = (gunMuzzle != null ? gunMuzzle.position : transform.position + transform.forward * 3f) + look * Vector3.forward * 0.6f;
                view.SetPositionAndRotation(eye, look);
                cameraSmoothed = eye;
                Camera lens = view.GetComponent<Camera>();
                if (lens != null) lens.fieldOfView = zoomFov[zoomStep];
                // Range to whatever is under the cross.
                sightRange = -1f;
                float nearest = float.MaxValue;
                foreach (RaycastHit hit in Physics.RaycastAll(eye, look * Vector3.forward, 600f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider.transform.IsChildOf(transform) || hit.distance >= nearest) continue;
                    if (hit.collider.GetComponentInParent<PlayerController>() != null) continue;
                    nearest = hit.distance;
                    sightRange = hit.distance;
                }
                return;
            }

            Vector3 focus = transform.position + Vector3.up * 1.2f;
            Vector3 wanted = focus - look * Vector3.forward * cameraDistance + Vector3.up * cameraHeight;
            // Never under the ground or the sea.
            float ground = MissionManager.GroundHeight(wanted.x, wanted.z);
            if (Water.Active && wanted.x > Water.MinX) ground = Mathf.Max(ground, Water.Level);
            wanted.y = Mathf.Max(wanted.y, ground + 1.2f);

            cameraSmoothed = Vector3.Lerp(cameraSmoothed, wanted, 1f - Mathf.Exp(-14f * Time.deltaTime));
            view.SetPositionAndRotation(cameraSmoothed, look);
        }

        /// <summary>The gun sight picture: a dark surround, range rings, a centre cross, and the height, speed, range and zoom.</summary>
        private void OnGUI()
        {
            if (Local != this) return;
            MissionManager missions = MissionManager.Instance;
            GameManager game = GameManager.Instance;
            if (missions == null || !missions.IsPlaying || (game != null && game.IsHalted)) return;

            GUI.matrix = Matrix4x4.identity;
            Texture2D white = Texture2D.whiteTexture;
            float w = Screen.width, h = Screen.height, cx = w / 2f, cy = h / 2f;
            float scale = h / 1080f;

            // Flight read-out along the bottom of the screen: height, speed, rockets and the keys.
            if (hudStyle == null) hudStyle = new GUIStyle(GUI.skin.label) { font = missions.bodyFont, alignment = TextAnchor.MiddleCenter };
            hudStyle.fontSize = Mathf.RoundToInt(24f * scale);
            float panelWidth = 760f * scale, panelTop = h - 96f * scale;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(cx - panelWidth / 2f, panelTop, panelWidth, 70f * scale), white);
            GUI.color = Color.white;
            hudStyle.normal.textColor = Color.white;
            int kmh = Mathf.RoundToInt(new Vector2(velocity.x, velocity.z).magnitude * 3.6f);
            GUI.Label(new Rect(cx - panelWidth / 2f, panelTop + 2f * scale, panelWidth, 34f * scale),
                "HEIGHT  " + Mathf.RoundToInt(Altitude) + " m        SPEED  " + kmh + " km/h        ROCKETS  " + Rockets + " / " + maxRockets, hudStyle);
            hudStyle.fontSize = Mathf.RoundToInt(18f * scale);
            hudStyle.normal.textColor = new Color(1f, 1f, 1f, 0.65f);
            GUI.Label(new Rect(cx - panelWidth / 2f, panelTop + 36f * scale, panelWidth, 30f * scale),
                Altitude < 1.2f && kmh < 10 ? "Space: take off      F: get out"
                    : "Mouse: steer    W A S D: fly    Space / C: up / down    Left: cannon    R: rocket    Right: " + (Sighted ? "outside view" : "gun sight"), hudStyle);
            if (!Sighted) return;
            Color green = new Color(0.55f, 1f, 0.6f, 0.9f);

            // Dark bars left and right, and a tint over the picture, like a sighting screen.
            float side = (w - h * 1.25f) / 2f;
            GUI.color = new Color(0f, 0f, 0f, 0.92f);
            if (side > 0f)
            {
                GUI.DrawTexture(new Rect(0, 0, side, h), white);
                GUI.DrawTexture(new Rect(w - side, 0, side, h), white);
            }
            GUI.color = new Color(0.1f, 0.35f, 0.15f, 0.12f);
            GUI.DrawTexture(new Rect(0, 0, w, h), white);

            // Centre cross with a gap in the middle, and tick marks out along each arm.
            GUI.color = green;
            float gap = 14f * scale, arm = 150f * scale, line = Mathf.Max(1f, 2f * scale);
            GUI.DrawTexture(new Rect(cx - arm, cy - line / 2f, arm - gap, line), white);
            GUI.DrawTexture(new Rect(cx + gap, cy - line / 2f, arm - gap, line), white);
            GUI.DrawTexture(new Rect(cx - line / 2f, cy - arm, line, arm - gap), white);
            GUI.DrawTexture(new Rect(cx - line / 2f, cy + gap, line, arm - gap), white);
            GUI.DrawTexture(new Rect(cx - line, cy - line, line * 2f, line * 2f), white);
            for (int i = 1; i <= 3; i++)
            {
                float offset = i * 45f * scale, tick = 9f * scale;
                GUI.DrawTexture(new Rect(cx + offset, cy - tick / 2f, line, tick), white);
                GUI.DrawTexture(new Rect(cx - offset, cy - tick / 2f, line, tick), white);
                GUI.DrawTexture(new Rect(cx - tick / 2f, cy + offset, tick, line), white);
            }
            // Corner brackets round the centre.
            float box = 230f * scale, corner = 34f * scale;
            foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 })
                {
                    float x = cx + sx * box, y = cy + sy * box;
                    GUI.DrawTexture(new Rect(sx < 0 ? x : x - corner, y - line / 2f, corner, line), white);
                    GUI.DrawTexture(new Rect(x - line / 2f, sy < 0 ? y : y - corner, line, corner), white);
                }

            if (sightStyle == null)
            {
                sightStyle = new GUIStyle(GUI.skin.label) { font = missions.bodyFont, alignment = TextAnchor.MiddleLeft };
                sightSmall = new GUIStyle(sightStyle) { alignment = TextAnchor.MiddleCenter };
            }
            sightStyle.fontSize = Mathf.RoundToInt(24f * scale);
            sightSmall.fontSize = Mathf.RoundToInt(20f * scale);
            sightStyle.normal.textColor = green;
            sightSmall.normal.textColor = green;
            GUI.color = Color.white;

            float left = Mathf.Max(side, 0f) + 40f * scale, row = 34f * scale, top = cy - 300f * scale;
            GUI.Label(new Rect(left, top, 400f * scale, row), "GUN SIGHT   " + zoomLabel[zoomStep], sightStyle);
            GUI.Label(new Rect(left, top + row, 400f * scale, row), "RANGE   " + (sightRange > 0f ? Mathf.RoundToInt(sightRange) + " m" : "---"), sightStyle);
            GUI.Label(new Rect(left, top + row * 2f, 400f * scale, row), "HEIGHT  " + Mathf.RoundToInt(Altitude) + " m", sightStyle);
            GUI.Label(new Rect(left, top + row * 3f, 400f * scale, row), "SPEED   " + Mathf.RoundToInt(new Vector2(velocity.x, velocity.z).magnitude * 3.6f) + " km/h", sightStyle);
            GUI.Label(new Rect(0, h - 140f * scale, w, row), "Mouse wheel: zoom", sightSmall);
        }

        /// <summary>With nobody aboard, a helicopter left in the air sinks gently to the ground.</summary>
        private void Settle(float dt)
        {
            velocity = Vector3.Lerp(velocity, Vector3.zero, 2f * dt);
            Vector3 position = transform.position + new Vector3(velocity.x, 0f, velocity.z) * dt;
            float rest = Floor(position) + restHeight;
            position.y = Mathf.Max(rest, position.y - 4f * dt);
            Altitude = position.y - rest;
            pitchTilt = Mathf.Lerp(pitchTilt, 0f, 3f * dt);
            rollTilt = Mathf.Lerp(rollTilt, 0f, 3f * dt);
            transform.SetPositionAndRotation(position, Quaternion.Euler(pitchTilt, yaw, rollTilt));
        }

        /// <summary>
        /// Flying. The nose swings round to follow where the pilot looks, W/S push the helicopter forward and back,
        /// A/D slide it sideways, Space and C climb and descend. It has weight: it takes time to gather speed,
        /// carries on when the keys are released, leans into what it is doing and slides a little in turns.
        /// </summary>
        private void Fly(float dt, GameManager game)
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            PlayerController player = PlayerController.Instance;
            float strafe = 0f, forward = 0f, lift = 0f;
            bool wantsOut = false, firing = false, rocket = false;
            if (keyboard != null)
            {
                strafe = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
                forward = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
                lift = (keyboard.spaceKey.isPressed ? 1f : 0f) - (keyboard.cKey.isPressed || keyboard.leftCtrlKey.isPressed ? 1f : 0f);
                wantsOut = keyboard.fKey.wasPressedThisFrame;
                rocket = keyboard.rKey.isPressed;
            }
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                firing = mouse.leftButton.isPressed;
                rocket |= mouse.middleButton.isPressed;
                if (mouse.rightButton.wasPressedThisFrame) SetSight(!Sighted);
                float wheel = mouse.scroll.ReadValue().y;
                if (Sighted && Mathf.Abs(wheel) > 0.01f)
                {
                    zoomStep = Mathf.Clamp(zoomStep + (wheel > 0f ? 1 : -1), 0, zoomFov.Length - 1);
                    PlayerController.LookScale = zoomFov[zoomStep] / 60f;
                }
            }
            if (testInput != Vector3.zero) { strafe = testInput.x; lift = testInput.y; forward = testInput.z; }

            // The mouse turns the pilot's head (handled by the player code). Work out which way that now points on the compass.
            if (player != null)
            {
                float localYaw = player.transform.localEulerAngles.y;
                lookYaw += Mathf.DeltaAngle(lastLocalYaw, localYaw);
            }

            float power = Mathf.Clamp01((rotorSpeed - 0.6f) / 0.4f); // No lift until the rotors are up to speed.
            Vector3 position = transform.position;
            float rest = Floor(position) + restHeight;
            Altitude = position.y - rest;
            bool airborne = Altitude > 0.5f;

            // The nose follows the view, quickly for small corrections and at a steady rate for big swings.
            float oldYaw = yaw;
            if (airborne) yaw = Mathf.SmoothDampAngle(yaw, lookYaw, ref yawSpeed, 0.28f, turnRate, dt);
            else yawSpeed = Mathf.MoveTowards(yawSpeed, 0f, 200f * dt);
            float turning = Mathf.DeltaAngle(oldYaw, yaw) / Mathf.Max(dt, 0.0001f);
            Quaternion facing = Quaternion.Euler(0f, yaw, 0f);
            Vector3 heading = facing * Vector3.forward, right = facing * Vector3.right;

            // Keep the pilot's head pointing where it was on the compass while the body turns underneath.
            if (player != null)
            {
                lastLocalYaw = Mathf.DeltaAngle(yaw, lookYaw);
                player.transform.localRotation = Quaternion.Euler(0f, lastLocalYaw, 0f);
            }

            // Thrust and drag. Top speed is where the two balance.
            Vector3 level = new Vector3(velocity.x, 0f, velocity.z);
            if (airborne)
            {
                const float thrust = 17f;
                float drag = thrust / maxSpeed;
                Vector3 push = heading * forward * (forward > 0f ? thrust : thrust * 0.6f) + right * strafe * thrust * 0.6f;
                level += push * power * dt;
                level -= level * drag * dt;
                // With the stick let go it slows of its own accord, and it does not slide sideways for ever.
                if (Mathf.Abs(forward) < 0.1f && Mathf.Abs(strafe) < 0.1f) level -= level * 0.55f * dt;
                float sideways = Vector3.Dot(level, right);
                if (Mathf.Abs(strafe) < 0.1f) level -= right * sideways * 1.3f * dt;
            }
            else level = Vector3.MoveTowards(level, Vector3.zero, 18f * dt); // Skids on the ground.

            float wantedClimb = lift * climbSpeed * power;
            if (position.y >= rest + ceiling && wantedClimb > 0f) wantedClimb = 0f;
            float vertical = Mathf.MoveTowards(velocity.y, wantedClimb, (lift != 0f ? 13f : 9f) * dt);
            velocity = new Vector3(level.x, vertical, level.z);

            Vector3 step = velocity * dt;
            if (step.sqrMagnitude > 0.000001f && Blocked(position, step))
            {
                // Clipped something: thrown back, with a jolt.
                velocity = -velocity * 0.3f;
                step = Vector3.zero;
                Effects.BodyFall(position);
                if (player != null) player.AddRecoil(Random.Range(-1.5f, 1.5f), Random.Range(-2f, 2f));
            }
            position += step;

            // The ground rises and falls under a moving helicopter; never go through it.
            rest = Floor(position) + restHeight;
            if (position.y < rest)
            {
                // A hard landing bounces and thumps; a gentle one just settles.
                if (velocity.y < -5f)
                {
                    Effects.BodyFall(position);
                    velocity.y = -velocity.y * 0.25f;
                }
                else if (velocity.y < 0f) velocity.y = 0f;
                position.y = rest;
            }
            Altitude = position.y - rest;

            // Attitude: nose down to go forward, leaning into slides and turns, with a slow restless sway in the hover.
            wobble += dt;
            float speedAhead = Vector3.Dot(velocity, heading), speedSide = Vector3.Dot(velocity, right);
            float inAir = Mathf.Clamp01(Altitude / 1.5f) * power;
            float wantedPitch = (forward * 9f + Mathf.Clamp(speedAhead / maxSpeed, -1f, 1f) * 9f) * inAir;
            float wantedRoll = (-strafe * 10f - Mathf.Clamp(speedSide / 12f, -1f, 1f) * 6f
                                - Mathf.Clamp(turning / turnRate, -1f, 1f) * Mathf.Clamp01(Mathf.Abs(speedAhead) / 12f) * 22f) * inAir;
            wantedPitch += Mathf.Sin(wobble * 0.9f) * 0.9f * inAir;
            wantedRoll += Mathf.Sin(wobble * 0.7f + 1.3f) * 1.2f * inAir;
            pitchTilt = Mathf.Lerp(pitchTilt, wantedPitch, 3.5f * dt);
            rollTilt = Mathf.Lerp(rollTilt, wantedRoll, 3.5f * dt);
            transform.SetPositionAndRotation(position, Quaternion.Euler(pitchTilt, yaw, rollTilt));

            // Weapons.
            if (firing && Time.time >= nextShotTime) Fire();
            if (rocket && Time.time >= nextRocketTime) FireRocket(game);
            if (Rockets < maxRockets && Time.time >= nextRocketRefill)
            {
                Rockets++;
                nextRocketRefill = Time.time + 5f;
            }

            if (wantsOut)
            {
                if (Altitude < 1.2f && velocity.magnitude < 3f) { Exit(true); return; }
                if (game != null) game.Notify("Land first: hold C to come down");
            }
        }

        /// <summary>True if something solid is in the way: a ship, a wall of the map, a tree trunk.</summary>
        private bool Blocked(Vector3 position, Vector3 step)
        {
            RaycastHit[] hits = Physics.SphereCastAll(position + Vector3.up * 0.3f, 1.6f, step.normalized, step.magnitude + 0.2f, ~(1 << 2), QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                Collider other = hit.collider;
                if (other.transform.IsChildOf(transform) || other.name == "Ground") continue;
                if (other.GetComponentInParent<PlayerController>() != null) continue;
                if (other.GetComponentInParent<Enemy>() != null || other.GetComponentInParent<Drone>() != null) continue;
                return true;
            }
            return false;
        }

        /// <summary>Where the pilot's cross is pointing in the world: the first solid thing beyond the helicopter itself.</summary>
        private Vector3 AimPoint(out bool solid)
        {
            PlayerController player = PlayerController.Instance;
            Transform view = player != null && player.cameraPivot != null ? player.cameraPivot : transform;
            Vector3 target = view.position + view.forward * 320f;
            solid = false;
            float nearest = float.MaxValue;
            float skip = Sighted ? 0.5f : cameraDistance + 4f;
            foreach (RaycastHit hit in Physics.RaycastAll(view.position, view.forward, 320f, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(transform) || hit.distance < skip || hit.distance >= nearest) continue;
                if (hit.collider.GetComponentInParent<PlayerController>() != null) continue;
                nearest = hit.distance;
                target = hit.point;
                solid = true;
            }
            return target;
        }

        /// <summary>
        /// Nose cannon: heavy rounds that burst where they land, so a near miss still hurts.
        /// It fires at whatever is under the cross in the middle of the screen.
        /// </summary>
        private void Fire()
        {
            nextShotTime = Time.time + 1f / fireRate;
            Vector3 from = gunMuzzle != null ? gunMuzzle.position : transform.position + transform.forward * 3f;
            Vector3 target = AimPoint(out bool _);
            Vector3 direction = ((target - from).normalized + Random.insideUnitSphere * 0.0045f).normalized;

            const float range = 330f;
            Vector3 end = WeaponController.ResolveShot(from, direction, range, gunDamage, 1.5f);
            if ((end - from).magnitude < range - 1f)
            {
                // The shell bursts: light damage to anything within a couple of metres, none to the pilot.
                Grenade.Blast(end, 2.4f, 38f, 0f);
                Effects.Impact(end, -direction, false);
            }
            Effects.Tracer(from, end, new Color(1f, 0.75f, 0.3f));
            Effects.MuzzleFlash(from, direction, null, 0.7f);
            Effects.Play2D(Effects.HeavyShotClip, 0.75f, Random.Range(0.86f, 0.94f));

            // The whole machine shudders with each round.
            PlayerController player = PlayerController.Instance;
            if (player != null) player.AddRecoil(Sighted ? 0.12f : 0.22f, Random.Range(-0.12f, 0.12f));
        }

        /// <summary>Rockets from the pods on either side, one at a time; they refill slowly.</summary>
        private void FireRocket(GameManager game)
        {
            if (Rockets <= 0)
            {
                nextRocketTime = Time.time + 0.6f;
                Effects.Play2D(Effects.ClickClip, 0.5f, 0.7f);
                if (game != null) game.Notify("Rockets reloading");
                return;
            }
            Rockets--;
            nextRocketTime = Time.time + 0.32f;
            nextRocketRefill = Mathf.Max(nextRocketRefill, Time.time + 5f);
            rocketLeft = !rocketLeft;

            Vector3 target = AimPoint(out bool _);
            Vector3 pod = transform.position + transform.right * (rocketLeft ? -2.1f : 2.1f) - transform.up * 0.7f + transform.forward * 2.2f;
            Vector3 direction = (target - pod).normalized;
            Rocket.Launch(pod, direction, false);
            Effects.MuzzleFlash(pod, direction, null, 0.9f);
            Effects.Play2D(Effects.RocketLaunchClip, Effects.HasRocketLaunch ? 0.9f : 0.5f, Effects.RocketLaunchPitch);
            PlayerController player = PlayerController.Instance;
            if (player != null) player.AddRecoil(0.5f, rocketLeft ? 0.3f : -0.3f);
        }
    }
}
