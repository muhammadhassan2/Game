using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>Player health, kill tracking and the in-mission combat HUD.</summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        public float maxHealth = 100f;
        public float regenDelay = 5f;
        public float regenPerSecond = 30f;

        public float Health { get; private set; }
        public int Score { get; private set; }
        public int Kills { get; private set; }
        public int HeadshotKills { get; private set; }
        public bool IsGameOver { get; private set; }
        /// <summary>In a multiplayer match the host owns health, so local regeneration and damage are switched off.</summary>
        public bool NetworkMode { get; set; }

        /// <summary>True whenever gameplay should not run: the player is dead, or a menu, briefing or pause screen is up.</summary>
        public bool IsHalted => IsGameOver || (MissionManager.Instance != null && !MissionManager.Instance.IsPlaying);

        private float lastDamageTime = -100f;
        private float damageFlash;
        private float damageAngle;
        private float damageIndicatorUntil;
        private float hitMarkerUntil;
        private bool hitMarkerKill;
        private string banner = "";
        private float bannerUntil;
        private string notice = "";
        private float noticeUntil;
        private string prompt = "";
        private int promptFrame = -10;
        private GUIStyle smallStyle, bigStyle, ammoStyle, rightSmallStyle, promptStyle;
        private Texture2D white;

        private void Awake()
        {
            Instance = this;
            Health = maxHealth;
            // Keep the game running when its window loses focus.
            Application.runInBackground = true;
            // Without a display (dedicated or test instances) nothing limits the frame rate, so cap it.
            if (Application.isBatchMode) Application.targetFrameRate = 60;
        }

        private void Update()
        {
            damageFlash = Mathf.Max(0f, damageFlash - Time.deltaTime);
            if (IsHalted) return;

            if (!NetworkMode && Health < maxHealth && Time.time - lastDamageTime > regenDelay)
                Health = Mathf.Min(maxHealth, Health + regenPerSecond * Time.deltaTime);

            // Clicking back into the game re-locks the mouse.
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
                LockCursor(true);
        }

        /// <summary>Fresh start. With perks, the health bonuses of the player's level apply (not in multiplayer).</summary>
        public void ResetForMission(bool perks = true)
        {
            maxHealth = 100f
                + (perks && Progression.Has(Progression.ToughnessOne) ? 25f : 0f)
                + (perks && Progression.Has(Progression.ToughnessTwo) ? 25f : 0f);
            Health = maxHealth;
            Score = 0;
            Kills = 0;
            HeadshotKills = 0;
            IsGameOver = false;
            lastDamageTime = -100f;
            damageFlash = 0f;
            damageIndicatorUntil = 0f;
            bannerUntil = 0f;
            noticeUntil = 0f;
        }

        /// <summary>Small line above the weapon panel, for pickups.</summary>
        public void Notify(string text)
        {
            notice = text;
            noticeUntil = Time.time + 2.2f;
        }

        /// <summary>"Press F to ..." line. Whoever wants it shown calls this every frame.</summary>
        public void SetPrompt(string text)
        {
            prompt = text;
            promptFrame = Time.frameCount;
        }

        /// <summary>Restores health from a medkit. Returns false if the player is already at full health.</summary>
        public bool Heal(float amount)
        {
            if (NetworkMode || IsGameOver || Health >= maxHealth - 0.5f) return false;
            Health = Mathf.Min(maxHealth, Health + amount);
            return true;
        }

        public void AddKill(int score, bool headshot)
        {
            if (IsGameOver) return;
            Kills++;
            if (headshot) HeadshotKills++;
            Score += score;
            // Every kill pays for two more building pieces.
            if (BuildController.Instance != null) BuildController.Instance.AddMaterials(20);
            if (!NetworkMode)
            {
                Progression.Add(score / 5);
                if (Killstreaks.Instance != null) Killstreaks.Instance.OnKill();
            }
        }

        public void RegisterHit(bool headshot, bool killed)
        {
            hitMarkerUntil = Time.time + (killed ? 0.3f : 0.12f);
            hitMarkerKill = killed || headshot;
            Effects.Play2D(killed ? Effects.KillClip : Effects.HitClip, 0.5f);
        }

        public void ShowBanner(string text)
        {
            banner = text;
            bannerUntil = Time.time + 2.5f;
        }

        public void DamagePlayer(float amount, Vector3 sourcePosition)
        {
            if (IsHalted || NetworkMode) return;
            // The jeep's bodywork takes most of what is fired at its crew.
            if (Vehicle.Local != null)
            {
                Vehicle.Damage(Vehicle.Local, amount);
                amount *= 0.45f;
            }
            Health = Mathf.Max(0f, Health - amount);
            lastDamageTime = Time.time;
            damageFlash = 0.3f;
            Effects.Play2D(Effects.HurtClip, 0.5f);

            PlayerController player = PlayerController.Instance;
            if (player != null)
            {
                Vector3 toSource = sourcePosition - player.transform.position;
                toSource.y = 0f;
                damageAngle = Vector3.SignedAngle(player.transform.forward, toSource, Vector3.up);
                damageIndicatorUntil = Time.time + 1.2f;
            }

            if (Health <= 0f) IsGameOver = true;
        }

        /// <summary>Multiplayer: health value sent by the host.</summary>
        public void SetNetworkHealth(float value)
        {
            if (value < Health)
            {
                damageFlash = 0.3f;
                lastDamageTime = Time.time;
                Effects.Play2D(Effects.HurtClip, 0.5f);
            }
            Health = Mathf.Clamp(value, 0f, maxHealth);
        }

        /// <summary>Multiplayer: the host says this player died or respawned.</summary>
        public void SetDead(bool dead)
        {
            IsGameOver = dead;
            if (!dead) damageFlash = 0f;
        }

        /// <summary>Points the damage indicator toward whoever shot the player.</summary>
        public void ShowDamageFrom(Vector3 sourcePosition)
        {
            PlayerController player = PlayerController.Instance;
            if (player == null) return;
            Vector3 toSource = sourcePosition - player.transform.position;
            toSource.y = 0f;
            damageAngle = Vector3.SignedAngle(player.transform.forward, toSource, Vector3.up);
            damageIndicatorUntil = Time.time + 1.2f;
        }

        public static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        /// <summary>
        /// Whether the enemy knows the player is there: a word above the health bar, and, while a soldier is
        /// working out what he is looking at, a bar that fills on the side of the screen he is on.
        /// </summary>
        private void DrawStealth(float cx, float h, Vector2 pixelCentre, Matrix4x4 baseMatrix)
        {
            if (Enemy.All.Count == 0) return;
            Enemy.Summary(out int fighting, out int searching, out Enemy watcher);
            string word = fighting > 0 ? "COMBAT" : searching > 0 ? "THEY ARE SEARCHING" : "UNDETECTED";
            Color colour = fighting > 0 ? new Color(1f, 0.3f, 0.25f) : searching > 0 ? new Color(1f, 0.82f, 0.3f) : new Color(0.75f, 0.85f, 0.75f, 0.8f);
            GUI.color = new Color(0f, 0f, 0f, 0.35f);
            GUI.DrawTexture(new Rect(20, h - 162, 320, 36), white);
            GUI.color = colour;
            GUI.Label(new Rect(30, h - 162, 300, 34), word, smallStyle);

            PlayerController player = PlayerController.Instance;
            if (watcher == null || player == null) return;
            Vector3 toWatcher = watcher.transform.position - player.transform.position;
            toWatcher.y = 0f;
            float angle = Vector3.SignedAngle(player.transform.forward, toWatcher, Vector3.up);
            GUIUtility.RotateAroundPivot(angle, pixelCentre);
            float cy = h / 2f;
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(new Rect(cx - 62, cy - 212, 124, 14), white);
            GUI.color = Color.Lerp(new Color(1f, 1f, 1f, 0.9f), new Color(1f, 0.75f, 0.2f, 0.95f), watcher.Awareness);
            GUI.DrawTexture(new Rect(cx - 60, cy - 210, 120f * Mathf.Clamp01(watcher.Awareness), 10), white);
            GUI.matrix = baseMatrix;
        }

        private void OnGUI()
        {
            MissionManager missions = MissionManager.Instance;
            if (missions != null && !missions.IsPlaying) return;

            if (white == null) white = Texture2D.whiteTexture;
            if (smallStyle == null)
            {
                Font font = missions != null ? missions.bodyFont : null;
                smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, font = font };
                smallStyle.normal.textColor = Color.white;
                rightSmallStyle = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleRight };
                promptStyle = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 26 };
                ammoStyle = new GUIStyle(smallStyle) { fontSize = 52, alignment = TextAnchor.MiddleRight };
                bigStyle = new GUIStyle(smallStyle) { fontSize = 58, alignment = TextAnchor.MiddleCenter, font = missions != null ? missions.titleFont : null };
            }

            // Lay the HUD out on a virtual 1080-pixel-high screen so it looks the same at any window size.
            float scale = Screen.height / 1080f;
            Matrix4x4 baseMatrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            GUI.matrix = baseMatrix;
            float w = Screen.width / scale;
            const float h = 1080f;
            float cx = w / 2f, cy = h / 2f;
            Vector2 pixelCentre = new Vector2(cx * scale, cy * scale);

            // Blood-red screen edge that grows as health drops, plus a flash on each hit.
            float hurt = Mathf.Clamp01(1f - Health / maxHealth) * 0.45f + damageFlash * 0.6f;
            if (hurt > 0.01f)
            {
                GUI.color = new Color(0.7f, 0f, 0f, hurt);
                float edge = h * 0.16f;
                GUI.DrawTexture(new Rect(0, 0, w, edge), white);
                GUI.DrawTexture(new Rect(0, h - edge, w, edge), white);
                GUI.DrawTexture(new Rect(0, edge, edge, h - 2 * edge), white);
                GUI.DrawTexture(new Rect(w - edge, edge, edge, h - 2 * edge), white);
            }

            // Direction the damage came from.
            if (Time.time < damageIndicatorUntil && !IsGameOver)
            {
                GUIUtility.RotateAroundPivot(damageAngle, pixelCentre);
                GUI.color = new Color(1f, 0.1f, 0.1f, 0.75f);
                GUI.DrawTexture(new Rect(cx - 70, cy - 260, 140, 12), white);
                GUI.matrix = baseMatrix;
            }

            // Bottom right: weapon.
            GUI.color = Color.white;
            WeaponController weapons = WeaponController.Instance;
            if (weapons != null && weapons.Current != null)
            {
                WeaponController.Weapon weapon = weapons.Current;
                string ammo = weapons.IsReloading ? "RELOADING" : weapon.ammo + " / " + weapon.reserve;
                GUI.color = new Color(0f, 0f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(w - 420, h - 170, 400, 150), white);
                GUI.color = weapon.ammo <= weapon.magazineSize / 5 && !weapons.IsReloading ? new Color(1f, 0.35f, 0.3f) : Color.white;
                GUI.Label(new Rect(w - 420, h - 128, 380, 60), ammo, ammoStyle);
                GUI.color = new Color(1f, 0.72f, 0.25f);
                GUI.Label(new Rect(w - 420, h - 166, 380, 34), weapon.displayName.ToUpper(), rightSmallStyle);
                GUI.color = Color.white;
                GUI.Label(new Rect(w - 420, h - 62, 380, 34), "GRENADES  " + weapons.Grenades, rightSmallStyle);
            }

            // Bottom left: health.
            GUI.color = new Color(0f, 0f, 0f, 0.35f);
            GUI.DrawTexture(new Rect(20, h - 70, 320, 50), white);
            GUI.color = Color.Lerp(new Color(0.9f, 0.2f, 0.15f), new Color(0.85f, 0.9f, 0.85f), Health / maxHealth);
            GUI.DrawTexture(new Rect(30, h - 38, 300f * Health / maxHealth, 8), white);
            GUI.color = Color.white;
            GUI.Label(new Rect(30, h - 70, 300, 32), "HEALTH  " + Mathf.CeilToInt(Health), smallStyle);

            // Level and experience (not shown in multiplayer, where levels do not apply).
            if (!NetworkMode)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(20, 140, 300, 40), white);
                GUI.color = new Color(1f, 1f, 1f, 0.2f);
                GUI.DrawTexture(new Rect(30, 170, 280, 4), white);
                GUI.color = new Color(1f, 0.72f, 0.25f);
                GUI.DrawTexture(new Rect(30, 170, 280f * Progression.LevelProgress, 4), white);
                GUI.color = Color.white;
                GUI.Label(new Rect(30, 140, 280, 30), "LEVEL  " + Progression.Level + (Progression.Level >= Progression.MaxLevel ? "   MAX" : ""), smallStyle);
            }

            if (!IsGameOver && !NetworkMode) DrawStealth(cx, h, pixelCentre, baseMatrix);

            if (!IsGameOver)
            {
                // Crosshair that widens with spread; a dot while aiming down sights.
                if (weapons == null || !weapons.IsAiming)
                {
                    float gap = 8f + (weapons != null ? weapons.CurrentSpread * 8f : 10f);
                    GUI.color = new Color(1f, 1f, 1f, 0.9f);
                    GUI.DrawTexture(new Rect(cx - gap - 14, cy - 1.5f, 14, 3), white);
                    GUI.DrawTexture(new Rect(cx + gap, cy - 1.5f, 14, 3), white);
                    GUI.DrawTexture(new Rect(cx - 1.5f, cy - gap - 14, 3, 14), white);
                    GUI.DrawTexture(new Rect(cx - 1.5f, cy + gap, 3, 14), white);
                }
                else if (!weapons.IsScoped)
                {
                    GUI.color = new Color(1f, 0.2f, 0.15f, 0.95f);
                    GUI.DrawTexture(new Rect(cx - 2.5f, cy - 2.5f, 5, 5), white);
                }

                // Hit marker.
                if (Time.time < hitMarkerUntil)
                {
                    GUI.color = hitMarkerKill ? new Color(1f, 0.25f, 0.2f) : Color.white;
                    GUIUtility.RotateAroundPivot(45f, pixelCentre);
                    GUI.DrawTexture(new Rect(cx - 26, cy - 1.5f, 16, 3), white);
                    GUI.DrawTexture(new Rect(cx + 10, cy - 1.5f, 16, 3), white);
                    GUI.DrawTexture(new Rect(cx - 1.5f, cy - 26, 3, 16), white);
                    GUI.DrawTexture(new Rect(cx - 1.5f, cy + 10, 3, 16), white);
                    GUI.matrix = baseMatrix;
                }

                GUI.color = Color.white;
                if (Time.time < bannerUntil)
                    GUI.Label(new Rect(0, h * 0.22f, w, 80), banner, bigStyle);

                if (Time.time < noticeUntil)
                {
                    GUI.color = new Color(1f, 0.82f, 0.4f, Mathf.Clamp01((noticeUntil - Time.time) * 2f));
                    GUI.Label(new Rect(w - 620, h - 214, 580, 34), notice, rightSmallStyle);
                }

                if (Time.frameCount - promptFrame <= 1 && !string.IsNullOrEmpty(prompt))
                {
                    GUI.color = new Color(0f, 0f, 0f, 0.55f);
                    GUI.DrawTexture(new Rect(cx - 250, h * 0.6f, 500, 46), white);
                    GUI.color = Color.white;
                    GUI.Label(new Rect(cx - 250, h * 0.6f, 500, 46), prompt, promptStyle);
                }
            }

            GUI.color = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }
    }
}
