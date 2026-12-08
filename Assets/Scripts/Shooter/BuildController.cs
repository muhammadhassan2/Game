using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// Quick building: the player switches to build mode and places walls, floors and ramps
    /// that snap to a grid. Pieces cost materials, block bullets and can be destroyed.
    /// </summary>
    public class BuildController : MonoBehaviour
    {
        public const int Wall = 0, Floor = 1, Ramp = 2;
        /// <summary>Width of one building square and height of one storey, in metres.</summary>
        public const float Cell = 3f;
        public const float Storey = 2.5f;
        private const float Skirt = 0.5f;
        private const float Reach = 2.8f;
        private const int MaxPieces = 90;

        public static BuildController Instance { get; private set; }
        /// <summary>True while the local player holds the blueprint instead of a weapon.</summary>
        public static bool Active => Instance != null && Instance.building;

        public Material woodMaterial;
        public Material ghostMaterial;
        public int startMaterials = 100;
        public int maxMaterials = 200;
        public int pieceCost = 10;
        public float materialsPerSecond = 1f;

        public int Materials => Mathf.FloorToInt(materials);
        public int Selected { get; private set; }

        private static readonly string[] Names = { "WALL", "FLOOR", "RAMP" };
        private static readonly float[] HealthByType = { 150f, 140f, 140f };
        private static Mesh cubeMesh;
        private static uint nextLocalId = 1;

        private bool building;
        private float materials;
        private float nextPlaceTime;
        private readonly GameObject[] ghosts = new GameObject[3];
        private MaterialPropertyBlock ghostBlock;
        private bool hasTarget, targetValid;
        private Vector3 targetPosition;
        private float targetYaw, targetOrigin;
        private string problem = "";
        private GUIStyle labelStyle, centreStyle, keyStyle;

        private void Awake()
        {
            Instance = this;
            materials = startMaterials;
        }

        public void ResetMaterials()
        {
            materials = startMaterials;
            building = false;
        }

        public void AddMaterials(int amount)
        {
            materials = Mathf.Min(maxMaterials, materials + amount);
        }

        /// <summary>Removes every placed piece (new mission, new match).</summary>
        public static void ClearAll()
        {
            foreach (BuildPiece piece in BuildPiece.All.ToArray())
                if (piece != null) Destroy(piece.gameObject);
        }

        // ---------- Input ----------

        private void Update()
        {
            GameManager game = GameManager.Instance;
            bool playable = (game == null || !game.IsHalted) && Cursor.lockState == CursorLockMode.Locked;
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;

            if (!playable || keyboard == null || mouse == null || Vehicle.Local != null)
            {
                if ((game != null && game.IsHalted) || Vehicle.Local != null) building = false;
                ShowGhost(false);
                return;
            }

            materials = Mathf.Min(maxMaterials, materials + materialsPerSecond * Time.deltaTime);

            if (keyboard.qKey.wasPressedThisFrame)
            {
                building = !building;
                Effects.Play2D(Effects.ClickClip, 0.5f);
            }
            if (!building)
            {
                ShowGhost(false);
                return;
            }

            if (keyboard.digit1Key.wasPressedThisFrame) Selected = Wall;
            if (keyboard.digit2Key.wasPressedThisFrame) Selected = Floor;
            if (keyboard.digit3Key.wasPressedThisFrame) Selected = Ramp;
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f) Selected = (Selected + (scroll > 0f ? 2 : 1)) % 3;

            UpdateTarget();
            ShowGhost(hasTarget);

            // Holding the button keeps building, so a row of walls goes up quickly.
            if (mouse.leftButton.isPressed && Time.time >= nextPlaceTime && hasTarget && targetValid)
            {
                nextPlaceTime = Time.time + 0.14f;
                PlaceTarget();
            }
            else if (mouse.leftButton.wasPressedThisFrame && !(hasTarget && targetValid))
            {
                Effects.Play2D(Effects.ClickClip, 0.6f, 0.7f);
            }
        }

        /// <summary>Builds the piece that is currently previewed. Returns false if it cannot be built.</summary>
        public bool PlaceTarget()
        {
            if (!hasTarget || !targetValid) return false;
            materials -= pieceCost;
            ulong owner = NetPlayer.Local != null ? NetPlayer.Local.OwnerClientId + 1 : 0;
            ulong id = (owner << 32) | nextLocalId++;
            Spawn(id, Selected, targetPosition, targetYaw, targetOrigin);
            if (NetPlayer.Local != null) NetPlayer.Local.SendBuild(id, Selected, targetPosition, targetYaw, targetOrigin);
            UpdateTarget();
            return true;
        }

        // ---------- Where the piece goes ----------

        private void UpdateTarget()
        {
            hasTarget = false;
            targetValid = false;
            problem = "";

            Vector3 forward = transform.forward;
            float distance = Reach;
            if (Physics.Raycast(transform.position, forward, out RaycastHit hit, Reach, ~(1 << 2), QueryTriggerInteraction.Ignore))
                distance = Mathf.Max(1.2f, hit.distance - 0.05f);
            Vector3 aim = transform.position + forward * distance;
            Vector3 flat = new Vector3(forward.x, 0f, forward.z);
            flat = flat.sqrMagnitude > 0.0001f ? flat.normalized : transform.up;

            // Horizontal position: walls sit on the lines of the grid, floors and ramps fill its squares.
            Vector3 position;
            float yaw;
            float cellX = (Mathf.Floor(aim.x / Cell) + 0.5f) * Cell;
            float cellZ = (Mathf.Floor(aim.z / Cell) + 0.5f) * Cell;
            if (Selected == Wall)
            {
                float lineX = Mathf.Round(aim.x / Cell) * Cell;
                float lineZ = Mathf.Round(aim.z / Cell) * Cell;
                // Prefer the line the player is facing.
                float scoreX = Mathf.Abs(aim.x - lineX) / Mathf.Max(0.15f, Mathf.Abs(flat.x));
                float scoreZ = Mathf.Abs(aim.z - lineZ) / Mathf.Max(0.15f, Mathf.Abs(flat.z));
                if (scoreX < scoreZ) { position = new Vector3(lineX, 0f, cellZ); yaw = 90f; }
                else { position = new Vector3(cellX, 0f, lineZ); yaw = 0f; }
            }
            else
            {
                position = new Vector3(cellX, 0f, cellZ);
                yaw = Selected == Floor ? 0f
                    : Mathf.Abs(flat.x) > Mathf.Abs(flat.z) ? (flat.x > 0f ? 90f : 270f) : (flat.z > 0f ? 0f : 180f);
            }

            // Vertical grid: join the nearest structure, or start a new one on the ground here.
            float origin = MissionManager.GroundHeight(position.x, position.z);
            float nearest = Cell * 1.7f;
            foreach (BuildPiece piece in BuildPiece.All)
            {
                if (piece == null) continue;
                Vector3 offset = piece.transform.position - position;
                offset.y = 0f;
                if (offset.magnitude >= nearest) continue;
                nearest = offset.magnitude;
                origin = piece.GridOrigin;
            }

            float height = aim.y - origin;
            int level = Selected == Wall ? Mathf.FloorToInt(height / Storey)
                : Selected == Floor ? Mathf.RoundToInt(height / Storey)
                : Mathf.FloorToInt((height - 1f) / Storey + 0.5f);

            // A taken slot builds one storey up; a piece hanging in the air drops until something holds it.
            position.y = origin + level * Storey;
            if (Occupied(Selected, position)) { level++; position.y += Storey; }
            bool supported = false;
            for (int drop = 0; drop < 5; drop++)
            {
                position.y = origin + (level - drop) * Storey;
                if (Occupied(Selected, position)) break;
                if (Supported(Selected, position, yaw)) { supported = true; break; }
            }

            hasTarget = true;
            targetPosition = position;
            targetYaw = yaw;
            targetOrigin = origin;

            if (!supported) problem = Occupied(Selected, position) ? "ALREADY BUILT HERE" : "NOTHING TO BUILD ON";
            else if (materials < pieceCost) problem = "NOT ENOUGH MATERIALS";
            else if (BuildPiece.All.Count >= MaxPieces) problem = "BUILD LIMIT REACHED";
            else if (TouchesPlayer(Selected, position, yaw)) problem = "STEP BACK";
            targetValid = problem.Length == 0;
        }

        private static bool Occupied(int type, Vector3 position)
        {
            foreach (BuildPiece piece in BuildPiece.All)
                if (piece != null && piece.Type == type && (piece.transform.position - position).sqrMagnitude < 0.09f) return true;
            return false;
        }

        /// <summary>Centre, half size and rotation of the solid part of a piece.</summary>
        private static void BodyBox(int type, Vector3 position, float yaw, out Vector3 centre, out Vector3 half, out Quaternion rotation)
        {
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            if (type == Wall)
            {
                centre = position + Vector3.up * ((Storey - Skirt) / 2f);
                half = new Vector3(Cell / 2f, (Storey + Skirt) / 2f, 0.11f);
                rotation = turn;
            }
            else if (type == Floor)
            {
                centre = position + Vector3.down * 0.1f;
                half = new Vector3(Cell / 2f, 0.1f, Cell / 2f);
                rotation = turn;
            }
            else
            {
                float angle = Mathf.Atan2(Storey, Cell) * Mathf.Rad2Deg;
                rotation = turn * Quaternion.Euler(-angle, 0f, 0f);
                centre = position + Vector3.up * (Storey / 2f) - rotation * Vector3.up * 0.1f;
                half = new Vector3(Cell / 2f, 0.1f, Mathf.Sqrt(Cell * Cell + Storey * Storey) / 2f);
            }
        }

        private static bool Supported(int type, Vector3 position, float yaw)
        {
            BodyBox(type, position, yaw, out Vector3 centre, out Vector3 half, out Quaternion rotation);
            foreach (Collider other in Physics.OverlapBox(centre, half + Vector3.one * 0.12f, rotation, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                if (other is CharacterController || other.attachedRigidbody != null) continue;
                if (other.GetComponentInParent<Enemy>() != null || other.GetComponentInParent<NetPlayer>() != null) continue;
                return true;
            }
            return false;
        }

        private static bool TouchesPlayer(int type, Vector3 position, float yaw)
        {
            BodyBox(type, position, yaw, out Vector3 centre, out Vector3 half, out Quaternion rotation);
            foreach (Collider other in Physics.OverlapBox(centre, half, rotation, ~0, QueryTriggerInteraction.Ignore))
                if (other is CharacterController) return true;
            return false;
        }

        // ---------- Creating pieces ----------

        /// <summary>Creates a piece on this machine. Other players get the same call over the network.</summary>
        public static BuildPiece Spawn(ulong id, int type, Vector3 position, float yaw, float origin)
        {
            BuildController controller = Instance;
            if (controller == null || BuildPiece.Find(id) != null) return null;
            type = Mathf.Clamp(type, Wall, Ramp);

            GameObject root = new GameObject("Built " + Names[type]);
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            BuildPiece piece = root.AddComponent<BuildPiece>();
            piece.Id = id;
            piece.Type = type;
            piece.GridOrigin = origin;
            piece.MaxHealth = piece.Health = HealthByType[type];

            Transform visual = Shape(root.transform, type, controller.woodMaterial, true, out Color[] tints);
            piece.visual = visual;
            piece.renderers = visual.GetComponentsInChildren<Renderer>();
            piece.SetTints(tints);

            // Soldiers walk around walls and ramps instead of into them.
            if (type != Floor)
            {
                NavMeshObstacle obstacle = root.AddComponent<NavMeshObstacle>();
                obstacle.shape = NavMeshObstacleShape.Box;
                obstacle.center = new Vector3(0f, Storey / 2f, 0f);
                obstacle.size = type == Wall ? new Vector3(Cell, Storey, 0.5f) : new Vector3(Cell, Storey, Cell);
                obstacle.carving = true;
            }

            Effects.PlayAt(Effects.RealImpact, position + Vector3.up, 0.7f, Random.Range(0.75f, 0.9f));
            return piece;
        }

        /// <summary>Damages a piece for every player in the room.</summary>
        public static void Damage(BuildPiece piece, float amount, Vector3 point)
        {
            if (piece == null) return;
            if (NetPlayer.Local != null) NetPlayer.Local.SendBuildDamage(piece.Id, amount, point);
            else piece.ApplyDamage(amount, point);
        }

        private static Transform Cube(Transform parent, Vector3 centre, Vector3 size, Material material)
        {
            if (cubeMesh == null)
            {
                GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cubeMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(temp);
            }
            GameObject cube = new GameObject("Part");
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = centre;
            cube.transform.localScale = size;
            cube.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
            cube.AddComponent<MeshRenderer>().sharedMaterial = material;
            return cube.transform;
        }

        /// <summary>Builds the boards and beams of a piece under the given root; returns the visual holder.</summary>
        private static Transform Shape(Transform root, int type, Material material, bool solid, out Color[] tints)
        {
            Transform visual = new GameObject("Visual").transform;
            visual.SetParent(root, false);
            Transform body = new GameObject("Body").transform;
            body.SetParent(visual, false);
            Color board = Color.white, beam = new Color(0.55f, 0.5f, 0.45f);

            if (type == Wall)
            {
                float full = Storey + Skirt, middle = (Storey - Skirt) / 2f;
                Cube(body, new Vector3(0f, middle, 0f), new Vector3(Cell, full, 0.12f), material);
                Cube(body, new Vector3(-Cell / 2f + 0.08f, middle, 0f), new Vector3(0.16f, full, 0.22f), material);
                Cube(body, new Vector3(Cell / 2f - 0.08f, middle, 0f), new Vector3(0.16f, full, 0.22f), material);
                Cube(body, new Vector3(0f, Storey - 0.07f, 0f), new Vector3(Cell, 0.14f, 0.22f), material);
                Cube(body, new Vector3(0f, Storey * 0.45f, 0f), new Vector3(Cell, 0.12f, 0.2f), material);
                tints = new[] { board, beam, beam, beam, beam };
                if (solid)
                {
                    BoxCollider box = body.gameObject.AddComponent<BoxCollider>();
                    box.center = new Vector3(0f, middle, 0f);
                    box.size = new Vector3(Cell, full, 0.22f);
                }
            }
            else
            {
                float length = Cell;
                if (type == Ramp)
                {
                    float angle = Mathf.Atan2(Storey, Cell) * Mathf.Rad2Deg;
                    body.localRotation = Quaternion.Euler(-angle, 0f, 0f);
                    body.localPosition = Vector3.up * (Storey / 2f);
                    length = Mathf.Sqrt(Cell * Cell + Storey * Storey);
                }
                Cube(body, new Vector3(0f, -0.1f, 0f), new Vector3(Cell, 0.14f, length), material);
                Cube(body, new Vector3(-Cell / 2f + 0.08f, -0.1f, 0f), new Vector3(0.16f, 0.2f, length), material);
                Cube(body, new Vector3(Cell / 2f - 0.08f, -0.1f, 0f), new Vector3(0.16f, 0.2f, length), material);
                Cube(body, new Vector3(0f, -0.1f, 0f), new Vector3(Cell, 0.2f, 0.16f), material);
                tints = new[] { board, beam, beam, beam };
                if (solid)
                {
                    BoxCollider box = body.gameObject.AddComponent<BoxCollider>();
                    box.center = new Vector3(0f, -0.1f, 0f);
                    box.size = new Vector3(Cell, 0.2f, length);
                }
            }
            return visual;
        }

        // ---------- Preview ----------

        private void ShowGhost(bool show)
        {
            for (int i = 0; i < ghosts.Length; i++)
            {
                bool wanted = show && i == Selected;
                if (ghosts[i] == null)
                {
                    if (!wanted) continue;
                    ghosts[i] = new GameObject("Build Preview " + Names[i]);
                    Shape(ghosts[i].transform, i, ghostMaterial, false, out Color[] _);
                    foreach (Renderer part in ghosts[i].GetComponentsInChildren<Renderer>())
                    {
                        part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        part.receiveShadows = false;
                    }
                }
                if (ghosts[i].activeSelf != wanted) ghosts[i].SetActive(wanted);
                if (!wanted) continue;

                ghosts[i].transform.SetPositionAndRotation(targetPosition, Quaternion.Euler(0f, targetYaw, 0f));
                if (ghostBlock == null) ghostBlock = new MaterialPropertyBlock();
                ghostBlock.SetColor("_BaseColor", targetValid ? new Color(0.3f, 0.7f, 1f, 0.4f) : new Color(1f, 0.25f, 0.2f, 0.4f));
                foreach (Renderer part in ghosts[i].GetComponentsInChildren<Renderer>()) part.SetPropertyBlock(ghostBlock);
            }
        }

        // ---------- HUD ----------

        private void OnGUI()
        {
            MissionManager missions = MissionManager.Instance;
            if (missions != null && !missions.IsPlaying) return;
            GameManager game = GameManager.Instance;
            if (game != null && game.IsGameOver) return;

            if (labelStyle == null)
            {
                Font font = missions != null ? missions.bodyFont : null;
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, font = font };
                labelStyle.normal.textColor = Color.white;
                centreStyle = new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleCenter };
                keyStyle = new GUIStyle(centreStyle) { fontSize = 30 };
            }

            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            const float h = 1080f;
            Texture2D white = Texture2D.whiteTexture;
            Color accent = new Color(1f, 0.72f, 0.25f);

            // Bottom left, above health: materials.
            GUI.color = new Color(0f, 0f, 0f, 0.35f);
            GUI.DrawTexture(new Rect(20, h - 124, 320, 46), white);
            GUI.color = accent;
            GUI.Label(new Rect(30, h - 120, 300, 38), "MATERIALS  " + Materials, labelStyle);
            GUI.color = new Color(1f, 1f, 1f, 0.7f);
            GUI.Label(new Rect(30, h - 120, 300, 38), building ? "Q  WEAPON" : "Q  BUILD", new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleRight });

            if (building)
            {
                // Bottom centre: the three pieces.
                float x = w / 2f - 255f;
                for (int i = 0; i < 3; i++)
                {
                    Rect box = new Rect(x + i * 170f, h - 150, 160, 84);
                    GUI.color = i == Selected ? new Color(0.3f, 0.7f, 1f, 0.55f) : new Color(0f, 0f, 0f, 0.4f);
                    GUI.DrawTexture(box, white);
                    GUI.color = i == Selected ? Color.white : new Color(1f, 1f, 1f, 0.65f);
                    GUI.Label(new Rect(box.x, box.y + 4, box.width, 40), Names[i], keyStyle);
                    GUI.color = accent;
                    GUI.Label(new Rect(box.x, box.y + 44, box.width, 34), (i + 1).ToString(), centreStyle);
                }
                GUI.color = new Color(1f, 1f, 1f, 0.75f);
                GUI.Label(new Rect(0, h - 60, w, 34), "LEFT CLICK  build      1 / 2 / 3  choose      Q  back to weapon", centreStyle);
                if (problem.Length > 0)
                {
                    GUI.color = new Color(1f, 0.4f, 0.3f);
                    GUI.Label(new Rect(0, h / 2f + 50, w, 36), problem, centreStyle);
                }
            }

            GUI.color = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }
    }
}
