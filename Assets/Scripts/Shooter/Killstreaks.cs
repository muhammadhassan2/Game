using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// Rewards for kills in a row without dying: a supply drop, an airstrike and a friendly soldier.
    /// Earned rewards are kept until used with H. Campaign and survival only.
    /// </summary>
    public class Killstreaks : MonoBehaviour
    {
        public enum Reward { SupplyDrop, Airstrike, Reinforcement }

        public static Killstreaks Instance { get; private set; }

        public Material markerMaterial;
        /// <summary>The cargo aircraft that brings supply drops and flies over as airstrikes go in.</summary>
        public CargoPlane planePrefab;

        private static readonly int[] thresholds = { 5, 8, 12 };
        private static readonly string[] labels = { "SUPPLY DROP", "AIRSTRIKE", "REINFORCEMENT" };

        private int streak;
        private readonly List<Reward> ready = new List<Reward>();
        private GUIStyle style, rightStyle;

        // Airstrike in progress.
        private bool strikeActive;
        private Vector3 strikeStart, strikeStep;
        private int strikeBlasts;
        private float nextBlastTime;
        private Transform strikeMarker;

        private void Awake()
        {
            Instance = this;
        }

        public void ResetStreak()
        {
            streak = 0;
            ready.Clear();
            strikeActive = false;
            if (strikeMarker != null) strikeMarker.gameObject.SetActive(false);
            foreach (Ally ally in FindObjectsByType<Ally>()) Destroy(ally.gameObject);
            foreach (CargoPlane plane in FindObjectsByType<CargoPlane>()) Destroy(plane.gameObject);
            foreach (SupplyDrop drop in FindObjectsByType<SupplyDrop>()) Destroy(drop.gameObject);
        }

        /// <summary>
        /// Delivers a supply crate to a point: by parachute from the cargo aircraft if there is one,
        /// otherwise straight onto the ground. Returns false only if there is no way to deliver it.
        /// </summary>
        public bool DropSupplies(Vector3 point)
        {
            point.y = MissionManager.GroundHeight(point.x, point.z);
            if (planePrefab != null && planePrefab.containerPrefab != null)
            {
                float heading = Random.Range(0f, Mathf.PI * 2f);
                CargoPlane.Flyover(planePrefab, point, new Vector3(Mathf.Cos(heading), 0f, Mathf.Sin(heading)), 48f, true, 3.5f);
                return true;
            }
            LootManager loot = LootManager.Instance;
            return loot != null && loot.SpawnCrate(point, 4f) != null;
        }

        public void OnKill()
        {
            GameManager game = GameManager.Instance;
            if (game == null || game.NetworkMode) return;
            streak++;
            for (int i = 0; i < thresholds.Length; i++)
            {
                if (streak != thresholds[i]) continue;
                ready.Add((Reward)i);
                game.ShowBanner(streak + " KILL STREAK   -   " + labels[i] + " READY  [H]");
                Effects.Play2D(Effects.KillClip, 0.7f, 0.8f);
            }
            // After the last reward the count starts again, so long runs keep paying out.
            if (streak >= thresholds[thresholds.Length - 1]) streak = 0;
        }

        private void Update()
        {
            GameManager game = GameManager.Instance;
            if (game == null) return;
            if (game.IsGameOver && !game.NetworkMode) { streak = 0; }
            if (game.IsHalted) return;

            UpdateStrike(game);

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || ready.Count == 0 || !keyboard.hKey.wasPressedThisFrame) return;
            Reward reward = ready[ready.Count - 1];
            if (Use(reward, game)) ready.RemoveAt(ready.Count - 1);
        }

        private bool Use(Reward reward, GameManager game)
        {
            PlayerController player = PlayerController.Instance;
            if (player == null) return false;
            switch (reward)
            {
                case Reward.SupplyDrop:
                {
                    Vector3 ahead = player.transform.position + player.transform.forward * 8f;
                    if (!DropSupplies(ahead)) { game.Notify("No room for a supply drop here"); return false; }
                    game.ShowBanner(planePrefab != null ? "SUPPLY DROP INBOUND  -  watch the sky" : "SUPPLY DROP delivered");
                    Effects.Play2D(Effects.ClickClip, 0.8f, 0.6f);
                    return true;
                }
                case Reward.Airstrike:
                {
                    if (strikeActive) return false;
                    Transform view = player.cameraPivot != null ? player.cameraPivot : player.transform;
                    Vector3 point = view.position + view.forward * 30f;
                    if (Physics.Raycast(view.position, view.forward, out RaycastHit hit, 90f, ~(1 << 2), QueryTriggerInteraction.Ignore)) point = hit.point;
                    // Never call it down on your own head.
                    Vector3 away = point - player.transform.position;
                    away.y = 0f;
                    if (away.magnitude < 14f) point = player.transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : player.transform.forward) * 14f;

                    Vector3 along = new Vector3(view.forward.x, 0f, view.forward.z).normalized;
                    const int blasts = 6;
                    const float spacing = 5.5f;
                    strikeStep = along * spacing;
                    strikeStart = point - strikeStep * (blasts - 1) * 0.5f;
                    strikeBlasts = blasts;
                    nextBlastTime = Time.time + 2.2f;
                    strikeActive = true;
                    ShowMarker(point, along, blasts * spacing);
                    // The aircraft passes over the line just as the bombs land.
                    CargoPlane.Flyover(planePrefab, point, along, 60f, false, 2.2f);
                    game.ShowBanner("AIRSTRIKE INBOUND");
                    Effects.Play2D(Effects.ClickClip, 0.8f, 0.5f);
                    return true;
                }
                case Reward.Reinforcement:
                {
                    EnemySpawner spawner = EnemySpawner.Instance;
                    Enemy soldier = spawner != null ? spawner.SpawnPlain(player.transform.position - player.transform.forward * 3f, 4f) : null;
                    if (soldier == null) { game.Notify("No room for a reinforcement here"); return false; }
                    Ally.Convert(soldier);
                    game.ShowBanner("REINFORCEMENT HAS ARRIVED");
                    return true;
                }
            }
            return false;
        }

        private void ShowMarker(Vector3 centre, Vector3 along, float length)
        {
            if (strikeMarker == null)
            {
                GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(strip.GetComponent<Collider>());
                strip.name = "Airstrike Marker";
                Renderer stripRenderer = strip.GetComponent<Renderer>();
                if (markerMaterial != null) stripRenderer.sharedMaterial = markerMaterial;
                stripRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                strikeMarker = strip.transform;
            }
            centre.y = MissionManager.GroundHeight(centre.x, centre.z) + 6f;
            strikeMarker.position = centre;
            strikeMarker.rotation = Quaternion.LookRotation(along);
            strikeMarker.localScale = new Vector3(3f, 12f, length);
            strikeMarker.gameObject.SetActive(true);
        }

        private void UpdateStrike(GameManager game)
        {
            if (!strikeActive || Time.time < nextBlastTime) return;
            nextBlastTime = Time.time + 0.22f;
            Vector3 point = strikeStart;
            point += new Vector3(Random.Range(-1.5f, 1.5f), 0f, Random.Range(-1.5f, 1.5f));
            point.y = MissionManager.GroundHeight(point.x, point.z) + 0.6f;
            Effects.Explosion(point, 9f);
            Grenade.Shake(point, 9f);
            Grenade.Blast(point, 9f, 450f, 60f);
            strikeStart += strikeStep;
            strikeBlasts--;
            if (strikeBlasts > 0) return;
            strikeActive = false;
            if (strikeMarker != null) strikeMarker.gameObject.SetActive(false);
        }

        private void OnGUI()
        {
            MissionManager missions = MissionManager.Instance;
            GameManager game = GameManager.Instance;
            if (missions == null || game == null || missions.CurrentView != MissionManager.View.Playing || game.IsGameOver) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = 22, font = missions.bodyFont };
                style.normal.textColor = Color.white;
                rightStyle = new GUIStyle(style) { alignment = TextAnchor.MiddleRight };
            }
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;

            // Next reward and how close it is.
            int next = -1;
            for (int i = 0; i < thresholds.Length; i++)
                if (streak < thresholds[i]) { next = i; break; }
            float y = 250f;
            if (next >= 0 && streak > 0)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.7f);
                GUI.Label(new Rect(w - 520, y, 500, 28), "STREAK  " + streak + " / " + thresholds[next] + "   " + labels[next], rightStyle);
                y += 30f;
            }
            for (int i = ready.Count - 1; i >= 0; i--)
            {
                bool first = i == ready.Count - 1;
                GUI.color = first ? new Color(1f, 0.75f, 0.25f) : new Color(1f, 1f, 1f, 0.6f);
                GUI.Label(new Rect(w - 520, y, 500, 28), (first ? "[H]  " : "") + labels[(int)ready[i]] + "  READY", rightStyle);
                y += 30f;
            }
            GUI.color = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }
    }
}
