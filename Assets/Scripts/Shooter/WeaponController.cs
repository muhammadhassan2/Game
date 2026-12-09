using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// Player weapons on the camera: firing, aiming down sights, recoil, sway, spread,
    /// reloading, weapon switching and grenades.
    /// </summary>
    public class WeaponController : MonoBehaviour
    {
        [Serializable]
        public class Weapon
        {
            public string displayName = "Rifle";
            public Transform model;
            public Transform muzzle;
            /// <summary>Where the right and left wrists sit on this weapon.</summary>
            public Transform rightGrip;
            public Transform leftGrip;
            /// <summary>The part that is pulled out and pushed back in during a reload.</summary>
            public Transform magazine;
            /// <summary>Where the magazine travels when removed, relative to the weapon (down and to the left).</summary>
            public Vector3 magazineOutOffset = new Vector3(-0.07f, -0.3f, 0.02f);
            /// <summary>Where the left wrist sits while holding the magazine, relative to the magazine's centre.</summary>
            public Vector3 magazineHandOffset = new Vector3(-0.04f, -0.06f, -0.03f);
            /// <summary>For weapons loaded from above: the clip is only visible while it is being inserted.</summary>
            public bool hideMagazineAtRest;
            public Vector3 hipPosition = new Vector3(0.22f, -0.2f, 0.45f);
            public Vector3 adsPosition = new Vector3(0f, -0.115f, 0.32f);
            /// <summary>Where spent casings leave the gun, relative to the weapon model.</summary>
            public Vector3 ejectPosition = new Vector3(0.03f, 0.03f, 0.02f);
            public bool automatic = true;
            public float damage = 34f;
            public float headshotMultiplier = 2.5f;
            public float fireRate = 10f;
            public float range = 150f;
            public int magazineSize = 30;
            public int reserveAmmo = 120;
            public float reloadTime = 1.9f;
            public float hipSpread = 2.2f;
            public float adsSpread = 0.25f;
            public float recoilPitch = 1.1f;
            public float recoilYaw = 0.5f;
            public float adsFov = 50f;
            public float muzzleFlashSize = 0.22f;
            /// <summary>Use the pistol recording instead of the rifle one.</summary>
            public bool pistolSound;
            /// <summary>Use the AK recording.</summary>
            public bool akSound;
            /// <summary>Use the full-power rifle recording (marksman rifle).</summary>
            public bool heavySound;
            /// <summary>Playback pitch of the shot; lower sounds heavier.</summary>
            public float shotPitch = 1f;
            /// <summary>False for weapons that have to be found in a crate or taken from a soldier.</summary>
            public bool startOwned = true;
            /// <summary>Aiming looks through a telescopic sight instead of over the barrel.</summary>
            public bool scoped;
            /// <summary>A scope that can be fitted to this weapon with T (hidden until then).</summary>
            public Transform scopeModel;
            /// <summary>Field of view through the fitted scope.</summary>
            public float scopeFov = 20f;
            /// <summary>True while the optional scope is fitted.</summary>
            [NonSerialized] public bool scopeOn;
            /// <summary>Fires rockets instead of bullets.</summary>
            public bool launcher;
            /// <summary>Level at which the player has this weapon from the start (0 = never).</summary>
            public int unlockLevel;

            [NonSerialized] public int baseMagazine;
            [NonSerialized] public float baseReload, baseRecoilPitch, baseRecoilYaw;

            [NonSerialized] public bool owned;

            [NonSerialized] public int ammo;
            [NonSerialized] public Vector3 magazineRestPosition, magazineCentreLocal, leftGripRestPosition;
            [NonSerialized] public Quaternion leftGripRestRotation;
            [NonSerialized] public Renderer magazineRenderer;
            [NonSerialized] public int reserve;
        }

        public static WeaponController Instance { get; private set; }

        /// <summary>Raised for every shot: muzzle position, impact point, and whether it was the pistol.</summary>
        public static event Action<Vector3, Vector3, bool> ShotFired;
        /// <summary>Raised when a rocket is fired: start position and direction.</summary>
        public static event Action<Vector3, Vector3> RocketFired;
        /// <summary>Raised when a grenade is thrown: start position and throw velocity.</summary>
        public static event Action<Vector3, Vector3> GrenadeThrown;

        public Weapon[] weapons = new Weapon[0];
        public Grenade grenadePrefab;
        /// <summary>See-through material for the grenade's aiming arc.</summary>
        public Material arcMaterial;
        public float minThrowSpeed = 11f;
        public float maxThrowSpeed = 22f;
        public float fullChargeTime = 0.9f;
        public int startGrenades = 3;
        public int maxGrenades = 4;
        public float baseFov = 75f;

        public Weapon Current => weapons.Length > 0 ? weapons[currentIndex] : null;
        public bool IsAiming { get; private set; }
        public bool IsReloading { get; private set; }
        public int Grenades { get; private set; }
        /// <summary>Most grenades the player can carry, including the level bonus.</summary>
        public int MaxGrenades => maxGrenades + extraGrenade;
        private int extraGrenade;
        /// <summary>Current crosshair spread in degrees, for the HUD.</summary>
        public float CurrentSpread { get; private set; }

        /// <summary>Where the right hand goes while a grenade is being held; null otherwise.</summary>
        public Transform GrenadeGrip => grenadeView != null && grenadeView.gameObject.activeSelf ? grenadeGrip : null;
        /// <summary>True while looking through a telescopic sight.</summary>
        public bool IsScoped => IsAiming && Current != null && UsesScope(Current) && aimBlend > 0.85f;
        /// <summary>How much the mouse is slowed while looking through the current scope.</summary>
        public float ScopeSensitivity => Current != null && Current.scoped ? 0.22f : 0.38f;

        private static bool UsesScope(Weapon weapon)
        {
            return weapon.scoped || weapon.scopeOn;
        }

        private void SetScope(Weapon weapon, bool on)
        {
            weapon.scopeOn = on && weapon.scopeModel != null;
            if (weapon.scopeModel != null) weapon.scopeModel.gameObject.SetActive(weapon.scopeOn);
        }
        private Texture2D scopeTexture;
        private float nextMeleeTime;
        private float jab;
        /// <summary>True while G is held and the throw is being aimed.</summary>
        public bool IsHoldingGrenade => grenadeHeld;

        // Grenade throw: hold G to aim (an arc shows the flight), release to throw. Holding longer throws further.
        /// <summary>Automated tests hold the grenade with this instead of the G key.</summary>
        [NonSerialized] public bool testHoldGrenade;
        /// <summary>Automated tests aim down the sights with this instead of the right mouse button.</summary>
        [NonSerialized] public bool testAim;
        private bool grenadeHeld;
        private float grenadeCharge;
        private float grenadeHoldStart;
        private float throwEndTime;
        private Transform grenadeView, grenadeGrip, landingMarker;
        private LineRenderer arc;
        private readonly Vector3[] arcPoints = new Vector3[60];

        private Camera cam;
        private int currentIndex;
        private float nextFireTime;
        private float reloadEndTime;
        private float switchEndTime;
        private float bloom;

        // Weapon pose: a smoothed base pose (hip, sights, sprint, reload) plus instant offsets (recoil, sway, bob).
        private Vector3 posePosition;
        private Quaternion poseRotation = Quaternion.identity;
        private float aimBlend;
        private float kickBack;
        private float kickPitch;
        private float kickRoll;
        private Vector2 sway;
        private float bobPhase;
        private float bobAmount;

        private void Awake()
        {
            Instance = this;
            cam = GetComponent<Camera>();
            foreach (Weapon weapon in weapons)
            {
                weapon.baseMagazine = weapon.magazineSize;
                weapon.baseReload = weapon.reloadTime;
                weapon.baseRecoilPitch = weapon.recoilPitch;
                weapon.baseRecoilYaw = weapon.recoilYaw;
            }
            foreach (Weapon weapon in weapons)
            {
                // Remember where the magazine and the support hand rest, so reloads can return to them.
                if (weapon.leftGrip != null)
                {
                    weapon.leftGripRestPosition = weapon.leftGrip.localPosition;
                    weapon.leftGripRestRotation = weapon.leftGrip.localRotation;
                }
                if (weapon.magazine == null) continue;
                weapon.magazineRestPosition = weapon.magazine.localPosition;
                weapon.magazineRenderer = weapon.magazine.GetComponentInChildren<Renderer>(true);
                MeshFilter filter = weapon.magazine.GetComponentInChildren<MeshFilter>(true);
                weapon.magazineCentreLocal = filter != null && filter.sharedMesh != null
                    ? weapon.magazine.InverseTransformPoint(filter.transform.TransformPoint(filter.sharedMesh.bounds.center))
                    : Vector3.zero;
                if (weapon.hideMagazineAtRest && weapon.magazineRenderer != null) weapon.magazineRenderer.enabled = false;
            }
            BuildGrenadeView();
            ResetAll();
        }

        /// <summary>The grenade seen in the hand, the aiming arc and the ring that marks where it will land.</summary>
        private void BuildGrenadeView()
        {
            grenadeView = new GameObject("Grenade In Hand").transform;
            grenadeView.SetParent(transform, false);
            GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(ball.GetComponent<Collider>());
            ball.transform.SetParent(grenadeView, false);
            ball.transform.localScale = new Vector3(0.075f, 0.095f, 0.075f);
            Renderer ballRenderer = ball.GetComponent<Renderer>();
            Renderer source = grenadePrefab != null ? grenadePrefab.GetComponent<Renderer>() : null;
            if (source != null) ballRenderer.sharedMaterial = source.sharedMaterial;
            ballRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            GameObject cap = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(cap.GetComponent<Collider>());
            cap.transform.SetParent(grenadeView, false);
            cap.transform.localPosition = new Vector3(0f, 0.055f, 0f);
            cap.transform.localScale = new Vector3(0.03f, 0.03f, 0.03f);
            cap.GetComponent<Renderer>().sharedMaterial = ballRenderer.sharedMaterial;
            cap.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            grenadeGrip = new GameObject("Grenade Grip").transform;
            grenadeGrip.SetParent(grenadeView, false);
            grenadeGrip.localPosition = new Vector3(0.025f, -0.05f, -0.07f);
            if (weapons.Length > 0 && weapons[0].rightGrip != null) grenadeGrip.localRotation = weapons[0].rightGrip.localRotation;
            grenadeView.gameObject.SetActive(false);

            arc = new GameObject("Grenade Arc").AddComponent<LineRenderer>();
            arc.useWorldSpace = true;
            arc.widthMultiplier = 0.085f;
            arc.widthCurve = new AnimationCurve(new Keyframe(0f, 0.08f), new Keyframe(0.12f, 0.45f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1f));
            arc.numCapVertices = 2;
            arc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arc.receiveShadows = false;
            if (arcMaterial != null) arc.sharedMaterial = arcMaterial;
            arc.enabled = false;

            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(ring.GetComponent<Collider>());
            ring.name = "Grenade Landing Marker";
            ring.transform.localScale = new Vector3(1.7f, 0.02f, 1.7f);
            Renderer ringRenderer = ring.GetComponent<Renderer>();
            if (arcMaterial != null) ringRenderer.sharedMaterial = arcMaterial;
            ringRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            landingMarker = ring.transform;
            ring.SetActive(false);
        }

        private float ThrowSpeed => Mathf.Lerp(minThrowSpeed, maxThrowSpeed, grenadeCharge);
        private Vector3 ThrowOrigin => transform.position + transform.forward * 0.55f + transform.right * 0.22f - transform.up * 0.12f;
        private Vector3 ThrowVelocity => transform.forward * ThrowSpeed + Vector3.up * (ThrowSpeed * 0.2f);

        private void CancelGrenade()
        {
            grenadeHeld = false;
            if (arc != null) arc.enabled = false;
            if (landingMarker != null) landingMarker.gameObject.SetActive(false);
            if (grenadeView != null && Time.time >= throwEndTime) grenadeView.gameObject.SetActive(false);
        }

        /// <summary>Draws the path the grenade will fly, up to the first thing it hits.</summary>
        private void UpdateArc()
        {
            Vector3 point = ThrowOrigin;
            Vector3 velocity = ThrowVelocity;
            const float step = 0.045f;
            int count = 0;
            bool landed = false;
            Vector3 normal = Vector3.up;
            arcPoints[count++] = point;
            while (count < arcPoints.Length)
            {
                Vector3 next = point + velocity * step;
                velocity += Physics.gravity * step;
                if (Physics.Linecast(point, next, out RaycastHit hit, ~(1 << 2), QueryTriggerInteraction.Ignore))
                {
                    arcPoints[count++] = hit.point;
                    normal = hit.normal;
                    landed = true;
                    break;
                }
                point = next;
                arcPoints[count++] = point;
            }
            // The line starts thin at the hand (see the width curve) so it does not blur the view.
            const int skip = 1;
            if (count > skip + 1)
            {
                arc.positionCount = count - skip;
                for (int i = skip; i < count; i++) arc.SetPosition(i - skip, arcPoints[i]);
                arc.enabled = true;
            }
            else arc.enabled = false;
            landingMarker.gameObject.SetActive(landed);
            if (landed)
            {
                landingMarker.position = arcPoints[count - 1] + normal * 0.03f;
                landingMarker.rotation = Quaternion.FromToRotation(Vector3.up, normal);
            }
        }

        private void ThrowGrenade(PlayerController player)
        {
            Vector3 origin = ThrowOrigin;
            Vector3 velocity = ThrowVelocity;
            CancelGrenade();
            Grenades--;
            throwEndTime = Time.time + 0.3f;
            Grenade grenade = Instantiate(grenadePrefab, origin, transform.rotation);
            grenade.Throw(velocity);
            GrenadeThrown?.Invoke(origin, velocity);
            Effects.Play2D(Effects.ClickClip, 0.7f, 0.8f);
            // The arm swings through: the view dips and the weapon stays down for a moment.
            player.AddRecoil(1.2f, 0f);
            if (grenadeView != null) grenadeView.gameObject.SetActive(false);
        }

        private void UpdateGrenadeView(float dt)
        {
            if (grenadeView == null || !grenadeHeld) return;
            float raise = Smooth((Time.time - grenadeHoldStart) / 0.2f);
            // The hand comes up beside the head and draws back as the throw charges.
            Vector3 ready = new Vector3(0.24f, -0.1f + 0.06f * grenadeCharge, 0.4f - 0.12f * grenadeCharge);
            grenadeView.localPosition = Vector3.Lerp(new Vector3(0.24f, -0.45f, 0.3f), ready, raise);
            grenadeView.localRotation = Quaternion.Euler(-20f * grenadeCharge, 0f, 0f);
            if (!grenadeView.gameObject.activeSelf) grenadeView.gameObject.SetActive(true);
        }

        /// <summary>Black screen with a round window, made once, for the telescopic sight.</summary>
        private Texture2D ScopeTexture()
        {
            if (scopeTexture != null) return scopeTexture;
            const int size = 256;
            scopeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            Color32[] pixels = new Color32[size * size];
            float half = size / 2f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float distance = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half)) / half;
                    float alpha = Mathf.Clamp01((distance - 0.9f) / 0.04f);
                    // A faint dark ring just inside the edge, like the shadow of the tube.
                    float shade = Mathf.Clamp01((distance - 0.7f) / 0.2f) * 0.35f;
                    pixels[y * size + x] = new Color(0f, 0f, 0f, Mathf.Max(alpha, shade));
                }
            scopeTexture.SetPixels32(pixels);
            scopeTexture.Apply();
            return scopeTexture;
        }

        private void DrawScope()
        {
            GUI.matrix = Matrix4x4.identity;
            float size = Screen.height;
            float left = (Screen.width - size) / 2f;
            Texture2D white = Texture2D.whiteTexture;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(0, 0, left + 1, size), white);
            GUI.DrawTexture(new Rect(left + size - 1, 0, left + 2, size), white);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(left, 0, size, size), ScopeTexture());
            // Cross-hairs: thin near the centre, thick posts toward the edge.
            float cx = Screen.width / 2f, cy = size / 2f;
            GUI.color = new Color(0f, 0f, 0f, 0.9f);
            GUI.DrawTexture(new Rect(left + size * 0.05f, cy - 1f, size * 0.9f, 2f), white);
            GUI.DrawTexture(new Rect(cx - 1f, size * 0.05f, 2f, size * 0.9f), white);
            float post = size * 0.006f;
            GUI.DrawTexture(new Rect(left + size * 0.05f, cy - post, size * 0.3f, post * 2f), white);
            GUI.DrawTexture(new Rect(left + size * 0.65f, cy - post, size * 0.3f, post * 2f), white);
            GUI.DrawTexture(new Rect(cx - post, size * 0.65f, post * 2f, size * 0.3f), white);
            GUI.color = Color.white;
        }

        private void OnGUI()
        {
            MissionManager missions = MissionManager.Instance;
            if (IsScoped && (missions == null || missions.IsPlaying)) DrawScope();
            if (!grenadeHeld) return;
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float cx = Screen.width / scale / 2f;
            Texture2D white = Texture2D.whiteTexture;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(cx - 122, 598, 244, 14), white);
            GUI.color = Color.Lerp(new Color(1f, 0.85f, 0.3f), new Color(1f, 0.4f, 0.15f), grenadeCharge);
            GUI.DrawTexture(new Rect(cx - 120, 600, 240f * grenadeCharge, 10), white);
            GUI.color = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }

        /// <summary>Fresh loadout. With perks, the bonuses of the player's level are applied (not in multiplayer).</summary>
        public void ResetAll(bool perks = true)
        {
            bool bigMagazines = perks && Progression.Has(Progression.ExtendedMagazines);
            bool steady = perks && Progression.Has(Progression.SteadyGrip);
            bool fast = perks && Progression.Has(Progression.FastHands);
            extraGrenade = perks && Progression.Has(Progression.ExtraGrenade) ? 1 : 0;
            foreach (Weapon weapon in weapons)
            {
                if (weapon.baseMagazine > 0)
                {
                    weapon.magazineSize = bigMagazines && !weapon.launcher ? Mathf.CeilToInt(weapon.baseMagazine * 1.25f) : weapon.baseMagazine;
                    weapon.reloadTime = weapon.baseReload * (fast ? 0.8f : 1f);
                    weapon.recoilPitch = weapon.baseRecoilPitch * (steady ? 0.8f : 1f);
                    weapon.recoilYaw = weapon.baseRecoilYaw * (steady ? 0.8f : 1f);
                }
                weapon.ammo = weapon.magazineSize;
                weapon.reserve = weapon.reserveAmmo;
                weapon.owned = weapon.startOwned || (perks && weapon.unlockLevel > 0 && Progression.Has(weapon.unlockLevel));
                SetScope(weapon, false);
            }
            Grenades = startGrenades + extraGrenade;
            if (BuildController.Instance != null)
            {
                BuildController.Instance.ResetMaterials();
                if (perks && Progression.Has(Progression.Engineer)) BuildController.Instance.AddMaterials(50);
            }
            IsReloading = false;
            CancelGrenade();
            currentIndex = 0;
            bloom = 0f;
            kickBack = kickPitch = kickRoll = 0f;
            if (Current != null) posePosition = Current.hipPosition;
            ShowOnlyCurrentModel();
        }

        public void AddGrenade()
        {
            Grenades = Mathf.Min(MaxGrenades, Grenades + 1);
        }

        /// <summary>Tops up reserve ammunition of every carried weapon. Returns false if nothing needed any.</summary>
        public bool RefillReserve(float fraction)
        {
            bool added = false;
            foreach (Weapon weapon in weapons)
            {
                if (!weapon.owned || weapon.reserve >= weapon.reserveAmmo) continue;
                weapon.reserve = Mathf.Min(weapon.reserveAmmo, weapon.reserve + Mathf.CeilToInt(weapon.reserveAmmo * fraction));
                added = true;
            }
            return added;
        }

        /// <summary>Multiplayer: every weapon is available from the start.</summary>
        public void UnlockAll()
        {
            foreach (Weapon weapon in weapons) weapon.owned = true;
        }

        public bool Owns(int index)
        {
            return index >= 0 && index < weapons.Length && weapons[index].owned;
        }

        /// <summary>First weapon the player has not found yet, or -1.</summary>
        public int NextLockedWeapon()
        {
            for (int i = 0; i < weapons.Length; i++)
                if (!weapons[i].owned) return i;
            return -1;
        }

        /// <summary>Picks up a weapon. Returns true if it is new; a weapon already carried gives ammunition instead.</summary>
        public bool Give(int index)
        {
            if (index < 0 || index >= weapons.Length) return false;
            Weapon weapon = weapons[index];
            if (weapon.owned)
            {
                weapon.reserve = Mathf.Min(weapon.reserveAmmo, weapon.reserve + weapon.magazineSize * 2);
                return false;
            }
            weapon.owned = true;
            weapon.ammo = weapon.magazineSize;
            weapon.reserve = weapon.reserveAmmo;
            IsReloading = false;
            SwitchTo(index);
            return true;
        }

        private void SwitchTo(int index)
        {
            currentIndex = index;
            switchEndTime = Time.time + 0.4f;
            ShowOnlyCurrentModel();
            posePosition = Current.hipPosition + new Vector3(0f, -0.4f, 0f);
            poseRotation = Quaternion.Euler(25f, 0f, 0f);
            Effects.Play2D(Effects.ClickClip, 0.5f);
        }

        /// <summary>True while the player's hands are on something else: the building blueprint or a mounted gun.</summary>
        public static bool HandsBusy => BuildController.Active || Vehicle.LocalOnGun || Chopper.Local != null || (PlayerController.Instance != null && PlayerController.Instance.Underwater);

        /// <summary>Lets other weapons (the jeep's mounted gun) show their shots to other players.</summary>
        public static void RaiseShot(Vector3 from, Vector3 to, bool pistol)
        {
            ShotFired?.Invoke(from, to, pistol);
        }

        private void ShowOnlyCurrentModel()
        {
            for (int i = 0; i < weapons.Length; i++)
                if (weapons[i].model != null) weapons[i].model.gameObject.SetActive(i == currentIndex);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            kickBack = Mathf.Lerp(kickBack, 0f, 14f * dt);
            kickPitch = Mathf.Lerp(kickPitch, 0f, 11f * dt);
            kickRoll = Mathf.Lerp(kickRoll, 0f, 11f * dt);
            bloom = Mathf.Lerp(bloom, 0f, 6f * dt);

            Weapon weapon = Current;
            PlayerController player = PlayerController.Instance;
            GameManager game = GameManager.Instance;
            if (weapon == null || player == null) return;

            bool active = (game == null || !game.IsHalted) && Cursor.lockState == CursorLockMode.Locked;
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            bool switching = Time.time < switchEndTime;

            IsAiming = active && mouse != null && (mouse.rightButton.isPressed || testAim) && !IsReloading && !switching && !player.IsSprinting && !HandsBusy && !grenadeHeld;
            player.IsAiming = IsAiming;
            aimBlend = Mathf.MoveTowards(aimBlend, IsAiming ? 1f : 0f, dt * 7f);
            float aim = Mathf.SmoothStep(0f, 1f, aimBlend);

            // Field of view follows the aim blend, so zooming in and out is smooth.
            float hipFov = player.IsSprinting ? baseFov + 6f : baseFov;
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, Mathf.Lerp(hipFov, weapon.scopeOn ? weapon.scopeFov : weapon.adsFov, aim), 16f * dt);

            // Anything that takes the hands away drops the throw.
            if (grenadeHeld && (!active || IsReloading || switching || HandsBusy || Grenades <= 0)) CancelGrenade();
            UpdateGrenadeView(dt);

            UpdatePose(weapon, player, mouse, active, switching, aim, dt);

            // Spread shown on the HUD: tight while aiming, wider when moving or firing from the hip.
            float spread = Mathf.Lerp(weapon.hipSpread, weapon.adsSpread * (weapon.scopeOn ? 0.4f : 1f), aim);
            if (player.IsMoving) spread *= Mathf.Lerp(1.6f, 1.15f, aim);
            if (player.IsCrouching) spread *= 0.7f;
            CurrentSpread = spread + bloom;

            if (!active || keyboard == null || mouse == null) return;

            // Reload finish.
            if (IsReloading)
            {
                if (Time.time < reloadEndTime) return;
                IsReloading = false;
                int needed = Mathf.Min(weapon.magazineSize - weapon.ammo, weapon.reserve);
                weapon.ammo += needed;
                weapon.reserve -= needed;
            }

            if (switching) return;

            // While building or on a mounted gun, the mouse and number keys are in use.
            if (HandsBusy) return;

            // Fit or remove the scope on weapons that take one.
            if (keyboard.tKey.wasPressedThisFrame && !grenadeHeld)
            {
                GameManager hud = GameManager.Instance;
                if (weapon.scopeModel == null)
                {
                    if (hud != null) hud.Notify(weapon.scoped ? "This rifle's scope is fixed" : "No scope fits the " + weapon.displayName);
                }
                else
                {
                    SetScope(weapon, !weapon.scopeOn);
                    Effects.Play2D(Effects.ClickClip, 0.6f, weapon.scopeOn ? 1.3f : 0.9f);
                    if (hud != null) hud.Notify(weapon.scopeOn ? "SCOPE FITTED" : "SCOPE REMOVED");
                }
            }

            // Switch weapon.
            int wanted = currentIndex;
            if (keyboard.digit1Key.wasPressedThisFrame) wanted = 0;
            if (keyboard.digit2Key.wasPressedThisFrame && weapons.Length > 1) wanted = 1;
            if (keyboard.digit3Key.wasPressedThisFrame && weapons.Length > 2) wanted = 2;
            if (keyboard.digit4Key.wasPressedThisFrame && weapons.Length > 3) wanted = 3;
            if (keyboard.digit5Key.wasPressedThisFrame && weapons.Length > 4) wanted = 4;
            if (!weapons[wanted].owned) wanted = currentIndex;
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f && weapons.Length > 1)
            {
                // Step to the next weapon the player actually carries.
                int step = scroll > 0f ? weapons.Length - 1 : 1;
                for (int i = 1; i < weapons.Length; i++)
                {
                    int candidate = (currentIndex + step * i) % weapons.Length;
                    if (!weapons[candidate].owned) continue;
                    wanted = candidate;
                    break;
                }
            }
            if (wanted != currentIndex)
            {
                SwitchTo(wanted);
                return;
            }

            // Melee: a quick strike with the weapon for anyone within arm's reach.
            if (keyboard.vKey.wasPressedThisFrame && Time.time >= nextMeleeTime && !grenadeHeld && !IsReloading)
            {
                Melee();
                return;
            }

            // Grenade: hold G to aim, release to throw, right mouse button to put it away.
            if (grenadeHeld)
            {
                if (mouse.rightButton.wasPressedThisFrame) CancelGrenade();
                else if (!keyboard.gKey.isPressed && !testHoldGrenade) ThrowGrenade(player);
                else
                {
                    grenadeCharge = Mathf.Clamp01((Time.time - grenadeHoldStart) / Mathf.Max(0.1f, fullChargeTime));
                    UpdateArc();
                }
                return;
            }
            if (Time.time < throwEndTime) return;
            if ((keyboard.gKey.wasPressedThisFrame || testHoldGrenade) && Grenades > 0 && grenadePrefab != null)
            {
                grenadeHeld = true;
                grenadeCharge = 0f;
                grenadeHoldStart = Time.time;
                Effects.Play2D(Effects.ClickClip, 0.6f, 1.4f);
                return;
            }

            // Reload start.
            bool wantsReload = keyboard.rKey.wasPressedThisFrame && weapon.ammo < weapon.magazineSize;
            if ((wantsReload || weapon.ammo == 0) && weapon.reserve > 0)
            {
                IsReloading = true;
                reloadEndTime = Time.time + weapon.reloadTime;
                Effects.Play2D(Effects.ReloadClip, 0.8f);
                return;
            }

            // Fire.
            bool trigger = weapon.automatic ? mouse.leftButton.isPressed : mouse.leftButton.wasPressedThisFrame;
            if (trigger && Time.time >= nextFireTime && !player.IsSprinting)
            {
                if (weapon.ammo > 0) Fire(weapon, player);
                else if (mouse.leftButton.wasPressedThisFrame) Effects.Play2D(Effects.ClickClip, 0.6f);
            }
        }

        private void UpdatePose(Weapon weapon, PlayerController player, Mouse mouse, bool active, bool switching, float aim, float dt)
        {
            if (weapon.model == null) return;

            // Base pose.
            Vector3 target = Vector3.Lerp(weapon.hipPosition, weapon.adsPosition, aim);
            Vector3 euler = Vector3.zero;
            if (player.IsSprinting) { target += new Vector3(-0.07f, -0.08f, -0.04f); euler = new Vector3(14f, -34f, 6f); }
            float reload = IsReloading ? 1f - Mathf.Clamp01((reloadEndTime - Time.time) / Mathf.Max(0.1f, weapon.reloadTime)) : 0f;
            if (IsReloading)
            {
                // Reload: bring the weapon up and roll it so the magazine well faces the player
                // while the left hand swaps the magazine.
                float tilt = Smooth(reload / 0.15f) * Smooth((1f - reload) / 0.15f);
                target += new Vector3(-0.03f, 0.06f, 0f) * tilt;
                euler = new Vector3(-12f, 4f, -24f) * tilt;
            }
            if (switching || HandsBusy || grenadeHeld || Time.time < throwEndTime) target += new Vector3(0f, -0.35f, 0f);
            posePosition = Vector3.Lerp(posePosition, target, 14f * dt);
            poseRotation = Quaternion.Slerp(poseRotation, Quaternion.Euler(euler), 12f * dt);

            // Sway: the gun lags slightly behind the mouse, less so when aiming.
            Vector2 look = active && mouse != null ? Vector2.ClampMagnitude(mouse.delta.ReadValue() * 0.0009f, 0.035f) : Vector2.zero;
            sway = Vector2.Lerp(sway, look, 9f * dt);
            float steadiness = Mathf.Lerp(1f, 0.25f, aim);

            // Bob: figure-of-eight while walking, plus slow breathing when still.
            bobAmount = Mathf.Lerp(bobAmount, player.IsMoving ? (player.IsSprinting ? 1.7f : 1f) : 0f, 8f * dt);
            if (player.IsMoving) bobPhase += dt * (player.IsSprinting ? 13f : 9f);
            float breath = Mathf.Sin(Time.time * 1.7f);
            Vector3 bob = new Vector3(
                Mathf.Cos(bobPhase) * 0.007f * bobAmount,
                -Mathf.Abs(Mathf.Sin(bobPhase)) * 0.008f * bobAmount + breath * 0.0018f,
                0f) * steadiness;

            jab = Mathf.MoveTowards(jab, 0f, dt * 4f);
            float thrust = Mathf.Sin(jab * Mathf.PI);
            Vector3 offset = new Vector3(-sway.x, -sway.y, 0f) * steadiness + bob + new Vector3(0f, kickPitch * 0.0012f, -kickBack)
                + new Vector3(-0.05f, 0.03f, 0.22f) * thrust;
            // Looking through the scope: the rifle itself drops out of view.
            if (UsesScope(weapon) && aimBlend > 0.85f) offset += new Vector3(0f, -0.6f, 0f);
            Quaternion offsetRotation = Quaternion.Euler(
                -kickPitch + sway.y * 90f * steadiness,
                -sway.x * 110f * steadiness,
                kickRoll - sway.x * 140f * steadiness);

            weapon.model.localPosition = posePosition + offset;
            weapon.model.localRotation = poseRotation * offsetRotation;
            UpdateMagazineSwap(weapon, reload);
        }

        private static float Smooth(float value)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(value));
        }

        /// <summary>
        /// Magazine change. Over the reload: the left hand leaves the handguard and takes the magazine,
        /// pulls it down out of the weapon, brings a fresh one back up, seats it, and returns to the handguard.
        /// </summary>
        private void UpdateMagazineSwap(Weapon weapon, float reload)
        {
            float hand = IsReloading ? Smooth(reload / 0.15f) * Smooth((1f - reload) / 0.15f) : 0f;
            float removed = IsReloading ? Smooth((reload - 0.15f) / 0.2f) * Smooth((0.8f - reload) / 0.25f) : 0f;

            if (weapon.magazine != null)
            {
                Vector3 worldOffset = weapon.model.TransformVector(weapon.magazineOutOffset * removed);
                Transform parent = weapon.magazine.parent;
                weapon.magazine.localPosition = weapon.magazineRestPosition + (parent != null ? parent.InverseTransformVector(worldOffset) : worldOffset);
                if (weapon.hideMagazineAtRest && weapon.magazineRenderer != null)
                    weapon.magazineRenderer.enabled = IsReloading && reload > 0.45f && reload < 0.82f;
            }

            if (weapon.leftGrip == null) return;
            Vector3 centre = weapon.magazine != null ? weapon.magazine.TransformPoint(weapon.magazineCentreLocal) : weapon.model.position;
            Vector3 holdPosition = weapon.model.InverseTransformPoint(centre) + weapon.magazineHandOffset;
            // Palm against the magazine, fingers pointing forward and slightly up.
            Quaternion holdRotation = Quaternion.LookRotation(new Vector3(0.1f, 0.35f, 1f).normalized, new Vector3(-1f, 0f, 0.1f).normalized);
            weapon.leftGrip.localPosition = Vector3.Lerp(weapon.leftGripRestPosition, holdPosition, hand);
            weapon.leftGrip.localRotation = Quaternion.Slerp(weapon.leftGripRestRotation, holdRotation, hand);
        }

        /// <summary>
        /// Traces one bullet and applies its damage to whatever it hits: soldiers, other players,
        /// the gunship, vehicles and built pieces. Returns where the bullet stopped.
        /// </summary>
        public static Vector3 ResolveShot(Vector3 origin, Vector3 direction, float range, float damage, float headshotMultiplier)
        {
            if (!Physics.Raycast(origin, direction, out RaycastHit hit, range, ~0, QueryTriggerInteraction.Ignore))
                return origin + direction * range;

            GameManager game = GameManager.Instance;
            Enemy enemy = hit.collider.GetComponentInParent<Enemy>();
            NetPlayer netTarget = hit.collider.GetComponentInParent<NetPlayer>();
            if (netTarget != null)
            {
                // Another player: the host decides the damage; show a hit marker straight away.
                bool headshot = hit.collider.GetComponent<HeadHitbox>() != null;
                if (NetPlayer.ReportLocalHit(netTarget, damage * (headshot ? headshotMultiplier : 1f), headshot, direction))
                {
                    if (game != null) game.RegisterHit(headshot, false);
                    Effects.Impact(hit.point, hit.normal, true);
                }
                return hit.point;
            }
            if (enemy != null && !enemy.IsDead)
            {
                bool headshot = hit.collider.GetComponent<HeadHitbox>() != null;
                bool killed = enemy.TakeDamage(damage * (headshot ? headshotMultiplier : 1f), direction, headshot);
                if (game != null) game.RegisterHit(headshot, killed);
                Effects.Impact(hit.point, hit.normal, true);
                return hit.point;
            }

            Helicopter gunship = hit.collider.GetComponentInParent<Helicopter>();
            Vehicle vehicle = hit.collider.GetComponentInParent<Vehicle>();
            BuildPiece piece = hit.collider.GetComponentInParent<BuildPiece>();
            Drone drone = hit.collider.GetComponentInParent<Drone>();
            if (drone != null)
            {
                bool killed = drone.TakeDamage(damage, hit.point);
                if (game != null) game.RegisterHit(false, killed);
            }
            else if (gunship != null)
            {
                bool killed = gunship.TakeDamage(damage, hit.point);
                if (game != null) game.RegisterHit(false, killed);
            }
            else if (vehicle != null)
            {
                // The player's own jeep is not hurt by shots fired from inside it.
                if (vehicle != Vehicle.Local) Vehicle.Damage(vehicle, damage * 0.5f);
            }
            else if (piece != null) BuildController.Damage(piece, damage, hit.point);
            Effects.Impact(hit.point, hit.normal, false);
            return hit.point;
        }

        private void Melee()
        {
            nextMeleeTime = Time.time + 0.55f;
            nextFireTime = Mathf.Max(nextFireTime, Time.time + 0.3f);
            jab = 1f;
            Effects.Play2D(Effects.ClickClip, 0.6f, 0.5f);
            if (!Physics.SphereCast(transform.position - transform.forward * 0.2f, 0.3f, transform.forward, out RaycastHit hit, 2.3f, ~(1 << 2), QueryTriggerInteraction.Ignore)) return;

            GameManager game = GameManager.Instance;
            Enemy enemy = hit.collider.GetComponentInParent<Enemy>();
            NetPlayer other = hit.collider.GetComponentInParent<NetPlayer>();
            BuildPiece piece = hit.collider.GetComponentInParent<BuildPiece>();
            if (enemy != null && !enemy.IsDead)
            {
                bool killed = enemy.TakeDamage(140f, transform.forward, false);
                if (game != null) game.RegisterHit(false, killed);
                Effects.Impact(hit.point, hit.normal, true);
            }
            else if (other != null)
            {
                if (NetPlayer.ReportLocalHit(other, 70f, false, transform.forward) && game != null) game.RegisterHit(false, false);
                Effects.Impact(hit.point, hit.normal, true);
            }
            else
            {
                if (piece != null) BuildController.Damage(piece, 50f, hit.point);
                Effects.Impact(hit.point, hit.normal, false);
            }
            Effects.BodyFall(hit.point);
        }

        private void FireRocket(Weapon weapon, PlayerController player)
        {
            nextFireTime = Time.time + 1f / weapon.fireRate;
            weapon.ammo--;
            Vector3 from = weapon.muzzle != null ? weapon.muzzle.position : transform.position + transform.forward * 0.8f;
            // Aim the rocket at whatever is under the crosshair.
            Vector3 aim = transform.position + transform.forward * 120f;
            if (Physics.Raycast(transform.position, transform.forward, out RaycastHit hit, 200f, ~(1 << 2), QueryTriggerInteraction.Ignore) && hit.distance > 3f)
                aim = hit.point;
            Vector3 direction = (aim - from).normalized;
            Rocket.Launch(from, direction, false);
            Enemy.Noise(from, 50f);
            RocketFired?.Invoke(from, direction);
            Effects.MuzzleFlash(from, direction, weapon.muzzle, 0.5f);
            Effects.Play2D(Effects.RocketLaunchClip, Effects.HasRocketLaunch ? 0.9f : 0.45f, Effects.RocketLaunchPitch);
            player.AddRecoil(3.5f, UnityEngine.Random.Range(-1f, 1f));
            kickBack = 0.09f;
            kickPitch = 7f;
        }

        private void Fire(Weapon weapon, PlayerController player)
        {
            if (weapon.launcher) { FireRocket(weapon, player); return; }
            nextFireTime = Time.time + 1f / weapon.fireRate;
            weapon.ammo--;

            Vector2 offset = UnityEngine.Random.insideUnitCircle * CurrentSpread;
            Vector3 direction = transform.rotation * Quaternion.Euler(-offset.y, offset.x, 0f) * Vector3.forward;
            Vector3 origin = transform.position;

            Vector3 end = ResolveShot(origin, direction, weapon.range, weapon.damage, weapon.headshotMultiplier);
            // The shot is heard by every soldier near enough; a pistol carries less far than a rifle.
            Enemy.Noise(origin, weapon.pistolSound ? 40f : 60f);

            Vector3 muzzlePosition = weapon.muzzle != null ? weapon.muzzle.position : origin + transform.forward * 0.6f;
            Effects.MuzzleFlash(muzzlePosition, transform.forward, weapon.muzzle, weapon.muzzleFlashSize * (IsAiming ? 0.7f : 1f));
            Effects.Tracer(muzzlePosition, end, new Color(1f, 0.9f, 0.55f, 0.9f));
            ShotFired?.Invoke(muzzlePosition, end, weapon.pistolSound);
            if (weapon.model != null)
                Effects.ShellCasing(weapon.model.TransformPoint(weapon.ejectPosition),
                    transform.right * UnityEngine.Random.Range(1.6f, 2.4f) + transform.up * UnityEngine.Random.Range(1f, 1.8f) + transform.forward * UnityEngine.Random.Range(-0.4f, 0.3f),
                    transform.rotation);

            AudioClip shot = weapon.pistolSound ? Effects.PistolShotClip : weapon.akSound ? Effects.AkShotClip
                : weapon.heavySound ? Effects.HeavyShotClip : Effects.ShotClip;
            Effects.Play2D(shot, weapon.akSound || weapon.heavySound ? 0.8f : 0.7f,
                weapon.shotPitch * UnityEngine.Random.Range(0.97f, 1.03f));

            // Recoil: the view climbs, the gun kicks back and rotates up, and hip fire blooms wider.
            float aimFactor = IsAiming ? 0.6f : 1f;
            float crouchFactor = player.IsCrouching ? 0.75f : 1f;
            player.AddRecoil(weapon.recoilPitch * aimFactor * crouchFactor,
                UnityEngine.Random.Range(-weapon.recoilYaw, weapon.recoilYaw) * aimFactor * crouchFactor);
            kickBack = Mathf.Min(kickBack + (IsAiming ? 0.022f : 0.05f), 0.09f);
            kickPitch = Mathf.Min(kickPitch + weapon.recoilPitch * (IsAiming ? 1.4f : 3.2f), 9f);
            kickRoll = UnityEngine.Random.Range(-1f, 1f) * weapon.recoilYaw * (IsAiming ? 1.5f : 4f);
            bloom = Mathf.Min(bloom + (IsAiming ? 0.1f : 0.5f), 3f);
        }
    }
}
