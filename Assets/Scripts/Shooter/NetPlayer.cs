using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// One player in a multiplayer room. The owning client drives its own movement and reports
    /// its shots; the host (server) owns health, deaths, respawns and score.
    /// Everyone else sees this player as an animated soldier.
    /// </summary>
    public class NetPlayer : NetworkBehaviour
    {
        public static NetPlayer Local { get; private set; }
        public static readonly List<NetPlayer> All = new List<NetPlayer>();

        [Header("Soldier shown to other players")]
        public GameObject avatar;
        public Animator animator;
        public SoldierRig rig;
        public Transform muzzle;
        public Collider bodyCollider;
        public Collider headCollider;
        public Renderer[] tintRenderers;

        public const float MaxHealth = 100f;
        private const float RespawnDelay = 4f;

        // Written by the owning client.
        private readonly NetworkVariable<Vector3> netPosition = new NetworkVariable<Vector3>(Vector3.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        private readonly NetworkVariable<float> netYaw = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        private readonly NetworkVariable<float> netPitch = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        private readonly NetworkVariable<FixedString32Bytes> netName = new NetworkVariable<FixedString32Bytes>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        // Written by the server.
        private readonly NetworkVariable<int> netTeam = new NetworkVariable<int>(0);
        private readonly NetworkVariable<float> netHealth = new NetworkVariable<float>(MaxHealth);
        private readonly NetworkVariable<bool> netDead = new NetworkVariable<bool>(false);
        private readonly NetworkVariable<int> netKills = new NetworkVariable<int>(0);
        private readonly NetworkVariable<int> netDeaths = new NetworkVariable<int>(0);

        public int Team => netTeam.Value;
        public float Health => netHealth.Value;
        public bool IsDead => netDead.Value;
        public int Kills => netKills.Value;
        public int Deaths => netDeaths.Value;
        public string PlayerName => netName.Value.Length > 0 ? netName.Value.ToString() : "Player " + OwnerClientId;
        /// <summary>Seconds until this player respawns (only meaningful for the local player).</summary>
        public float RespawnIn { get; private set; }

        private Vector3 lastPosition;
        private float smoothedSpeed;
        private string currentAnimation = "";
        private float serverLastDamageTime = -100f;
        private float serverRespawnAt;
        private float localDeathTime;
        private MaterialPropertyBlock tintBlock;

        // ---------- Spawn / despawn ----------

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (IsServer)
            {
                netTeam.Value = MultiplayerManager.PickTeam(this);
                netHealth.Value = MaxHealth;
                netDead.Value = false;
            }

            if (IsOwner)
            {
                Local = this;
                netName.Value = MultiplayerManager.LocalName;
                // The local player sees through the first-person camera, not this soldier.
                if (avatar != null) avatar.SetActive(false);
                if (bodyCollider != null) bodyCollider.enabled = false;
                if (headCollider != null) headCollider.enabled = false;
                WeaponController.ShotFired += OnLocalShot;
                WeaponController.GrenadeThrown += OnLocalGrenade;
                WeaponController.RocketFired += OnLocalRocket;
            }
            else
            {
                gameObject.AddComponent<Footsteps>();
            }

            netTeam.OnValueChanged += (_, __) => ApplyTeamTint();
            netHealth.OnValueChanged += OnHealthChanged;
            netDead.OnValueChanged += OnDeadChanged;
            ApplyTeamTint();
            transform.position = netPosition.Value;
            lastPosition = transform.position;
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            Vehicle.FreeSeatsOf((long)OwnerClientId);
            if (IsOwner)
            {
                WeaponController.ShotFired -= OnLocalShot;
                WeaponController.GrenadeThrown -= OnLocalGrenade;
                WeaponController.RocketFired -= OnLocalRocket;
                if (Local == this) Local = null;
            }
        }

        private void ApplyTeamTint()
        {
            if (tintRenderers == null) return;
            if (tintBlock == null) tintBlock = new MaterialPropertyBlock();
            // Alpha keeps the standard camouflage; Bravo wears a darker, sand-brown version.
            tintBlock.SetColor("_BaseColor", Team == 0 ? Color.white : new Color(0.78f, 0.58f, 0.42f));
            foreach (Renderer target in tintRenderers)
                if (target != null) target.SetPropertyBlock(tintBlock);
        }

        // ---------- Per-frame ----------

        private void Update()
        {
            if (!IsSpawned) return;

            if (IsOwner) UpdateOwner();
            else UpdateRemote();

            if (IsServer) UpdateServer();
        }

        private void UpdateOwner()
        {
            PlayerController player = PlayerController.Instance;
            if (player == null) return;
            netPosition.Value = player.transform.position;
            netYaw.Value = player.transform.eulerAngles.y;
            if (player.cameraPivot != null)
            {
                float pitch = player.cameraPivot.localEulerAngles.x;
                netPitch.Value = pitch > 180f ? pitch - 360f : pitch;
            }
            transform.SetPositionAndRotation(player.transform.position, Quaternion.Euler(0f, netYaw.Value, 0f));
            if (IsDead) RespawnIn = Mathf.Max(0f, RespawnDelay - (Time.time - localDeathTime));
        }

        private void UpdateRemote()
        {
            // Smoothly follow the last position the owner reported.
            Vector3 target = netPosition.Value;
            if ((target - transform.position).sqrMagnitude > 36f) transform.position = target;
            else transform.position = Vector3.Lerp(transform.position, target, 14f * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, netYaw.Value, 0f), 14f * Time.deltaTime);

            float speed = Time.deltaTime > 0f ? Vector3.Distance(transform.position, lastPosition) / Time.deltaTime : 0f;
            lastPosition = transform.position;
            smoothedSpeed = Mathf.Lerp(smoothedSpeed, speed, 8f * Time.deltaTime);

            bool running = smoothedSpeed > 0.6f;
            Play(running ? "Run" : "Idle");
            if (rig != null)
            {
                rig.SetMoveSpeed(smoothedSpeed, running);
                Vector3 eye = transform.position + Vector3.up * 1.6f;
                Vector3 look = Quaternion.Euler(netPitch.Value, netYaw.Value, 0f) * Vector3.forward;
                rig.SetAim(true, eye + look * 25f);
            }
        }

        private void UpdateServer()
        {
            NetMatch match = NetMatch.Instance;
            bool playing = match != null && match.IsPlaying;

            if (netDead.Value)
            {
                if (playing && Time.time >= serverRespawnAt) ServerRespawn();
                return;
            }

            // Health comes back after a few seconds without taking damage.
            if (playing && netHealth.Value < MaxHealth && Time.time - serverLastDamageTime > 5f)
                netHealth.Value = Mathf.Min(MaxHealth, netHealth.Value + 30f * Time.deltaTime);
        }

        private void Play(string state)
        {
            if (animator == null || currentAnimation == state || !animator.gameObject.activeInHierarchy) return;
            currentAnimation = state;
            animator.CrossFadeInFixedTime(state, 0.15f);
        }

        // ---------- Shooting ----------

        /// <summary>Called on the shooter's machine when their bullet hits another player.</summary>
        public static bool ReportLocalHit(NetPlayer target, float damage, bool headshot, Vector3 direction)
        {
            if (Local == null || target == null || target == Local || target.IsDead || Local.IsDead) return false;
            if (target.Team == Local.Team) return false; // No friendly fire.
            Local.HitRpc(target.NetworkObject, damage, headshot, direction);
            return true;
        }

        private void OnLocalShot(Vector3 from, Vector3 to, bool pistol)
        {
            if (!IsSpawned || !IsOwner || IsDead) return;
            ShotRpc(to, pistol);
        }

        private void OnLocalGrenade(Vector3 origin, Vector3 velocity)
        {
            if (!IsSpawned || !IsOwner || IsDead) return;
            GrenadeRpc(origin, velocity);
        }

        private void OnLocalRocket(Vector3 origin, Vector3 direction)
        {
            if (!IsSpawned || !IsOwner || IsDead) return;
            RocketRpc(origin, direction);
        }

        /// <summary>Everyone else sees this player's rocket fly and explode.</summary>
        [Rpc(SendTo.NotOwner)]
        private void RocketRpc(Vector3 origin, Vector3 direction)
        {
            Rocket.Launch(origin, direction, true);
            Effects.PlayAt(Effects.RocketLaunchClip, origin, Effects.HasRocketLaunch ? 1f : 0.5f, Effects.RocketLaunchPitch, 140f);
        }

        /// <summary>Everyone else sees this player's grenade fly and explode.</summary>
        [Rpc(SendTo.NotOwner)]
        private void GrenadeRpc(Vector3 origin, Vector3 velocity)
        {
            Grenade prefab = WeaponController.Instance != null ? WeaponController.Instance.grenadePrefab : null;
            if (prefab == null) return;
            Grenade copy = Instantiate(prefab, origin, Quaternion.identity);
            copy.visualOnly = true;
            copy.Throw(velocity);
        }

        // ---------- Building ----------

        public void SendBuild(ulong id, int type, Vector3 position, float yaw, float origin)
        {
            if (IsSpawned && IsOwner && !IsDead) BuildRpc(id, type, position, yaw, origin);
        }

        public void SendBuildDamage(ulong id, float damage, Vector3 point)
        {
            if (IsSpawned && IsOwner) BuildDamageRpc(id, Mathf.Clamp(damage, 0f, 300f), point);
        }

        /// <summary>Everyone else gets the wall, floor or ramp this player just built.</summary>
        [Rpc(SendTo.NotOwner)]
        private void BuildRpc(ulong id, int type, Vector3 position, float yaw, float origin)
        {
            BuildController.Spawn(id, type, position, yaw, origin);
        }

        /// <summary>Every player applies the same damage, so a piece breaks for all of them together.</summary>
        [Rpc(SendTo.Everyone)]
        private void BuildDamageRpc(ulong id, float damage, Vector3 point)
        {
            BuildPiece piece = BuildPiece.Find(id);
            if (piece != null) piece.ApplyDamage(damage, point);
        }

        // ---------- Vehicles ----------

        public void SendVehicleSeat(int vehicle, int seat, bool entered)
        {
            if (IsSpawned && IsOwner) VehicleSeatRpc(vehicle, seat, entered);
        }

        public void SendVehiclePose(int vehicle, Vector3 position, Quaternion rotation, float speed)
        {
            if (IsSpawned && IsOwner) VehiclePoseRpc(vehicle, position, rotation, speed);
        }

        public void SendVehicleDamage(int vehicle, float damage)
        {
            if (IsSpawned && IsOwner) VehicleDamageRpc(vehicle, Mathf.Clamp(damage, 0f, 600f));
        }

        /// <summary>Everyone else learns that this player took or left a seat.</summary>
        [Rpc(SendTo.NotOwner)]
        private void VehicleSeatRpc(int vehicle, int seat, bool entered)
        {
            Vehicle target = Vehicle.Get(vehicle);
            if (target != null) target.NetSeat((long)OwnerClientId, seat, entered);
        }

        /// <summary>The driver's machine decides where the jeep is.</summary>
        [Rpc(SendTo.NotOwner)]
        private void VehiclePoseRpc(int vehicle, Vector3 position, Quaternion rotation, float speed)
        {
            Vehicle target = Vehicle.Get(vehicle);
            if (target != null) target.NetPose(position, rotation, speed);
        }

        /// <summary>Every player applies the same damage, so the jeep blows up for all of them together.</summary>
        [Rpc(SendTo.Everyone)]
        private void VehicleDamageRpc(int vehicle, float damage)
        {
            Vehicle target = Vehicle.Get(vehicle);
            if (target != null) target.ApplyDamage(damage);
        }

        /// <summary>Everyone else sees and hears this player's shot.</summary>
        [Rpc(SendTo.NotOwner)]
        private void ShotRpc(Vector3 to, bool pistol)
        {
            Vector3 from = muzzle != null ? muzzle.position : transform.position + Vector3.up * 1.4f;
            Effects.Tracer(from, to, new Color(1f, 0.85f, 0.5f, 0.9f));
            Effects.MuzzleFlash(from, to - from, null, 0.3f);
            Effects.PlayAt(pistol ? Effects.PistolShotClip : Effects.EnemyShotClip, from, 0.85f, Random.Range(0.95f, 1.05f));
        }

        [Rpc(SendTo.Server)]
        private void HitRpc(NetworkObjectReference targetReference, float damage, bool headshot, Vector3 direction)
        {
            NetMatch match = NetMatch.Instance;
            if (match == null || !match.IsPlaying || netDead.Value) return;
            if (!targetReference.TryGet(out NetworkObject targetObject)) return;
            NetPlayer target = targetObject.GetComponent<NetPlayer>();
            if (target == null || target == this || target.netDead.Value || target.Team == Team) return;

            damage = Mathf.Clamp(damage, 0f, 260f);
            target.serverLastDamageTime = Time.time;
            target.netHealth.Value = Mathf.Max(0f, target.netHealth.Value - damage);
            target.DamagedRpc(transform.position);

            if (target.netHealth.Value > 0f) return;

            target.netDead.Value = true;
            target.netDeaths.Value++;
            target.serverRespawnAt = Time.time + RespawnDelay;
            netKills.Value++;
            match.ServerAddScore(Team);
            match.KillFeedRpc(PlayerName, target.PlayerName, Team, headshot);
            KillConfirmedRpc(headshot);
            target.DeathFxRpc(direction);
        }

        /// <summary>Tells the victim where the shot came from.</summary>
        [Rpc(SendTo.Owner)]
        private void DamagedRpc(Vector3 from)
        {
            if (GameManager.Instance != null) GameManager.Instance.ShowDamageFrom(from);
        }

        /// <summary>Tells the shooter the kill counted.</summary>
        [Rpc(SendTo.Owner)]
        private void KillConfirmedRpc(bool headshot)
        {
            if (GameManager.Instance == null) return;
            GameManager.Instance.RegisterHit(headshot, true);
            GameManager.Instance.AddKill(headshot ? 150 : 100, headshot);
        }

        /// <summary>Everyone sees the body fall where the player died.</summary>
        [Rpc(SendTo.Everyone)]
        private void DeathFxRpc(Vector3 direction)
        {
            if (IsOwner) return;
            MultiplayerManager manager = MultiplayerManager.Instance;
            if (manager != null) manager.SpawnCorpse(transform.position, transform.rotation, direction, Team);
        }

        // ---------- Health, death, respawn ----------

        private void OnHealthChanged(float previous, float current)
        {
            if (IsOwner && GameManager.Instance != null) GameManager.Instance.SetNetworkHealth(current);
        }

        private void OnDeadChanged(bool previous, bool dead)
        {
            if (IsOwner)
            {
                if (dead) localDeathTime = Time.time;
                if (dead && Vehicle.Local != null) Vehicle.Local.ExitLocal(true);
                if (GameManager.Instance != null) GameManager.Instance.SetDead(dead);
                return;
            }
            if (avatar != null) avatar.SetActive(!dead);
            if (bodyCollider != null) bodyCollider.enabled = !dead;
            if (headCollider != null) headCollider.enabled = !dead;
            currentAnimation = "";
        }

        private void ServerRespawn()
        {
            netHealth.Value = MaxHealth;
            netDead.Value = false;
            serverLastDamageTime = -100f;
            NetMatch.SpawnPoint(Team, (int)OwnerClientId + netDeaths.Value, out Vector3 position, out float yaw);
            TeleportRpc(position, yaw);
        }

        /// <summary>Server: puts this player back at their team's spawn with full health (match start).</summary>
        public void ServerResetForMatch(int slot)
        {
            netKills.Value = 0;
            netDeaths.Value = 0;
            netHealth.Value = MaxHealth;
            netDead.Value = false;
            serverLastDamageTime = -100f;
            NetMatch.SpawnPoint(Team, slot, out Vector3 position, out float yaw);
            TeleportRpc(position, yaw);
        }

        public void ServerSetTeam(int team)
        {
            netTeam.Value = team;
        }

        [Rpc(SendTo.Owner)]
        private void TeleportRpc(Vector3 position, float yaw)
        {
            if (PlayerController.Instance != null) PlayerController.Instance.TeleportTo(position, yaw);
            if (WeaponController.Instance != null)
            {
                WeaponController.Instance.ResetAll(false);
                WeaponController.Instance.UnlockAll();
            }
            netPosition.Value = position;
        }

        /// <summary>Asks the server to move this player to the other team (lobby only).</summary>
        [Rpc(SendTo.Server)]
        public void RequestSwitchTeamRpc()
        {
            NetMatch match = NetMatch.Instance;
            if (match != null && match.IsPlaying) return;
            int other = 1 - Team;
            int count = 0;
            foreach (NetPlayer player in All) if (player.Team == other) count++;
            if (count < MultiplayerManager.TeamSize) netTeam.Value = other;
        }
    }
}
