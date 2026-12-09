using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// A jeep with a driver's seat and a mounted machine gun on the back.
    /// F gets in and out, X swaps seats. It follows the forest floor, stops against trees and rocks,
    /// runs soldiers over, and can be destroyed. In multiplayer the driver's machine moves it for everyone.
    /// </summary>
    public class Vehicle : MonoBehaviour
    {
        public const int Driver = 0;
        public const int Gunner = 1;

        public static readonly List<Vehicle> All = new List<Vehicle>();
        /// <summary>The vehicle the local player is sitting in, if any.</summary>
        public static Vehicle Local { get; private set; }
        public static int LocalSeat { get; private set; } = -1;
        public static bool LocalOnGun => Local != null && LocalSeat == Gunner;

        [Header("Assigned by the scene builder")]
        public Transform[] seats = new Transform[2];
        /// <summary>Front left, front right, rear left, rear right.</summary>
        public Transform[] wheels = new Transform[4];
        public Transform gunYaw;
        public Transform gunPitch;
        public Transform gunMuzzle;
        public Renderer[] renderers;

        public float maxHealth = 500f;
        public float maxSpeed = 13f;
        public float reverseSpeed = 6f;
        public float acceleration = 8f;
        public float turnRate = 80f;
        public float wheelRadius = 0.4f;
        public Vector3 bodyCentre = new Vector3(0f, 0.9f, 0f);
        public Vector3 bodyHalfSize = new Vector3(0.9f, 0.4f, 1.95f);

        public float Health { get; private set; }
        public bool Wrecked { get; private set; }
        public float Speed => speed;
        /// <summary>Automated tests drive with this instead of the keyboard (x = steering, y = throttle).</summary>
        [System.NonSerialized] public Vector2 testInput;

        private readonly long[] seatOwner = { -1, -1 };
        private float speed;
        private float steer;
        private float yaw;
        private float wheelSpin;
        private Vector3 homePosition;
        private Quaternion homeRotation;
        private float enterTime;
        private float nextSendTime;
        private float lastBumpTime;

        // Pose reported by whoever is driving on another machine.
        private bool hasNetPose;
        private Vector3 netPosition;
        private Quaternion netRotation;
        private float netSpeed;

        // Mounted gun.
        private float heat;
        private bool overheated;
        private float nextShotTime;

        private AudioSource engine;
        private GUIStyle labelStyle, hintStyle;
        private MaterialPropertyBlock tintBlock;

        private int Index => All.IndexOf(this);
        private static long LocalId => NetPlayer.Local != null ? (long)NetPlayer.Local.OwnerClientId : 0;

        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Start()
        {
            Health = maxHealth;
            // Settle onto the ground the scene builder parked it on.
            Vector3 position = transform.position;
            position.y = MissionManager.GroundHeight(position.x, position.z);
            transform.position = position;
            homePosition = position;
            homeRotation = transform.rotation;
            yaw = transform.eulerAngles.y;
            FollowGround(1f);
            homeRotation = transform.rotation;

            engine = gameObject.AddComponent<AudioSource>();
            engine.clip = EngineClip();
            engine.loop = true;
            engine.spatialBlend = 1f;
            engine.rolloffMode = AudioRolloffMode.Linear;
            engine.minDistance = 4f;
            engine.maxDistance = 45f;
            engine.volume = 0f;
            engine.Play();
        }

        /// <summary>Low looping engine rumble.</summary>
        private static AudioClip EngineClip()
        {
            const int rate = 22050;
            int length = rate / 4;
            float[] samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float saw = Mathf.Repeat(t * 56f, 1f) * 2f - 1f;
                float pulse = Mathf.Sin(t * Mathf.PI * 2f * 28f) > 0.2f ? 1f : -0.6f;
                samples[i] = (saw * 0.35f + pulse * 0.3f + Mathf.Sin(t * Mathf.PI * 2f * 112f) * 0.15f) * 0.6f;
            }
            AudioClip clip = AudioClip.Create("Engine", length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        // ---------- Reset ----------

        /// <summary>Puts every vehicle back where it was parked, repaired and empty.</summary>
        public static void ResetAll()
        {
            if (Local != null) Local.ExitLocal(true);
            foreach (Vehicle vehicle in All) vehicle.ResetVehicle();
        }

        /// <summary>After a map change: the parking spot keeps its place but rests on the new ground.</summary>
        public void SnapHomeToGround()
        {
            if (Local == this) ExitLocal(true);
            homePosition.y = MissionManager.GroundHeight(homePosition.x, homePosition.z);
            homeRotation = Quaternion.Euler(0f, homeRotation.eulerAngles.y, 0f);
            ResetVehicle();
        }

        private void ResetVehicle()
        {
            transform.SetPositionAndRotation(homePosition, homeRotation);
            yaw = homeRotation.eulerAngles.y;
            Health = maxHealth;
            Wrecked = false;
            speed = 0f;
            steer = 0f;
            heat = 0f;
            overheated = false;
            hasNetPose = false;
            seatOwner[0] = seatOwner[1] = -1;
            Tint(Color.white);
        }

        private void Tint(Color colour)
        {
            if (renderers == null) return;
            if (tintBlock == null) tintBlock = new MaterialPropertyBlock();
            foreach (Renderer target in renderers)
            {
                if (target == null) continue;
                if (colour == Color.white) { target.SetPropertyBlock(null); continue; }
                Color baseColour = target.sharedMaterial != null && target.sharedMaterial.HasProperty("_BaseColor")
                    ? target.sharedMaterial.GetColor("_BaseColor") : Color.white;
                tintBlock.SetColor("_BaseColor", baseColour * colour);
                target.SetPropertyBlock(tintBlock);
            }
        }

        // ---------- Per-frame ----------

        private void Update()
        {
            float dt = Time.deltaTime;
            bool localDriver = Local == this && LocalSeat == Driver;

            if (!Wrecked)
            {
                if (localDriver) Drive(dt);
                else if (seatOwner[Driver] >= 0 && hasNetPose)
                {
                    // Someone else is driving: follow what their machine reports.
                    transform.position = Vector3.Lerp(transform.position, netPosition, 12f * dt);
                    transform.rotation = Quaternion.Slerp(transform.rotation, netRotation, 12f * dt);
                    speed = netSpeed;
                }
                else
                {
                    speed = 0f;
                    steer = Mathf.MoveTowards(steer, 0f, 4f * dt);
                }

                LocalInput();
                if (Local == this && LocalSeat == Gunner) UpdateGun(dt);
            }

            // Wheels roll with the speed; the front pair turns with the steering.
            wheelSpin += speed / Mathf.Max(0.1f, wheelRadius) * Mathf.Rad2Deg * dt;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                wheels[i].localRotation = Quaternion.Euler(0f, i < 2 ? steer * 28f : 0f, 0f) * Quaternion.Euler(wheelSpin, 0f, 0f);
            }

            if (engine != null)
            {
                bool running = !Wrecked && (seatOwner[Driver] >= 0 || localDriver);
                engine.volume = Mathf.MoveTowards(engine.volume, running ? 0.3f : 0f, 1.5f * dt);
                engine.pitch = 0.7f + Mathf.Abs(speed) / maxSpeed * 0.9f;
            }
        }

        private void Drive(float dt)
        {
            Keyboard keyboard = Keyboard.current;
            GameManager game = GameManager.Instance;
            bool playable = keyboard != null && (game == null || !game.IsHalted) && Cursor.lockState == CursorLockMode.Locked;

            float throttle = playable ? (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f) : 0f;
            float steerInput = playable ? (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f) : 0f;
            bool brake = !playable || keyboard.spaceKey.isPressed;
            if (testInput != Vector2.zero)
            {
                steerInput = testInput.x;
                throttle = testInput.y;
                brake = false;
            }

            float target = throttle > 0f ? maxSpeed : throttle < 0f ? -reverseSpeed : 0f;
            bool reversing = Mathf.Abs(speed) > 0.5f && Mathf.Abs(target) > 0.01f && Mathf.Sign(target) != Mathf.Sign(speed);
            float rate = throttle == 0f ? 5f : reversing ? 18f : acceleration;
            if (brake) { target = 0f; rate = 24f; }
            speed = Mathf.MoveTowards(speed, target, rate * dt);
            steer = Mathf.MoveTowards(steer, steerInput, 4f * dt);

            // Steering only bites while the jeep is rolling, and is gentler at full speed.
            float grip = Mathf.Clamp(speed / 5f, -1f, 1f);
            yaw += steer * turnRate * grip * Mathf.Lerp(1f, 0.6f, Mathf.Abs(speed) / maxSpeed) * dt;

            Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 step = forward * speed * dt;
            if (step.sqrMagnitude > 0.0000001f && TooDeep(transform.position + step + forward * Mathf.Sign(speed) * 1.6f))
                speed = 0f; // The engine would flood: stop at the water's edge.
            else if (step.sqrMagnitude > 0.0000001f && !Blocked(step, forward))
                transform.position += step;
            FollowGround(dt * 10f);

            // Tell the other players where the jeep is.
            if (NetPlayer.Local != null && Time.time >= nextSendTime)
            {
                nextSendTime = Time.time + 0.07f;
                NetPlayer.Local.SendVehiclePose(Index, transform.position, transform.rotation, speed);
            }
        }

        private static bool TooDeep(Vector3 point)
        {
            if (!Water.Active) return false;
            point.y = MissionManager.GroundHeight(point.x, point.z);
            return Water.Depth(point) > 0.8f;
        }

        /// <summary>Checks the path ahead. Soldiers are run over, built pieces are rammed, everything else stops the jeep.</summary>
        private bool Blocked(Vector3 step, Vector3 forward)
        {
            Vector3 centre = transform.TransformPoint(bodyCentre);
            RaycastHit[] hits = Physics.BoxCastAll(centre, bodyHalfSize, step.normalized, transform.rotation, step.magnitude + 0.08f,
                ~(1 << 2), QueryTriggerInteraction.Ignore);
            bool blocked = false;
            foreach (RaycastHit hit in hits)
            {
                Collider other = hit.collider;
                if (other.transform.IsChildOf(transform) || other.name == "Ground") continue;
                if (other.GetComponentInParent<NetPlayer>() != null || other.GetComponentInParent<PlayerController>() != null) continue;

                Enemy enemy = other.GetComponentInParent<Enemy>();
                if (enemy != null)
                {
                    if (enemy.IsDead) continue;
                    if (Mathf.Abs(speed) > 3.5f)
                    {
                        bool killed = enemy.TakeDamage(600f, forward * Mathf.Sign(speed), false);
                        if (GameManager.Instance != null) GameManager.Instance.RegisterHit(false, killed);
                        Effects.BodyFall(enemy.transform.position);
                        speed *= 0.9f;
                        continue;
                    }
                    blocked = true;
                    continue;
                }

                BuildPiece piece = other.GetComponentInParent<BuildPiece>();
                if (piece != null && Mathf.Abs(speed) > 4f)
                    BuildController.Damage(piece, Mathf.Abs(speed) * 22f, hit.point);
                blocked = true;
            }
            if (!blocked) return false;

            if (Mathf.Abs(speed) > 4f && Time.time - lastBumpTime > 0.4f)
            {
                lastBumpTime = Time.time;
                Effects.BodyFall(centre + forward * Mathf.Sign(speed) * bodyHalfSize.z);
            }
            speed = -speed * 0.2f;
            return true;
        }

        /// <summary>Rests the four wheels on the forest floor and tilts the body to match the slope.</summary>
        private void FollowGround(float blend)
        {
            Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
            Vector3 position = transform.position;
            Vector3 Wheel(float x, float z)
            {
                Vector3 point = position + flat * new Vector3(x, 0f, z);
                point.y = MissionManager.GroundHeight(point.x, point.z);
                return point;
            }
            Vector3 frontLeft = Wheel(-0.8f, 1.3f), frontRight = Wheel(0.8f, 1.3f);
            Vector3 rearLeft = Wheel(-0.8f, -1.3f), rearRight = Wheel(0.8f, -1.3f);

            Vector3 along = (frontLeft + frontRight - rearLeft - rearRight) * 0.5f;
            Vector3 across = (frontRight + rearRight - frontLeft - rearLeft) * 0.5f;
            Vector3 up = Vector3.Cross(along, across).normalized;
            if (up.y < 0f) up = -up;
            if (along.sqrMagnitude < 0.0001f || up.sqrMagnitude < 0.5f) return;

            float height = (frontLeft.y + frontRight.y + rearLeft.y + rearRight.y) * 0.25f;
            blend = Mathf.Clamp01(blend);
            position.y = Mathf.Lerp(position.y, height, blend);
            transform.SetPositionAndRotation(position, Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(along.normalized, up), blend));
        }

        // ---------- Getting in and out ----------

        private void LocalInput()
        {
            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            Keyboard keyboard = Keyboard.current;
            if (player == null || game == null || game.IsHalted || keyboard == null) return;

            if (Local == null)
            {
                Vector3 gap = player.transform.position - transform.position;
                if (Mathf.Abs(gap.y) > 2.5f) return;
                gap.y = 0f;
                if (gap.sqrMagnitude > 3.6f * 3.6f) return;

                int seat = seatOwner[Driver] < 0 ? Driver : seatOwner[Gunner] < 0 ? Gunner : -1;
                if (seat < 0) { game.SetPrompt("The jeep is full"); return; }
                game.SetPrompt(seat == Driver ? "F   -   Drive the jeep" : "F   -   Man the jeep's gun");
                if (keyboard.fKey.wasPressedThisFrame) EnterLocal(seat);
            }
            else if (Local == this && Time.time - enterTime > 0.25f)
            {
                if (keyboard.fKey.wasPressedThisFrame) ExitLocal(true);
                else if (keyboard.xKey.wasPressedThisFrame) SwitchSeat();
            }
        }

        private void EnterLocal(int seat)
        {
            PlayerController player = PlayerController.Instance;
            if (player == null || seats[seat] == null) return;
            Local = this;
            LocalSeat = seat;
            seatOwner[seat] = LocalId;
            enterTime = Time.time;
            if (seat == Driver) yaw = transform.eulerAngles.y;
            player.SetSeat(seats[seat]);
            Effects.Play2D(Effects.ClickClip, 0.6f, 0.7f);
            if (NetPlayer.Local != null) NetPlayer.Local.SendVehicleSeat(Index, seat, true);
        }

        private void SwitchSeat()
        {
            int other = 1 - LocalSeat;
            PlayerController player = PlayerController.Instance;
            if (player == null || seatOwner[other] >= 0 || seats[other] == null) return;
            if (NetPlayer.Local != null) NetPlayer.Local.SendVehicleSeat(Index, LocalSeat, false);
            seatOwner[LocalSeat] = -1;
            LocalSeat = other;
            seatOwner[other] = LocalId;
            enterTime = Time.time;
            speed = 0f;
            if (other == Driver) yaw = transform.eulerAngles.y;
            player.SetSeat(seats[other]);
            Effects.Play2D(Effects.ClickClip, 0.6f, 0.7f);
            if (NetPlayer.Local != null) NetPlayer.Local.SendVehicleSeat(Index, other, true);
        }

        /// <summary>Takes the local player out. With findSpot they are stood next to the jeep; otherwise the caller places them.</summary>
        public void ExitLocal(bool findSpot)
        {
            if (Local != this) return;
            PlayerController player = PlayerController.Instance;
            int seat = LocalSeat;
            if (NetPlayer.Local != null)
            {
                if (seat == Driver) NetPlayer.Local.SendVehiclePose(Index, transform.position, transform.rotation, 0f);
                NetPlayer.Local.SendVehicleSeat(Index, seat, false);
            }
            seatOwner[seat] = -1;
            Local = null;
            LocalSeat = -1;
            speed = 0f;
            if (player == null) return;
            float facing = player.transform.eulerAngles.y;
            player.SetSeat(null);
            if (!findSpot) return;

            // Step out on the driver's side if there is room, otherwise wherever is free.
            Vector3[] offsets = { new Vector3(-2f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(0f, 0f, -3.2f), new Vector3(0f, 0f, 3.2f) };
            Vector3 spot = transform.position + Vector3.up * 1.6f;
            foreach (Vector3 offset in offsets)
            {
                Vector3 candidate = transform.TransformPoint(offset);
                candidate.y = MissionManager.GroundHeight(candidate.x, candidate.z) + 0.1f;
                if (Physics.CheckCapsule(candidate + Vector3.up * 0.5f, candidate + Vector3.up * 1.4f, 0.36f, ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                spot = candidate;
                break;
            }
            player.TeleportTo(spot, facing);
        }

        // ---------- Mounted gun ----------

        private void UpdateGun(float dt)
        {
            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            Mouse mouse = Mouse.current;
            if (player == null || player.cameraPivot == null) return;
            Transform view = player.cameraPivot;

            // The gun points where the gunner looks.
            Vector3 local = transform.InverseTransformDirection(view.forward);
            if (gunYaw != null) gunYaw.localRotation = Quaternion.Euler(0f, Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, 0f);
            if (gunPitch != null) gunPitch.localRotation = Quaternion.Euler(-Mathf.Asin(Mathf.Clamp(local.y, -1f, 1f)) * Mathf.Rad2Deg, 0f, 0f);

            heat = Mathf.Max(0f, heat - 0.28f * dt);
            if (overheated && heat < 0.35f) overheated = false;

            bool playable = mouse != null && (game == null || !game.IsHalted) && Cursor.lockState == CursorLockMode.Locked;
            if (!playable || !mouse.leftButton.isPressed || overheated || Time.time < nextShotTime) return;
            nextShotTime = Time.time + 1f / 11f;

            Vector2 spread = Random.insideUnitCircle * 0.9f;
            Vector3 direction = view.rotation * Quaternion.Euler(-spread.y, spread.x, 0f) * Vector3.forward;
            Vector3 end = WeaponController.ResolveShot(view.position, direction, 170f, 30f, 2f);
            Vector3 from = gunMuzzle != null ? gunMuzzle.position : view.position + view.forward;
            Effects.MuzzleFlash(from, direction, gunMuzzle, 0.34f);
            Effects.Tracer(from, end, new Color(1f, 0.9f, 0.55f, 0.9f));
            Effects.Play2D(Effects.HeavyShotClip, 0.75f, Random.Range(1f, 1.08f));
            WeaponController.RaiseShot(from, end, false);
            player.AddRecoil(0.28f, Random.Range(-0.22f, 0.22f));

            heat += 0.028f;
            if (heat >= 1f)
            {
                overheated = true;
                Effects.Play2D(Effects.ClickClip, 0.8f, 0.6f);
            }
        }

        // ---------- Damage ----------

        /// <summary>Damages a vehicle for every player in the match (or directly when playing alone).</summary>
        public static void Damage(Vehicle vehicle, float amount)
        {
            if (vehicle == null || vehicle.Wrecked) return;
            if (NetPlayer.Local != null) NetPlayer.Local.SendVehicleDamage(vehicle.Index, amount);
            else vehicle.ApplyDamage(amount);
        }

        public void ApplyDamage(float amount)
        {
            if (Wrecked) return;
            Health -= amount;
            if (Health > 0f) return;

            Health = 0f;
            Wrecked = true;
            speed = 0f;
            Vector3 centre = transform.TransformPoint(bodyCentre);
            Effects.Explosion(centre, 6f);
            Tint(new Color(0.18f, 0.17f, 0.16f));
            if (Local == this)
            {
                ExitLocal(true);
                if (GameManager.Instance != null) GameManager.Instance.DamagePlayer(35f, centre);
                if (GameManager.Instance != null) GameManager.Instance.ShowBanner("JEEP DESTROYED");
            }
            seatOwner[0] = seatOwner[1] = -1;
        }

        // ---------- Multiplayer ----------

        public static Vehicle Get(int index)
        {
            return index >= 0 && index < All.Count ? All[index] : null;
        }

        /// <summary>Another player sat down in, or left, one of the seats.</summary>
        public void NetSeat(long client, int seat, bool entered)
        {
            if (seat < 0 || seat >= seatOwner.Length) return;
            if (entered) seatOwner[seat] = client;
            else if (seatOwner[seat] == client)
            {
                seatOwner[seat] = -1;
                if (seat == Driver && hasNetPose) transform.SetPositionAndRotation(netPosition, netRotation);
            }
        }

        /// <summary>Where the driver's machine says the jeep is.</summary>
        public void NetPose(Vector3 position, Quaternion rotation, float currentSpeed)
        {
            if (Local == this && LocalSeat == Driver) return;
            netPosition = position;
            netRotation = rotation;
            netSpeed = currentSpeed;
            hasNetPose = true;
        }

        /// <summary>A player left the match: any seat they held is free again.</summary>
        public static void FreeSeatsOf(long client)
        {
            foreach (Vehicle vehicle in All)
                for (int i = 0; i < vehicle.seatOwner.Length; i++)
                    if (vehicle.seatOwner[i] == client) vehicle.seatOwner[i] = -1;
        }

        // ---------- HUD ----------

        private void OnGUI()
        {
            if (Local != this) return;
            MissionManager missions = MissionManager.Instance;
            if (missions != null && !missions.IsPlaying) return;
            if (labelStyle == null)
            {
                Font font = missions != null ? missions.bodyFont : null;
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 26, font = font, alignment = TextAnchor.MiddleLeft };
                labelStyle.normal.textColor = Color.white;
                hintStyle = new GUIStyle(labelStyle) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            }

            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float cx = Screen.width / scale / 2f;
            Texture2D white = Texture2D.whiteTexture;
            bool gunner = LocalSeat == Gunner;

            GUI.color = new Color(0f, 0f, 0f, 0.4f);
            GUI.DrawTexture(new Rect(cx - 250, 950, 500, 110), white);
            GUI.color = new Color(1f, 0.72f, 0.25f);
            GUI.Label(new Rect(cx - 232, 954, 300, 34), gunner ? "MOUNTED GUN" : "JEEP", labelStyle);
            GUI.color = Color.white;
            GUI.Label(new Rect(cx + 40, 954, 190, 34), Mathf.RoundToInt(Mathf.Abs(speed) * 3.6f) + " km/h",
                new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleRight });

            // Armour.
            GUI.color = new Color(1f, 1f, 1f, 0.2f);
            GUI.DrawTexture(new Rect(cx - 232, 994, 464, 8), white);
            GUI.color = Color.Lerp(new Color(0.9f, 0.2f, 0.15f), new Color(0.6f, 0.85f, 0.5f), Health / maxHealth);
            GUI.DrawTexture(new Rect(cx - 232, 994, 464f * Mathf.Clamp01(Health / maxHealth), 8), white);

            // Gun heat.
            if (gunner)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.2f);
                GUI.DrawTexture(new Rect(cx - 232, 1008, 464, 6), white);
                GUI.color = overheated ? new Color(1f, 0.2f, 0.1f) : Color.Lerp(new Color(1f, 0.85f, 0.4f), new Color(1f, 0.35f, 0.1f), heat);
                GUI.DrawTexture(new Rect(cx - 232, 1008, 464f * Mathf.Clamp01(heat), 6), white);
            }

            GUI.color = new Color(1f, 1f, 1f, 0.75f);
            string hint = gunner
                ? (overheated ? "OVERHEATED   -   let it cool" : "LEFT MOUSE fire     X driver's seat     F get out")
                : "W A S D drive     SPACE brake     X gun     F get out";
            GUI.Label(new Rect(cx - 250, 1022, 500, 30), hint, hintStyle);
            GUI.color = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }
    }
}
