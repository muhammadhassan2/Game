using Unity.Netcode;
using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Shared state of a multiplayer room: whether a match is running, the team scores and the clock.
    /// Spawned by the host; everyone reads it.
    /// </summary>
    public class NetMatch : NetworkBehaviour
    {
        public static NetMatch Instance { get; private set; }

        public const int ScoreLimit = 30;
        public const float MatchSeconds = 480f;
        private const float ResultsSeconds = 12f;

        public enum Phase { Lobby, Playing, Ended }

        private readonly NetworkVariable<int> phase = new NetworkVariable<int>(0);
        private readonly NetworkVariable<int> scoreAlpha = new NetworkVariable<int>(0);
        private readonly NetworkVariable<int> scoreBravo = new NetworkVariable<int>(0);
        private readonly NetworkVariable<float> timeLeft = new NetworkVariable<float>(MatchSeconds);
        private readonly NetworkVariable<int> mapIndex = new NetworkVariable<int>(0);

        public Phase CurrentPhase => (Phase)phase.Value;
        public bool IsPlaying => CurrentPhase == Phase.Playing;
        public int ScoreAlpha => scoreAlpha.Value;
        public int ScoreBravo => scoreBravo.Value;
        public float TimeLeft => timeLeft.Value;
        /// <summary>Which map the room plays on. The host chooses it in the lobby.</summary>
        public int Map => mapIndex.Value;

        private float resultsUntil;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            phase.OnValueChanged += (previous, current) =>
            {
                if (MultiplayerManager.Instance != null) MultiplayerManager.Instance.OnPhaseChanged((Phase)current);
            };
            mapIndex.OnValueChanged += (previous, current) => ApplyMap();
            ApplyMap();
        }

        /// <summary>Shows the room's map on this machine.</summary>
        public void ApplyMap()
        {
            if (MapManager.Instance == null || MapManager.Instance.Current == mapIndex.Value) return;
            if (EnemySpawner.Instance != null) EnemySpawner.Instance.ClearEnemies();
            BuildController.ClearAll();
            LootManager.ClearAll();
            MapManager.Instance.Select(mapIndex.Value);
        }

        /// <summary>Host only, in the lobby: moves the room to the next map.</summary>
        public void ServerCycleMap()
        {
            if (!IsServer || CurrentPhase != Phase.Lobby || MapManager.Instance == null) return;
            mapIndex.Value = (mapIndex.Value + 1) % MapManager.Instance.ArenaCount;
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Where a player of a team appears. Alpha starts in the west, Bravo in the east.</summary>
        public static void SpawnPoint(int team, int slot, out Vector3 position, out float yaw)
        {
            float side = team == 0 ? -1f : 1f;
            float[] offsets = { 0f, 6f, -6f, 12f, -12f, 3f };
            float z = offsets[Mathf.Abs(slot) % offsets.Length];
            float x = side * 36f;
            position = new Vector3(x, MissionManager.GroundHeight(x, z) + 0.15f, z);
            yaw = team == 0 ? 90f : -90f;
        }

        /// <summary>Host only: starts a new match with everyone at their team spawn.</summary>
        public void ServerStartMatch()
        {
            if (!IsServer) return;
            scoreAlpha.Value = 0;
            scoreBravo.Value = 0;
            timeLeft.Value = MatchSeconds;
            int[] slots = new int[2];
            foreach (NetPlayer player in NetPlayer.All)
                player.ServerResetForMatch(slots[Mathf.Clamp(player.Team, 0, 1)]++);
            phase.Value = (int)Phase.Playing;
        }

        public void ServerAddScore(int team)
        {
            if (!IsServer || !IsPlaying) return;
            if (team == 0) scoreAlpha.Value++; else scoreBravo.Value++;
            if (scoreAlpha.Value >= ScoreLimit || scoreBravo.Value >= ScoreLimit) ServerEndMatch();
        }

        private void ServerEndMatch()
        {
            phase.Value = (int)Phase.Ended;
            resultsUntil = Time.time + ResultsSeconds;
        }

        private void Update()
        {
            if (!IsSpawned || !IsServer) return;
            if (CurrentPhase == Phase.Playing)
            {
                timeLeft.Value = Mathf.Max(0f, timeLeft.Value - Time.deltaTime);
                if (timeLeft.Value <= 0f) ServerEndMatch();
            }
            else if (CurrentPhase == Phase.Ended && Time.time >= resultsUntil)
            {
                phase.Value = (int)Phase.Lobby;
            }
        }

        [Rpc(SendTo.Everyone)]
        public void KillFeedRpc(string killer, string victim, int killerTeam, bool headshot)
        {
            if (MultiplayerManager.Instance != null) MultiplayerManager.Instance.AddKillFeed(killer, victim, killerTeam, headshot);
        }
    }
}
