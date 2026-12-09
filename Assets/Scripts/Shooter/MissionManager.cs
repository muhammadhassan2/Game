using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// Campaign flow for "Kingfisher Protocol": home page, mission select, briefings,
    /// mission objectives, pause, debrief and the ending. Progress is saved between sessions.
    /// </summary>
    public class MissionManager : MonoBehaviour
    {
        public static MissionManager Instance { get; private set; }

        public enum View { MainMenu, Missions, Controls, Briefing, Playing, Paused, Complete, Failed, Ending, Multiplayer, MultiplayerMatch }
        public enum StepType { Kill, DestroyCaches, Interact, Reach, Survive, KillCommander, Rescue, Escort, Waves }

        public class Step
        {
            public StepType type;
            public string text;
            public int count;
            public float seconds;
            public float radius = 6f;
            public Vector2[] points;       // Map positions (x, z).
            public string prompt;          // "Hold E to ..."
            public string markerLabel;     // Text under the waypoint.
            public string radioOnStart;    // Overwatch line when the step begins.
        }

        public class Mission
        {
            public string title;
            public string location;
            public string briefing;
            public string debrief;
            public string radioOnStart;
            public string radioOnComplete;
            public int maxAlive;
            public float spawnInterval;
            public int difficulty;
            public Step[] steps;
        }

        [Header("Assigned by the scene builder")]
        public Font titleFont;
        public Font bodyFont;
        public Camera menuCamera;
        public GameObject cachePrefab;
        public GameObject radioPrefab;
        public GameObject prisonerPrefab;
        public Material beaconMaterial;

        public bool IsPlaying => view == View.Playing || view == View.MultiplayerMatch;
        public View CurrentView => view;

        private const string ProgressKey = "Kingfisher.MissionsCompleted";
        private const string BestWaveKey = "Kingfisher.BestWave";
        private const string BestMazeKey = "Kingfisher.BestMazeTime";
        private const string GameTitle = "KINGFISHER PROTOCOL";

        private static readonly Vector2 Camp = new Vector2(0f, 0f);
        private Mission[] missions;
        private Mission survivalMission;
        /// <summary>True while the survival mode (endless waves) is selected instead of a campaign mission.</summary>
        private bool survival;
        /// <summary>True while the maze run is selected. It is a mission of its own, outside the campaign.</summary>
        private bool maze;
        private Mission mazeMission;
        private float bestMazeTime;
        private bool newMazeRecord;
        /// <summary>True while the highlands mission is selected: a large open map crossed by jeep.</summary>
        private bool highlands;
        private Mission highlandsMission;
        /// <summary>A mission of its own, outside the campaign.</summary>
        private bool Special => maze || highlands;
        private Mission Active => highlands ? highlandsMission : maze ? mazeMission : survival ? survivalMission : missions[missionIndex];
        private string MissionLabel => highlands ? "SPECIAL OPERATION" : maze ? "MAZE RUN" : survival ? "SURVIVAL" : "MISSION " + (missionIndex + 1).ToString("00");

        // Survival waves.
        private int wave;
        private int bestWave;
        private bool waveRunning;
        private float nextWaveAt;
        private int waveSize;
        private int waveStartKills;
        private Helicopter waveGunship;
        private bool newRecord;
        /// <summary>Map chosen for survival mode. The campaign always plays in the forest.</summary>
        private int survivalMap;

        private View view = View.MainMenu;
        private int missionIndex;
        private int stepIndex;
        private int completedMissions;

        // Step state.
        private int stepStartKills;
        private float surviveRemaining;
        private float holdProgress;
        private string activePrompt = "";
        private Enemy commander;
        private GameObject radioObject;
        private Prisoner prisoner;
        private readonly List<Cache> caches = new List<Cache>();
        private readonly List<GameObject> missionObjects = new List<GameObject>();
        private Transform beacon;
        private bool hasMarker;
        private Vector3 markerPosition;
        private string markerLabel = "";

        // Timing and results.
        private float missionStartTime;
        private float missionDuration;
        private float failAt = -1f;
        private float objectiveFlashUntil;

        // Radio subtitles.
        private readonly Queue<string> radioQueue = new Queue<string>();
        private string radioLine = "";
        private float radioUntil;

        // GUI.
        private GUIStyle titleStyle, headingStyle, bodyStyle, smallStyle, buttonStyle, centreStyle, centreTitleStyle;
        private Texture2D white;
        private float uiWidth;
        private float menuAngle;
        private static readonly Color Accent = new Color(1f, 0.62f, 0.16f);

        private class Cache
        {
            public GameObject gameObject;
            public Vector3 position;
            public bool planted;
            public bool destroyed;
            public float detonateAt;
        }

        // ---------- Story and missions ----------

        private void BuildCampaign()
        {
            missions = new[]
            {
                new Mission
                {
                    title = "First Contact",
                    location = "Halden Forest, Karvian Highlands  -  05:42",
                    briefing =
                        "Task Group Ember was sent to find out why the Halden relay station went silent. Your helicopter never reached it. " +
                        "A missile from the tree line brought it down two kilometres short, and you are the only one who walked away.\n\n" +
                        "The people who shot you down are the Meridian Division, a private army that answers to nobody. " +
                        "A patrol is already sweeping toward the crash camp to finish the job.\n\n" +
                        "You have a rifle, a sidearm and a radio that still reaches Overwatch. Clear the patrol before they box you in.",
                    debrief =
                        "The patrol is down and the camp is yours. Their radios are full of one word, over and over: Kingfisher. " +
                        "Overwatch does not know yet whether it is a place, a person or a weapon.",
                    radioOnStart = "Wren, this is Overwatch. We lost the bird on radar. If you can hear me, you have hostiles closing from the tree line. Weapons free.",
                    radioOnComplete = "That's the last of them. Catch your breath, Wren. We're working out what you just walked into.",
                    maxAlive = 3, spawnInterval = 2.5f, difficulty = 0,
                    steps = new[]
                    {
                        new Step { type = StepType.Kill, count = 8, text = "Eliminate the Meridian patrol" },
                    },
                },
                new Mission
                {
                    title = "Cut the Line",
                    location = "Halden Forest, supply trail  -  09:15",
                    briefing =
                        "Satellite passes show Meridian trucks feeding fuel and ammunition into the forest for three days. " +
                        "Whatever Kingfisher is, it is hungry.\n\n" +
                        "They have staged the supplies in three caches hidden under the canopy. Each one is guarded, and more men will come when the first goes up.\n\n" +
                        "Reach each cache, plant a charge and get clear before it blows. No supplies, no operation.",
                    debrief =
                        "Three columns of smoke are rising over Halden. Meridian's commander broke radio silence to demand a report, " +
                        "and Overwatch finally has a voice to go with the codename: Colonel Dane Ruvik, dishonourably discharged, presumed dead for four years.",
                    radioOnStart = "Three caches, marked on your display. Plant the charge, then move. The blast radius is about seven metres.",
                    radioOnComplete = "All three caches confirmed destroyed. They'll feel that. Head back to camp, Wren.",
                    maxAlive = 4, spawnInterval = 5f, difficulty = 1,
                    steps = new[]
                    {
                        new Step
                        {
                            type = StepType.DestroyCaches, text = "Destroy the supply caches", prompt = "Hold E to plant the charge",
                            points = new[] { new Vector2(-30f, 22f), new Vector2(28f, 26f), new Vector2(24f, -30f) },
                        },
                    },
                },
                new Mission
                {
                    title = "Dead Signal",
                    location = "Halden Forest, Meridian forward post  -  14:30",
                    briefing =
                        "Ruvik is jamming every frequency in the highlands from the old relay, and behind that wall of noise he is moving something out of the country. " +
                        "Overwatch cannot see it and cannot stop it.\n\n" +
                        "Meridian's forward post keeps a field radio loaded with this week's cipher keys. With those keys we can read their traffic and find the relay's weak point.\n\n" +
                        "Get to the radio, copy the keys and bring them back to camp. Expect them to notice the moment you touch it.",
                    debrief =
                        "The keys are uploading. Fragments are already readable: a convoy, a departure window at dawn, and a line that changes everything. " +
                        "\"The pilot is alive. Keep him that way until he gives us the relay's access route.\"",
                    radioOnStart = "The field radio is south-west of you, at their forward post. Go quiet if you can. Go loud if you have to.",
                    radioOnComplete = "Keys received. Good work. Stay sharp, Wren, they know where you sleep now.",
                    maxAlive = 5, spawnInterval = 4.5f, difficulty = 2,
                    steps = new[]
                    {
                        new Step
                        {
                            type = StepType.Interact, text = "Copy the cipher keys from the field radio", prompt = "Hold E to copy the cipher keys",
                            seconds = 5f, points = new[] { new Vector2(-32f, -30f) },
                        },
                        new Step
                        {
                            type = StepType.Reach, text = "Return to camp with the keys", radius = 6f, points = new[] { Camp }, markerLabel = "CAMP",
                            radioOnStart = "You've got them. That alarm is for you. Get back to camp, now!",
                        },
                    },
                },
                new Mission
                {
                    title = "Broken Chain",
                    location = "Meridian holding site, east ravine  -  19:20",
                    briefing =
                        "Captain Elias Brandt flew supplies to the Halden relay for six years. He knows every service road, every blind spot " +
                        "and the one maintenance route that reaches the relay without crossing Ruvik's guns.\n\n" +
                        "Meridian took him alive when they seized the station, and they have been working on him ever since. " +
                        "The decoded traffic puts him at a holding site in the east ravine, under guard.\n\n" +
                        "Get to the site, deal with the guards and cut him loose. Then bring him back to camp. He will stay close to you, so do not leave him behind.",
                    debrief =
                        "Brandt is hurt, hungry and furious, and he has not told Meridian a thing. Over a tin mug of something hot he draws the relay's maintenance route " +
                        "from memory, and marks the one place a man could stand to reach Ruvik. Then he asks for a rifle.",
                    radioOnStart = "The holding site is east of you, marked on your display. Brandt is the mission, Wren. Bring him home breathing.",
                    radioOnComplete = "Brandt is safe at camp. That man just handed us the relay. Outstanding work.",
                    maxAlive = 4, spawnInterval = 5f, difficulty = 2,
                    steps = new[]
                    {
                        new Step
                        {
                            type = StepType.Rescue, text = "Free Captain Brandt from the holding site", prompt = "Hold E to cut the restraints",
                            seconds = 3f, points = new[] { new Vector2(33f, -20f) }, markerLabel = "PRISONER",
                        },
                        new Step
                        {
                            type = StepType.Escort, text = "Escort Captain Brandt back to camp", radius = 6f, points = new[] { Camp }, markerLabel = "CAMP",
                            radioOnStart = "He's free! They'll come for both of you now. Get him to camp, and don't outrun him.",
                        },
                    },
                },
                new Mission
                {
                    title = "Hold the Line",
                    location = "Crash camp, Halden Forest  -  04:10",
                    briefing =
                        "Brandt's route is only useful if Overwatch can time it, and that needs three more minutes of decryption. Ruvik has decided you do not get three minutes.\n\n" +
                        "Every Meridian squad in the forest is converging on the camp. There is no extraction until the decryption is done, and nowhere better to make a stand than behind your own sandbags.\n\n" +
                        "Use the cover. Watch every side. Stay alive until the clock runs out.",
                    debrief =
                        "The cipher is broken. Kingfisher is not a weapon. It is Ruvik, and the relay is his shield: while it jams the highlands, " +
                        "a convoy of stolen guidance systems drives to the coast unseen. The relay switches off if he does.",
                    radioOnStart = "Decryption is running. Three minutes, Wren. They're coming from every direction. Hold that camp.",
                    radioOnComplete = "We're in! Cipher broken. You held. I don't know how, but you held.",
                    maxAlive = 4, spawnInterval = 3f, difficulty = 3,
                    steps = new[]
                    {
                        new Step { type = StepType.Survive, seconds = 180f, text = "Hold the camp until the cipher is broken" },
                    },
                },
                new Mission
                {
                    title = "Kingfisher",
                    location = "Halden relay perimeter  -  06:02",
                    briefing =
                        "Colonel Dane Ruvik is at the relay's north-east perimeter with his personal guard, waiting for the convoy to clear the coast. " +
                        "He controls the jammer from a handset he never puts down.\n\n" +
                        "Take him out and the jamming stops. The moment it does, Overwatch can see the convoy and a strike package is already in the air.\n\n" +
                        "A helicopter will hold at the western clearing for exactly as long as it takes you to get there. This ends today, Wren.",
                    debrief =
                        "The jammer died with the man holding it. Eleven minutes later the convoy was stopped on the coast road with every guidance unit accounted for.\n\n" +
                        "Officially, Task Group Ember was never in Halden Forest. Unofficially, somebody left a bottle on the hangar floor where your helicopter used to park.",
                    radioOnStart = "Ruvik is north-east of your position. He's wearing heavier armour than his men, so make your shots count.",
                    radioOnComplete = "Wheels up. Welcome home, Wren. It's over.",
                    maxAlive = 5, spawnInterval = 4f, difficulty = 4,
                    steps = new[]
                    {
                        new Step { type = StepType.KillCommander, text = "Eliminate Colonel Ruvik", points = new[] { new Vector2(30f, 30f) } },
                        new Step
                        {
                            type = StepType.Reach, text = "Reach the extraction point", radius = 5f, points = new[] { new Vector2(-36f, 0f) }, markerLabel = "EXTRACTION",
                            radioOnStart = "Kingfisher is down! The jamming just dropped. Extraction is at the western clearing. Move!",
                        },
                    },
                },
            };
        }

        private void BuildSurvival()
        {
            survivalMission = new Mission
            {
                title = "Last Stand",
                location = "Crash camp, Halden Forest  -  no extraction",
                briefing =
                    "No story, no extraction, no end. Meridian sends wave after wave at the camp, and every wave is bigger and meaner than the one before.\n\n" +
                    "Between waves you get a short break, fresh ammunition, building materials and a supply crate dropped near the camp. " +
                    "Use the break to build walls, ramps and roofs. Every fifth wave brings a gunship, and bullets from above are stopped by a roof.\n\n" +
                    "Soldiers drop ammunition, medkits and grenades. Heavy soldiers and snipers drop their weapons. The jeep is parked at the camp, and its mounted gun never runs dry.\n\n" +
                    "How many waves can you hold?",
                debrief = "",
                radioOnStart = "Wren, they know where you are and they are not stopping. Dig in. First wave is already moving.",
                radioOnComplete = "",
                maxAlive = 4, spawnInterval = 2.5f, difficulty = 0,
                steps = new[] { new Step { type = StepType.Waves, text = "Survive as many waves as you can" } },
            };
        }

        private void BuildMaze()
        {
            Vector2[] cachePoints = new Vector2[MazeLayout.CacheCells.Length];
            for (int i = 0; i < cachePoints.Length; i++) cachePoints[i] = MazeLayout.CellCentre(MazeLayout.CacheCells[i]);
            mazeMission = new Mission
            {
                title = "The Labyrinth",
                location = "Meridian storage complex, Halden  -  no map, no overwatch eyes",
                briefing =
                    "Meridian keeps its reserve stock in an old storage complex: a maze of concrete corridors with walls too high to see over. " +
                    "Three supply caches are hidden somewhere inside it.\n\n" +
                    "You start in the open room in the middle. Find each cache, plant a charge and get clear before it goes off. " +
                    "When all three are gone, find the way out.\n\n" +
                    "The marker shows the direction, not the route. Expect dead ends, and expect patrols around every corner. " +
                    "Crates and barrels are in the same place every time, so use them to remember your way.\n\n" +
                    "The clock is running. Your best time is kept.",
                debrief =
                    "Three caches gone, and Meridian's reserve stock with them. Whoever designed that place wanted intruders lost and tired.\n\n" +
                    "Run it again to beat your time.",
                radioOnStart = "You're inside, Wren. I can give you a bearing to each cache, but I can't see the walls. You'll have to find the route yourself.",
                radioOnComplete = "You're out. Nice work in there.",
                maxAlive = 4, spawnInterval = 6f, difficulty = 2,
                steps = new[]
                {
                    new Step
                    {
                        type = StepType.DestroyCaches, text = "Find and destroy the three supply caches", prompt = "Hold E to plant the charge",
                        points = cachePoints,
                    },
                    new Step
                    {
                        type = StepType.Reach, text = "Find the way out of the maze", radius = 2.6f,
                        points = new[] { MazeLayout.CellCentre(MazeLayout.ExitCell) }, markerLabel = "EXIT",
                        radioOnStart = "That's all three. The way out is in the north-east corner. Go!",
                    },
                },
            };
        }

        private void BuildHighlands()
        {
            highlandsMission = new Mission
            {
                title = "Open Ground",
                location = "Halden coast: a square kilometre of hills, town and shore  -  14:30",
                briefing =
                    "Meridian has moved its fuel and ammunition out of the forest and onto the open highlands, where nobody can walk up on it unseen. " +
                    "The stock is split between three caches, hundreds of metres apart, with patrols moving between them.\n\n" +
                    "First reach the survey post to the south-east and copy the patrol schedule from the radio there. " +
                    "Then destroy all three caches, and get to the pickup in the town square, far to the west.\n\n" +
                    "The sea is to the east, and Meridian's ships are anchored off the shore: a freighter bringing the stock in, with a warship and patrol boats to guard it. " +
                    "Walk into deep water and you swim. Swim to a patrol boat and press F to take it, or press E beside a big ship to climb aboard.\n\n" +
                    "Meridian flies armed drones over the open ground. They are easy to bring down, but they will find you first.\n\n" +
                    "A captured helicopter stands beside the start: press F to fly it. Its nose follows your mouse; Space climbs, C descends, left mouse fires the cannon and R fires rockets. Land before you get out.\n\n" +
                    "It is too far to walk under fire. The jeep is parked beside you: press F to get in, drive with W A S D, " +
                    "and press X to swap to the mounted gun. Trees stand in groups, so use them for cover when you stop.",
                debrief =
                    "Three columns of smoke over the highlands, and Meridian's reserve is gone. They will have to come back into the forest for supplies now.\n\n" +
                    "That is where we want them.",
                radioOnStart = "Wide open country, Wren. Take the jeep, keep moving, and don't stop in the open.",
                radioOnComplete = "Pickup confirmed. That was a long drive. Good work.",
                maxAlive = 5, spawnInterval = 5f, difficulty = 3,
                steps = new[]
                {
                    new Step
                    {
                        type = StepType.Interact, text = "Drive to the survey post and copy the patrol schedule", seconds = 3f,
                        prompt = "Hold E to copy the patrol schedule", points = new[] { new Vector2(120f, -90f) },
                    },
                    new Step
                    {
                        type = StepType.DestroyCaches, text = "Destroy the three supply caches", prompt = "Hold E to plant the charge",
                        points = new[] { new Vector2(110f, 65f), new Vector2(-50f, 145f), new Vector2(-125f, 55f) },
                        radioOnStart = "Schedule copied. Three caches, marked for you. Heads up: they have put a gunship in the air. Shoot it down or keep moving.",
                    },
                    new Step
                    {
                        type = StepType.Reach, text = "Get to the pickup in the town square", radius = 9f, points = new[] { new Vector2(-300f, 110f) }, markerLabel = "PICKUP",
                        radioOnStart = "All three are burning. Pickup is in the town, three hundred metres west past the village. Drive or fly, but go!",
                    },
                },
            };
        }

        private static string Clock(float time)
        {
            int seconds = Mathf.RoundToInt(time);
            return (seconds / 60) + ":" + (seconds % 60).ToString("00");
        }

        // ---------- Lifecycle ----------

        private void Awake()
        {
            Instance = this;
            BuildCampaign();
            BuildSurvival();
            BuildMaze();
            BuildHighlands();
            bestMazeTime = PlayerPrefs.GetFloat(BestMazeKey, 0f);
            bestWave = PlayerPrefs.GetInt(BestWaveKey, 0);
            completedMissions = Mathf.Clamp(PlayerPrefs.GetInt(ProgressKey, 0), 0, missions.Length);
        }

        private void Start()
        {
            SetView(View.MainMenu);
        }

        /// <summary>Height of the forest floor at a map position.</summary>
        public static float GroundHeight(float x, float z)
        {
            // From well above the highest mountain, so high ground is found too.
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(x, 500f, z), Vector3.down, 700f, ~0, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
                if (hit.collider.name == "Ground") return hit.point.y;
            return 0f;
        }

        private static Vector3 OnGround(Vector2 point)
        {
            return new Vector3(point.x, GroundHeight(point.x, point.y), point.y);
        }

        private void SetView(View next)
        {
            view = next;
            if (next == View.MainMenu && MapManager.Instance != null && MapManager.Instance.Current >= MapManager.Maze)
                MapManager.Instance.Select(MapManager.Forest);
            bool inGame = next == View.Playing || next == View.Paused || next == View.Failed || next == View.Complete
                || next == View.MultiplayerMatch || (next == View.Multiplayer && MultiplayerManager.InMatch);
            Time.timeScale = next == View.Paused ? 0f : 1f;

            Camera playerCamera = PlayerController.Instance != null && PlayerController.Instance.cameraPivot != null
                ? PlayerController.Instance.cameraPivot.GetComponent<Camera>() : null;
            if (playerCamera != null) playerCamera.enabled = inGame;
            if (menuCamera != null) menuCamera.enabled = !inGame;

            GameManager.LockCursor(next == View.Playing || next == View.MultiplayerMatch);
            if (GameAudio.Instance != null) GameAudio.Instance.SetMenuMusic(next != View.Playing && next != View.Paused && next != View.MultiplayerMatch && !inGame);
        }

        /// <summary>Hands the screen to the multiplayer menus (inMatch = false) or to live multiplayer play (inMatch = true).</summary>
        public void ShowMultiplayer(bool inMatch)
        {
            if (view == View.Playing || view == View.Paused || view == View.Failed || view == View.Complete) ClearMission();
            SetView(inMatch ? View.MultiplayerMatch : View.Multiplayer);
        }

        public void ShowMainMenu()
        {
            SetView(View.MainMenu);
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;

            // Slow orbit of the menu camera around the camp.
            if (menuCamera != null && menuCamera.enabled)
            {
                menuAngle += Time.unscaledDeltaTime * 4f;
                float radians = menuAngle * Mathf.Deg2Rad;
                Vector3 centre = new Vector3(0f, GroundHeight(0f, 0f) + 1.6f, 0f);
                menuCamera.transform.position = centre + new Vector3(Mathf.Cos(radians) * 17f, 3.2f, Mathf.Sin(radians) * 17f);
                menuCamera.transform.LookAt(centre + Vector3.up * 0.6f);
            }

            if (view == View.Paused)
            {
                if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) SetView(View.Playing);
                return;
            }
            if (view != View.Playing) return;

            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                SetView(View.Paused);
                return;
            }

            UpdateRadio();

            GameManager game = GameManager.Instance;
            if (game != null && game.IsGameOver)
            {
                if (failAt < 0f) failAt = Time.time + 1.6f;
                if (Time.time >= failAt)
                {
                    missionDuration = Time.time - missionStartTime;
                    if (EnemySpawner.Instance != null) EnemySpawner.Instance.StopSpawning();
                    SetView(View.Failed);
                }
                return;
            }

            UpdateCaches();
            UpdateStep(keyboard);
        }

        // ---------- Mission flow ----------

        private void StartMission(int index)
        {
            ClearMission();
            if (MapManager.Instance != null) MapManager.Instance.Select(highlands ? MapManager.Highlands : maze ? MapManager.Maze : survival ? survivalMap : MapManager.Forest);
            if (EnemySpawner.Instance != null)
            {
                EnemySpawner.Instance.aroundPlayer = highlands;
                // Land only: from the mountains in the west to the shore in the east.
                EnemySpawner.Instance.playArea = new Rect(-580f, -250f, 720f, 840f);
            }
            newMazeRecord = false;
            missionIndex = Mathf.Clamp(index, 0, missions.Length - 1);
            stepIndex = 0;
            failAt = -1f;
            missionStartTime = Time.time;
            radioQueue.Clear();
            radioLine = "";

            if (GameManager.Instance != null) GameManager.Instance.ResetForMission();
            Vehicle.ResetAll();
            if (Killstreaks.Instance != null) Killstreaks.Instance.ResetStreak();
            if (PlayerController.Instance != null) PlayerController.Instance.ResetToSpawn();
            if (WeaponController.Instance != null) WeaponController.Instance.ResetAll();

            Mission mission = Active;
            SetView(View.Playing);
            SetAtmosphere(mission);
            if (LootManager.Instance != null) LootManager.Instance.SpawnCrates(maze ? 4 : survival ? 3 : 5);
            if (survival)
            {
                wave = 0;
                waveRunning = false;
                newRecord = false;
                waveGunship = null;
                nextWaveAt = Time.time + 8f;
            }
            else if (EnemySpawner.Instance != null)
            {
                EnemySpawner.Instance.Begin(-1, mission.maxAlive, mission.spawnInterval, mission.difficulty);
                // Drones patrol the open highlands and the hardest campaign missions; never the maze, where there is no room to fly.
                EnemySpawner.Instance.MaxDrones = highlands ? 2 : maze ? 0 : mission.difficulty >= 4 ? 1 : 0;
            }
            Say(mission.radioOnStart);
            BeginStep();
        }

        /// <summary>Weather of each campaign mission, in order. The hour comes from the mission's own briefing line.</summary>
        private static readonly Atmosphere.Weather[] CampaignWeather =
        {
            Atmosphere.Weather.Clear, Atmosphere.Weather.Clear, Atmosphere.Weather.Overcast,
            Atmosphere.Weather.Rain, Atmosphere.Weather.Storm, Atmosphere.Weather.Fog,
        };

        /// <summary>Time of day and weather for the mission that is starting.</summary>
        private void SetAtmosphere(Mission mission)
        {
            Atmosphere atmosphere = Atmosphere.Instance;
            if (atmosphere == null) return;
            // The maze is a timed run, so it always has the same plain daylight.
            if (maze) atmosphere.ResetToDefault();
            else if (highlands) atmosphere.Begin(HourIn(mission.location, 14.5f), Atmosphere.Weather.Clear, 0.5f, true);
            else if (survival) atmosphere.Begin(17f, Atmosphere.Weather.Clear, 1f, true);
            else atmosphere.Begin(HourIn(mission.location, 10f), CampaignWeather[missionIndex % CampaignWeather.Length], 1f, false);
        }

        /// <summary>Reads a time such as "19:20" out of a line of text; returns the fallback if there is none.</summary>
        private static float HourIn(string text, float fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            for (int i = 2; i + 2 < text.Length; i++)
            {
                if (text[i] != ':' || !char.IsDigit(text[i - 2]) || !char.IsDigit(text[i - 1]) || !char.IsDigit(text[i + 1]) || !char.IsDigit(text[i + 2])) continue;
                int hours = (text[i - 2] - '0') * 10 + (text[i - 1] - '0');
                int minutes = (text[i + 1] - '0') * 10 + (text[i + 2] - '0');
                if (hours < 24 && minutes < 60) return hours + minutes / 60f;
            }
            return fallback;
        }

        private void ClearMission()
        {
            if (EnemySpawner.Instance != null) EnemySpawner.Instance.ClearEnemies();
            foreach (GameObject item in missionObjects)
                if (item != null) Destroy(item);
            missionObjects.Clear();
            caches.Clear();
            commander = null;
            radioObject = null;
            prisoner = null;
            hasMarker = false;
            holdProgress = 0f;
            activePrompt = "";
            if (beacon != null) beacon.gameObject.SetActive(false);
            foreach (Grenade grenade in FindObjectsByType<Grenade>()) Destroy(grenade.gameObject);
            BuildController.ClearAll();
            LootManager.ClearAll();
            Vehicle.ResetAll();
            Boat.ResetAll();
            Chopper.ResetAll();
            if (Killstreaks.Instance != null) Killstreaks.Instance.ResetStreak();
            foreach (Rocket rocket in FindObjectsByType<Rocket>()) Destroy(rocket.gameObject);
            waveGunship = null;
        }

        private void BeginStep()
        {
            Step step = Active.steps[stepIndex];
            stepStartKills = GameManager.Instance != null ? GameManager.Instance.Kills : 0;
            holdProgress = 0f;
            activePrompt = "";
            objectiveFlashUntil = Time.time + 3f;
            Say(step.radioOnStart);

            EnemySpawner spawner = EnemySpawner.Instance;
            // On the highlands, the run to the pickup is made under a gunship.
            if (highlands && step.type == StepType.DestroyCaches && spawner != null && Helicopter.Active == null) spawner.SpawnHelicopter(900f);
            switch (step.type)
            {
                case StepType.DestroyCaches:
                    foreach (Vector2 point in step.points)
                    {
                        Vector3 position = OnGround(point);
                        GameObject cacheObject = cachePrefab != null
                            ? Instantiate(cachePrefab, position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f))
                            : GameObject.CreatePrimitive(PrimitiveType.Cube);
                        cacheObject.transform.position = position;
                        missionObjects.Add(cacheObject);
                        caches.Add(new Cache { gameObject = cacheObject, position = position });
                        if (spawner != null) { spawner.SpawnAt(position, 7f, false); spawner.SpawnAt(position, 7f, false); }
                    }
                    break;

                case StepType.Interact:
                {
                    Vector3 position = OnGround(step.points[0]);
                    radioObject = radioPrefab != null ? Instantiate(radioPrefab, position, Quaternion.Euler(0f, 40f, 0f)) : GameObject.CreatePrimitive(PrimitiveType.Cube);
                    radioObject.transform.position = position;
                    missionObjects.Add(radioObject);
                    if (spawner != null) for (int i = 0; i < 3; i++) spawner.SpawnAt(position, 8f, false);
                    break;
                }

                case StepType.Survive:
                    surviveRemaining = step.seconds;
                    break;

                case StepType.Rescue:
                {
                    Vector3 position = OnGround(step.points[0]);
                    if (UnityEngine.AI.NavMesh.SamplePosition(position, out UnityEngine.AI.NavMeshHit navHit, 6f, UnityEngine.AI.NavMesh.AllAreas))
                        position = navHit.position;
                    if (prisonerPrefab != null)
                    {
                        GameObject prisonerObject = Instantiate(prisonerPrefab, position, Quaternion.Euler(0f, 200f, 0f));
                        missionObjects.Add(prisonerObject);
                        prisoner = prisonerObject.GetComponent<Prisoner>();
                    }
                    if (spawner != null) for (int i = 0; i < 4; i++) spawner.SpawnAt(position, 9f, false);
                    break;
                }

                case StepType.KillCommander:
                {
                    Vector3 position = OnGround(step.points[0]);
                    if (spawner != null)
                    {
                        commander = spawner.SpawnAt(position, 4f, true);
                        for (int i = 0; i < 4; i++) spawner.SpawnAt(position, 9f, false);
                    }
                    break;
                }
            }
        }

        private void UpdateStep(Keyboard keyboard)
        {
            Mission mission = Active;
            Step step = mission.steps[stepIndex];
            PlayerController player = PlayerController.Instance;
            Vector3 playerPosition = player != null ? player.transform.position : Vector3.zero;
            bool holding = keyboard != null && keyboard.eKey.isPressed;
            bool done = false;
            hasMarker = false;
            activePrompt = "";

            switch (step.type)
            {
                case StepType.Kill:
                    done = GameManager.Instance.Kills - stepStartKills >= step.count;
                    break;

                case StepType.DestroyCaches:
                {
                    Cache nearest = null;
                    float nearestDistance = float.MaxValue;
                    int destroyed = 0;
                    foreach (Cache cache in caches)
                    {
                        if (cache.destroyed) { destroyed++; continue; }
                        if (cache.planted) continue;
                        float distance = Flat(cache.position, playerPosition);
                        if (distance < nearestDistance) { nearestDistance = distance; nearest = cache; }
                    }
                    done = destroyed >= caches.Count;
                    if (nearest != null)
                    {
                        SetMarker(nearest.position + Vector3.up * 1.4f, "CACHE");
                        if (nearestDistance < 3.6f)
                        {
                            activePrompt = step.prompt;
                            if (Hold(holding, 2.5f))
                            {
                                nearest.planted = true;
                                nearest.detonateAt = Time.time + 4f;
                                Say("Charge set. Four seconds. Get clear!");
                            }
                        }
                        else holdProgress = 0f;
                    }
                    break;
                }

                case StepType.Interact:
                {
                    Vector3 position = radioObject != null ? radioObject.transform.position : OnGround(step.points[0]);
                    SetMarker(position + Vector3.up * 1.3f, "FIELD RADIO");
                    if (Flat(position, playerPosition) < 3.4f)
                    {
                        activePrompt = step.prompt;
                        done = Hold(holding, step.seconds);
                    }
                    else holdProgress = 0f;
                    break;
                }

                case StepType.Reach:
                {
                    Vector3 position = OnGround(step.points[0]);
                    SetMarker(position + Vector3.up * 1.5f, string.IsNullOrEmpty(step.markerLabel) ? "OBJECTIVE" : step.markerLabel);
                    done = Flat(position, playerPosition) <= step.radius;
                    break;
                }

                case StepType.Rescue:
                {
                    Vector3 position = prisoner != null ? prisoner.transform.position : OnGround(step.points[0]);
                    SetMarker(position + Vector3.up * 1.6f, step.markerLabel);
                    if (prisoner == null) { done = true; break; }
                    if (Flat(position, playerPosition) < 3.2f)
                    {
                        activePrompt = step.prompt;
                        if (Hold(holding, step.seconds))
                        {
                            prisoner.Free();
                            done = true;
                        }
                    }
                    else holdProgress = 0f;
                    break;
                }

                case StepType.Escort:
                {
                    Vector3 position = OnGround(step.points[0]);
                    SetMarker(position + Vector3.up * 1.5f, step.markerLabel);
                    bool playerThere = Flat(position, playerPosition) <= step.radius;
                    bool prisonerThere = prisoner == null || Flat(position, prisoner.transform.position) <= step.radius + 4f;
                    done = playerThere && prisonerThere;
                    break;
                }

                case StepType.Survive:
                    surviveRemaining -= Time.deltaTime;
                    // The assault grows as the clock runs down.
                    if (EnemySpawner.Instance != null)
                        EnemySpawner.Instance.MaxAlive = mission.maxAlive + Mathf.FloorToInt((step.seconds - surviveRemaining) / 45f);
                    done = surviveRemaining <= 0f;
                    break;

                case StepType.Waves:
                    UpdateWaves();
                    break;

                case StepType.KillCommander:
                    if (commander != null && !commander.IsDead) SetMarker(commander.transform.position + Vector3.up * 2.1f, "RUVIK");
                    done = commander == null || commander.IsDead;
                    break;
            }

            if (beacon != null) beacon.gameObject.SetActive(hasMarker);
            if (hasMarker)
            {
                if (beacon == null) CreateBeacon();
                if (beacon != null) beacon.position = new Vector3(markerPosition.x, GroundHeight(markerPosition.x, markerPosition.z) + 15f, markerPosition.z);
            }

            if (done) CompleteStep();
        }

        // ---------- Survival waves ----------

        private void UpdateWaves()
        {
            EnemySpawner spawner = EnemySpawner.Instance;
            GameManager game = GameManager.Instance;
            if (spawner == null || game == null) return;

            if (!waveRunning)
            {
                if (Time.time < nextWaveAt) return;
                wave++;
                waveRunning = true;
                waveSize = Mathf.Min(42, 5 + wave * 3);
                waveStartKills = game.Kills;
                int alive = Mathf.Min(8, 3 + wave / 2);
                float interval = Mathf.Max(0.9f, 2.6f - wave * 0.15f);
                spawner.Begin(waveSize, alive, interval, Mathf.Min(8, wave / 2));
                spawner.MaxDrones = wave >= 3 ? Mathf.Min(3, wave / 3) : 0;
                game.ShowBanner("WAVE " + wave);
                Effects.Play2D(Effects.KillClip, 0.6f, 0.6f);

                if (wave % 5 == 0 || wave == 3)
                {
                    waveGunship = spawner.SpawnHelicopter(900f + wave * 100f);
                    Say("Gunship inbound! Get a roof over your head, or get on the jeep's gun and bring it down.");
                }
                else if (wave == 4) Say("They are sending heavier men now. Aim for the head, and take what they drop.");
                else if (wave == 6) Say("Snipers in the trees. Watch for the red beam and keep moving.");
                return;
            }

            bool gunshipDown = waveGunship == null || waveGunship.IsDead;
            if (!spawner.Finished || Enemy.All.Count > 0 || Drone.All.Count > 0 || !gunshipDown) return;

            // Wave cleared: rewards and a short break.
            waveRunning = false;
            waveGunship = null;
            nextWaveAt = Time.time + 14f;
            if (wave > bestWave)
            {
                bestWave = wave;
                newRecord = true;
                PlayerPrefs.SetInt(BestWaveKey, bestWave);
                PlayerPrefs.Save();
            }
            game.ShowBanner("WAVE " + wave + " CLEARED");
            Progression.Add(25 * wave);
            Progression.Save();
            if (WeaponController.Instance != null)
            {
                WeaponController.Instance.RefillReserve(0.35f);
                if (wave % 2 == 0) WeaponController.Instance.AddGrenade();
            }
            if (BuildController.Instance != null) BuildController.Instance.AddMaterials(40);
            if (LootManager.Instance != null)
            {
                Vector3 camp = OnGround(Camp);
                float angle = Random.Range(0f, Mathf.PI * 2f);
                Vector3 dropSpot = camp + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 12f;
                if (Killstreaks.Instance == null || !Killstreaks.Instance.DropSupplies(dropSpot)) LootManager.Instance.SpawnCrate(dropSpot, 4f);
            }
            if (wave == 1) Say("Good. That was the easy one. Supply crate dropped near the camp. Build something before the next wave.");
        }

        private bool Hold(bool holding, float seconds)
        {
            holdProgress = holding ? holdProgress + Time.deltaTime / Mathf.Max(0.1f, seconds) : Mathf.Max(0f, holdProgress - Time.deltaTime * 2f);
            if (holdProgress < 1f) return false;
            holdProgress = 0f;
            Effects.Play2D(Effects.KillClip, 0.6f);
            return true;
        }

        private void UpdateCaches()
        {
            foreach (Cache cache in caches)
            {
                if (!cache.planted || cache.destroyed || Time.time < cache.detonateAt) continue;
                cache.destroyed = true;
                Vector3 centre = cache.position + Vector3.up * 0.6f;
                const float radius = 7f;

                foreach (Enemy enemy in Enemy.All.ToArray())
                {
                    if (enemy == null || enemy.IsDead) continue;
                    float distance = Vector3.Distance(centre, enemy.transform.position + Vector3.up);
                    if (distance < radius) enemy.TakeDamage(220f * (1f - distance / radius), (enemy.transform.position - centre).normalized, false);
                }
                PlayerController player = PlayerController.Instance;
                if (player != null && GameManager.Instance != null)
                {
                    float distance = Vector3.Distance(centre, player.AimPoint);
                    if (distance < radius) GameManager.Instance.DamagePlayer(80f * (1f - distance / radius), centre);
                }

                Effects.Explosion(centre, radius * 1.3f);
                if (cache.gameObject != null) Destroy(cache.gameObject);
                if (GameManager.Instance != null) GameManager.Instance.ShowBanner("CACHE DESTROYED");
            }
        }

        private void CompleteStep()
        {
            Mission mission = Active;
            if (radioObject != null && mission.steps[stepIndex].type == StepType.Interact) radioObject = null;

            stepIndex++;
            if (stepIndex < mission.steps.Length)
            {
                if (GameManager.Instance != null) GameManager.Instance.ShowBanner("OBJECTIVE UPDATED");
                BeginStep();
                return;
            }

            // Mission complete.
            stepIndex = mission.steps.Length - 1;
            missionDuration = Time.time - missionStartTime;
            if (EnemySpawner.Instance != null) EnemySpawner.Instance.StopSpawning();
            Progression.Add(highlands ? 350 : maze ? 250 : 150 + 50 * missionIndex);
            Progression.Save();
            if (highlands) { }
            else if (maze)
            {
                if (bestMazeTime <= 0f || missionDuration < bestMazeTime)
                {
                    bestMazeTime = missionDuration;
                    newMazeRecord = true;
                    PlayerPrefs.SetFloat(BestMazeKey, bestMazeTime);
                    PlayerPrefs.Save();
                }
            }
            else if (missionIndex + 1 > completedMissions)
            {
                completedMissions = missionIndex + 1;
                PlayerPrefs.SetInt(ProgressKey, completedMissions);
                PlayerPrefs.Save();
            }
            hasMarker = false;
            if (beacon != null) beacon.gameObject.SetActive(false);
            radioLine = "";
            SetView(View.Complete);
        }

        private void SetMarker(Vector3 position, string label)
        {
            hasMarker = true;
            markerPosition = position;
            markerLabel = label;
        }

        private void CreateBeacon()
        {
            GameObject beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(beam.GetComponent<Collider>());
            beam.name = "Objective Beacon";
            beam.transform.localScale = new Vector3(0.5f, 15f, 0.5f);
            Renderer beamRenderer = beam.GetComponent<Renderer>();
            if (beaconMaterial != null) beamRenderer.sharedMaterial = beaconMaterial;
            beamRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            beacon = beam.transform;
        }

        private static float Flat(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        // ---------- Radio subtitles ----------

        private void Say(string line)
        {
            if (!string.IsNullOrEmpty(line)) radioQueue.Enqueue(line);
        }

        private void UpdateRadio()
        {
            if (Time.time < radioUntil || radioQueue.Count == 0)
            {
                if (Time.time >= radioUntil) radioLine = "";
                return;
            }
            radioLine = radioQueue.Dequeue();
            radioUntil = Time.time + Mathf.Clamp(radioLine.Length * 0.065f, 3.5f, 9f);
            Effects.Play2D(Effects.ClickClip, 0.5f);
        }

        // ---------- GUI ----------

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            white = Texture2D.whiteTexture;

            titleStyle = new GUIStyle(GUI.skin.label) { font = titleFont, fontSize = 96, wordWrap = false };
            titleStyle.normal.textColor = Color.white;
            headingStyle = new GUIStyle(titleStyle) { fontSize = 54 };
            bodyStyle = new GUIStyle(GUI.skin.label) { font = bodyFont, fontSize = 30, wordWrap = true, richText = true };
            bodyStyle.normal.textColor = new Color(0.9f, 0.9f, 0.88f);
            smallStyle = new GUIStyle(bodyStyle) { fontSize = 24, wordWrap = false };
            buttonStyle = new GUIStyle(bodyStyle) { fontSize = 38, wordWrap = false, alignment = TextAnchor.MiddleLeft };
            centreStyle = new GUIStyle(bodyStyle) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            centreTitleStyle = new GUIStyle(headingStyle) { alignment = TextAnchor.MiddleCenter };
        }

        private void Fill(Rect rect, Color colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(rect, white);
            GUI.color = previous;
        }

        private void Text(Rect rect, string text, GUIStyle style, Color colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.Label(rect, text, style);
            GUI.color = previous;
        }

        /// <summary>Menu button with a hover highlight. Returns true when clicked.</summary>
        private bool Button(Rect rect, string label, bool enabled = true)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            Fill(rect, hover ? new Color(Accent.r, Accent.g, Accent.b, 0.92f) : new Color(1f, 1f, 1f, enabled ? 0.07f : 0.03f));
            Fill(new Rect(rect.x, rect.y, 6f, rect.height), enabled ? Accent : new Color(1f, 1f, 1f, 0.2f));
            Text(new Rect(rect.x + 28f, rect.y, rect.width - 40f, rect.height), label, buttonStyle,
                !enabled ? new Color(1f, 1f, 1f, 0.35f) : hover ? new Color(0.08f, 0.08f, 0.08f) : Color.white);
            if (!enabled) return false;
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                Effects.Play2D(Effects.ClickClip, 0.6f);
                return true;
            }
            return false;
        }

        /// <summary>Dark panel that fades out to the right, so the forest shows behind the menu.</summary>
        private void SidePanel(float width)
        {
            Fill(new Rect(0, 0, width, 1080f), new Color(0.03f, 0.04f, 0.04f, 0.86f));
            const int strips = 24;
            for (int i = 0; i < strips; i++)
                Fill(new Rect(width + i * 14f, 0, 14f, 1080f), new Color(0.03f, 0.04f, 0.04f, 0.86f * (1f - (i + 1f) / strips)));
            Fill(new Rect(0, 0, uiWidth, 1080f), new Color(0f, 0f, 0f, 0.18f));
        }

        private void OnGUI()
        {
            if (SettingsMenu.IsOpen) return;
            EnsureStyles();
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            uiWidth = Screen.width / scale;

            switch (view)
            {
                case View.MainMenu: DrawMainMenu(); break;
                case View.Missions: DrawMissions(); break;
                case View.Controls: DrawControls(); break;
                case View.Briefing: DrawBriefing(); break;
                case View.Playing: DrawMissionHud(scale); break;
                case View.Paused: DrawPaused(); break;
                case View.Complete: DrawComplete(); break;
                case View.Failed: DrawFailed(); break;
                case View.Ending: DrawEnding(); break;
            }
            GUI.matrix = Matrix4x4.identity;
        }

        private void DrawMainMenu()
        {
            SidePanel(820f);
            Text(new Rect(90, 120, 800, 36), "TASK GROUP EMBER  //  HALDEN FOREST", smallStyle, Accent);
            Text(new Rect(86, 160, 900, 110), "KINGFISHER", titleStyle, Color.white);
            Text(new Rect(90, 262, 900, 70), "PROTOCOL", headingStyle, Accent);
            Text(new Rect(90, 345, 640, 90),
                "Your helicopter is down. Your team is gone. A private army owns the forest, and only you know it.",
                new GUIStyle(bodyStyle) { fontSize = 26 }, new Color(0.8f, 0.8f, 0.78f));

            float y = 420f;
            const float row = 57f, height = 51f;
            bool hasProgress = completedMissions > 0 && completedMissions < missions.Length;
            if (hasProgress)
            {
                if (Button(new Rect(90, y, 560, height), "CONTINUE   -   MISSION " + (completedMissions + 1))) OpenBriefing(completedMissions);
                y += row;
            }
            if (Button(new Rect(90, y, 560, height), completedMissions > 0 ? "NEW CAMPAIGN" : "START CAMPAIGN"))
            {
                completedMissions = 0;
                PlayerPrefs.SetInt(ProgressKey, 0);
                OpenBriefing(0);
            }
            y += row;
            if (Button(new Rect(90, y, 560, height), "MISSIONS")) SetView(View.Missions);
            y += row;
            if (Button(new Rect(90, y, 560, height), bestWave > 0 ? "SURVIVAL   -   BEST: WAVE " + bestWave : "SURVIVAL   -   ENDLESS WAVES"))
            {
                survival = true;
                maze = false;
                highlands = false;
                SetView(View.Briefing);
            }
            y += row;
            if (Button(new Rect(90, y, 560, height), bestMazeTime > 0f ? "MAZE RUN   -   BEST: " + Clock(bestMazeTime) : "MAZE RUN   -   THE LABYRINTH"))
            {
                survival = false;
                maze = true;
                highlands = false;
                SetView(View.Briefing);
            }
            y += row;
            if (Button(new Rect(90, y, 560, height), "HIGHLANDS   -   OPEN GROUND"))
            {
                survival = false;
                maze = false;
                highlands = true;
                SetView(View.Briefing);
            }
            y += row;
            if (Button(new Rect(90, y, 560, height), "MULTIPLAYER   -   3 v 3") && MultiplayerManager.Instance != null) MultiplayerManager.Instance.Open();
            y += row;
            if (Button(new Rect(90, y, 560, height), "SETTINGS")) SettingsMenu.Open();
            y += row;
            if (Button(new Rect(90, y, 560, height), "CONTROLS")) SetView(View.Controls);
            y += row;
            if (Button(new Rect(90, y, 560, height), "QUIT"))
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }

            DrawLevelPanel();
            Text(new Rect(90, 1010, 1200, 30), "Campaign progress: " + completedMissions + " / " + missions.Length + " missions",
                smallStyle, new Color(1f, 1f, 1f, 0.55f));
            Text(new Rect(uiWidth - 900, 1010, 880, 30), "Assets: Poly Haven (CC0), Microsoft Rocketbox (MIT), Quaternius (CC0), Google Fonts (OFL)",
                new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleRight, fontSize = 20 }, new Color(1f, 1f, 1f, 0.45f));
        }

        /// <summary>Player level, experience bar and the next unlocks, at the right of the home page.</summary>
        private void DrawLevelPanel()
        {
            float x = uiWidth - 520f;
            int level = Progression.Level;
            Fill(new Rect(x, 110, 460, 330), new Color(0.03f, 0.04f, 0.04f, 0.72f));
            Fill(new Rect(x, 110, 6, 330), Accent);
            Text(new Rect(x + 26, 120, 420, 30), "SERVICE RECORD", smallStyle, Accent);
            Text(new Rect(x + 26, 148, 420, 60), "LEVEL " + level, headingStyle, Color.white);
            Fill(new Rect(x + 26, 216, 408, 8), new Color(1f, 1f, 1f, 0.18f));
            Fill(new Rect(x + 26, 216, 408f * Progression.LevelProgress, 8), Accent);
            string xpLine = level >= Progression.MaxLevel
                ? "Maximum level reached"
                : Progression.XP + " / " + Progression.XpForLevel(level + 1) + " XP";
            Text(new Rect(x + 26, 228, 420, 30), xpLine, smallStyle, new Color(1f, 1f, 1f, 0.6f));

            Text(new Rect(x + 26, 268, 420, 28), "NEXT UNLOCKS", smallStyle, Accent);
            GUIStyle lineStyle = new GUIStyle(smallStyle) { fontSize = 21 };
            int shown = 0;
            for (int next = level + 1; next <= Progression.MaxLevel && shown < 4; next++)
            {
                string unlock = Progression.UnlockAt(next);
                if (unlock.Length == 0) continue;
                Text(new Rect(x + 26, 298 + shown * 32, 430, 30), "Lv " + next + "   " + unlock, lineStyle, new Color(1f, 1f, 1f, 0.85f));
                shown++;
            }
            if (shown == 0) Text(new Rect(x + 26, 298, 430, 30), "Everything is unlocked", lineStyle, new Color(1f, 1f, 1f, 0.85f));
        }

        private void OpenBriefing(int index)
        {
            survival = false;
            maze = false;
            highlands = false;
            missionIndex = Mathf.Clamp(index, 0, missions.Length - 1);
            SetView(View.Briefing);
        }

        private void DrawMissions()
        {
            SidePanel(1100f);
            Text(new Rect(90, 80, 900, 36), GameTitle, smallStyle, Accent);
            Text(new Rect(86, 115, 900, 80), "MISSIONS", headingStyle, Color.white);

            for (int i = 0; i < missions.Length; i++)
            {
                bool unlocked = i <= completedMissions;
                bool complete = i < completedMissions;
                Rect row = new Rect(90, 230 + i * 130, 940, 112);
                bool hover = unlocked && row.Contains(Event.current.mousePosition);
                Fill(row, hover ? new Color(Accent.r, Accent.g, Accent.b, 0.25f) : new Color(1f, 1f, 1f, 0.06f));
                Fill(new Rect(row.x, row.y, 6, row.height), complete ? new Color(0.45f, 0.85f, 0.45f) : unlocked ? Accent : new Color(1f, 1f, 1f, 0.2f));
                Text(new Rect(row.x + 30, row.y + 8, 140, 96), (i + 1).ToString("00"), headingStyle, unlocked ? Color.white : new Color(1f, 1f, 1f, 0.3f));
                Text(new Rect(row.x + 150, row.y + 12, 560, 46), missions[i].title.ToUpper(), buttonStyle, unlocked ? Color.white : new Color(1f, 1f, 1f, 0.3f));
                Text(new Rect(row.x + 150, row.y + 62, 700, 34), unlocked ? missions[i].location : "Complete the previous mission to unlock", smallStyle,
                    new Color(1f, 1f, 1f, unlocked ? 0.6f : 0.3f));
                Text(new Rect(row.x + 700, row.y + 36, 220, 40), complete ? "COMPLETE" : unlocked ? "AVAILABLE" : "LOCKED",
                    new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleRight },
                    complete ? new Color(0.45f, 0.85f, 0.45f) : unlocked ? Accent : new Color(1f, 1f, 1f, 0.3f));
                if (unlocked && GUI.Button(row, GUIContent.none, GUIStyle.none))
                {
                    Effects.Play2D(Effects.ClickClip, 0.6f);
                    OpenBriefing(i);
                }
            }

            if (Button(new Rect(90, 930, 360, 70), "BACK")) SetView(View.MainMenu);
        }

        private void DrawControls()
        {
            SidePanel(1000f);
            Text(new Rect(90, 80, 900, 36), GameTitle, smallStyle, Accent);
            Text(new Rect(86, 115, 900, 80), "CONTROLS", headingStyle, Color.white);

            string[,] rows =
            {
                { "Move / look", "W  A  S  D  /  mouse" }, { "Build wall, floor, ramp", "Q, then 1 / 2 / 3 and left click" }, { "Fire", "Left mouse button" }, { "Aim down sights", "Right mouse button (hold)" },
                { "Reload", "R" }, { "Switch weapon", "1 - 5  /  mouse wheel" }, { "Melee strike", "V" }, { "Fit / remove scope", "T" }, { "Flashlight / night vision", "L  /  N" }, { "Use killstreak reward", "H" }, { "Grenade", "G  (hold to aim, release)" }, { "Interact / plant charge", "E (hold)" },
                { "Open crate / enter jeep / take boat", "F" }, { "Climb aboard a ship (from the water)", "E" }, { "Jeep: swap seat / brake", "X  /  Space" },
                { "Sprint / swim faster", "Left Shift" }, { "Swim: dive / come up", "C  /  Space" }, { "Helicopter: steer / up / down", "Mouse  /  Space  /  C" }, { "Helicopter: cannon / rocket / sight", "Left mouse  /  R  /  right mouse" }, { "Crouch", "C or Left Ctrl (hold)" }, { "Jump", "Space" }, { "Pause", "Esc" },
            };
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                float y = 190 + i * (720f / rows.GetLength(0));
                Fill(new Rect(90, y + 42, 840, 1), new Color(1f, 1f, 1f, 0.12f));
                GUIStyle rowStyle = new GUIStyle(bodyStyle) { fontSize = 26, wordWrap = false };
                Text(new Rect(90, y, 420, 42), rows[i, 0], rowStyle, new Color(1f, 1f, 1f, 0.7f));
                Text(new Rect(480, y, 460, 42), rows[i, 1], rowStyle, Color.white);
            }
            if (Button(new Rect(90, 930, 360, 70), "BACK")) SetView(View.MainMenu);
        }

        private void DrawBriefing()
        {
            Mission mission = Active;
            SidePanel(1180f);
            Text(new Rect(90, 70, 900, 36), MissionLabel + "  //  BRIEFING", smallStyle, Accent);
            Text(new Rect(86, 105, 1100, 80), mission.title.ToUpper(), headingStyle, Color.white);
            Text(new Rect(90, 185, 1000, 36), mission.location, smallStyle, new Color(1f, 1f, 1f, 0.6f));
            Fill(new Rect(90, 232, 1000, 2), new Color(Accent.r, Accent.g, Accent.b, 0.7f));
            Text(new Rect(90, 252, 1000, 470), mission.briefing, bodyStyle, new Color(0.9f, 0.9f, 0.88f));

            Text(new Rect(90, 730, 600, 36), "OBJECTIVES", smallStyle, Accent);
            for (int i = 0; i < mission.steps.Length; i++)
            {
                Fill(new Rect(94, 786 + i * 44, 12, 12), Accent);
                Text(new Rect(124, 770 + i * 44, 960, 44), mission.steps[i].text, bodyStyle, Color.white);
            }

            if (maze && !highlands && bestMazeTime > 0f)
                Text(new Rect(800, 930, 380, 70), "Best time   " + Clock(bestMazeTime), centreStyle, Accent);
            if (survival && MapManager.Instance != null && MapManager.Instance.ArenaCount > 1)
            {
                Text(new Rect(800, 872, 380, 40), "Click to change the map", new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter }, new Color(1f, 1f, 1f, 0.5f));
                if (Button(new Rect(800, 930, 380, 70), "MAP:   " + MapManager.Instance.NameOf(survivalMap)))
                    survivalMap = (survivalMap + 1) % MapManager.Instance.ArenaCount;
            }
            if (Button(new Rect(90, 930, 360, 70), "DEPLOY")) StartMission(missionIndex);
            if (Button(new Rect(470, 930, 300, 70), "BACK")) SetView(View.MainMenu);
        }

        private void DrawMissionHud(float scale)
        {
            Mission mission = Active;
            Step step = mission.steps[stepIndex];
            GameManager game = GameManager.Instance;
            if (game != null && game.IsGameOver) return;

            // Objective panel.
            float flash = Mathf.Clamp01((objectiveFlashUntil - Time.time) / 3f);
            Fill(new Rect(20, 20, 620, 112), new Color(0f, 0f, 0f, 0.4f + 0.2f * flash));
            Fill(new Rect(20, 20, 6, 112), Accent);
            Text(new Rect(44, 26, 580, 30), MissionLabel + "  //  " + mission.title.ToUpper(), smallStyle, Accent);
            Text(new Rect(44, 54, 590, 40), step.text, new GUIStyle(bodyStyle) { fontSize = 28, wordWrap = false }, Color.white);

            string progress = "";
            switch (step.type)
            {
                case StepType.Kill: progress = "Hostiles eliminated  " + Mathf.Min(step.count, game.Kills - stepStartKills) + " / " + step.count; break;
                case StepType.DestroyCaches:
                    int destroyed = 0;
                    foreach (Cache cache in caches) if (cache.destroyed) destroyed++;
                    progress = "Caches destroyed  " + destroyed + " / " + caches.Count;
                    break;
                case StepType.Survive:
                    int seconds = Mathf.Max(0, Mathf.CeilToInt(surviveRemaining));
                    progress = "Decryption  " + (seconds / 60).ToString("0") + ":" + (seconds % 60).ToString("00") + " remaining";
                    break;
                case StepType.KillCommander: progress = "Target: Colonel Dane Ruvik"; break;
                case StepType.Waves:
                    if (waveRunning)
                    {
                        int left = Mathf.Max(0, waveSize - (game.Kills - waveStartKills));
                        progress = "Wave " + wave + "     Hostiles left  " + left
                                   + (waveGunship != null && !waveGunship.IsDead ? "  +  gunship" : "");
                    }
                    else
                    {
                        int wait = Mathf.Max(0, Mathf.CeilToInt(nextWaveAt - Time.time));
                        progress = (wave == 0 ? "First wave in  " : "Wave " + (wave + 1) + " in  ") + wait + " s     Build and resupply";
                    }
                    break;
                case StepType.Rescue: progress = "Guards are posted around the prisoner"; break;
                case StepType.Escort:
                    float gap = prisoner != null && PlayerController.Instance != null
                        ? Vector3.Distance(prisoner.transform.position, PlayerController.Instance.transform.position) : 0f;
                    progress = gap > 12f ? "Brandt is " + Mathf.RoundToInt(gap) + " m behind. Wait for him" : "Brandt is with you";
                    break;
                default: progress = "Follow the marker"; break;
            }
            if (maze && !highlands) progress += "        Time  " + Clock(Time.time - missionStartTime);
            Text(new Rect(44, 94, 590, 32), progress, smallStyle, new Color(1f, 1f, 1f, 0.75f));

            // Waypoint marker.
            Camera cam = Camera.main;
            if (hasMarker && cam != null)
            {
                Vector3 screen = cam.WorldToScreenPoint(markerPosition);
                if (screen.z < 0f) { screen.x = Screen.width - screen.x; screen.y = 0f; }
                float x = Mathf.Clamp(screen.x / scale, 70f, uiWidth - 70f);
                float y = Mathf.Clamp((Screen.height - screen.y) / scale, 160f, 880f);
                float distance = PlayerController.Instance != null ? Vector3.Distance(PlayerController.Instance.transform.position, markerPosition) : 0f;
                Fill(new Rect(x - 9, y - 9, 18, 18), new Color(0f, 0f, 0f, 0.6f));
                Fill(new Rect(x - 6, y - 6, 12, 12), Accent);
                GUIStyle markerStyle = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 22 };
                Text(new Rect(x - 150, y + 12, 300, 28), markerLabel + "   " + Mathf.RoundToInt(distance) + " m", markerStyle, Color.white);
            }

            // Hold-to-interact prompt.
            if (!string.IsNullOrEmpty(activePrompt))
            {
                float cx = uiWidth / 2f;
                Fill(new Rect(cx - 260, 640, 520, 74), new Color(0f, 0f, 0f, 0.55f));
                Text(new Rect(cx - 260, 644, 520, 40), activePrompt, centreStyle, Color.white);
                Fill(new Rect(cx - 230, 692, 460, 10), new Color(1f, 1f, 1f, 0.2f));
                Fill(new Rect(cx - 230, 692, 460 * Mathf.Clamp01(holdProgress), 10), Accent);
            }

            // Radio subtitle.
            if (!string.IsNullOrEmpty(radioLine))
            {
                float cx = uiWidth / 2f;
                GUIStyle radioStyle = new GUIStyle(bodyStyle) { fontSize = 28, alignment = TextAnchor.UpperCenter };
                float height = radioStyle.CalcHeight(new GUIContent(radioLine), 1040f);
                Fill(new Rect(cx - 560, 800, 1120, height + 58), new Color(0f, 0f, 0f, 0.55f));
                Text(new Rect(cx - 520, 808, 1040, 30), "OVERWATCH", new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter }, Accent);
                Text(new Rect(cx - 520, 842, 1040, height + 8), radioLine, radioStyle, Color.white);
            }
        }

        private void DrawPaused()
        {
            Fill(new Rect(0, 0, uiWidth, 1080), new Color(0f, 0f, 0f, 0.7f));
            float cx = uiWidth / 2f;
            Text(new Rect(0, 250, uiWidth, 80), "PAUSED", centreTitleStyle, Color.white);
            Text(new Rect(0, 335, uiWidth, 40), Active.steps[stepIndex].text, centreStyle, new Color(1f, 1f, 1f, 0.7f));
            if (Button(new Rect(cx - 250, 430, 500, 70), "RESUME")) SetView(View.Playing);
            if (Button(new Rect(cx - 250, 514, 500, 70), survival ? "RESTART SURVIVAL" : "RESTART MISSION")) StartMission(missionIndex);
            if (Button(new Rect(cx - 250, 598, 500, 70), "SETTINGS")) SettingsMenu.Open();
            if (Button(new Rect(cx - 250, 682, 500, 70), "MAIN MENU")) { ClearMission(); SetView(View.MainMenu); }
        }

        private string Stats()
        {
            GameManager game = GameManager.Instance;
            int seconds = Mathf.RoundToInt(missionDuration);
            return "Time  " + (seconds / 60) + ":" + (seconds % 60).ToString("00") +
                   "        Hostiles eliminated  " + (game != null ? game.Kills : 0) +
                   "        Headshots  " + (game != null ? game.HeadshotKills : 0);
        }

        private void DrawComplete()
        {
            Mission mission = Active;
            Fill(new Rect(0, 0, uiWidth, 1080), new Color(0.02f, 0.03f, 0.03f, 0.84f));
            float cx = uiWidth / 2f;
            Text(new Rect(0, 130, uiWidth, 36), MissionLabel + "  //  " + mission.title.ToUpper(), centreStyle, Accent);
            Text(new Rect(0, 170, uiWidth, 90), maze && !highlands ? "YOU ARE OUT" : "MISSION COMPLETE", centreTitleStyle, Color.white);
            if (maze && !highlands)
                Text(new Rect(0, 300, uiWidth, 30), newMazeRecord ? "NEW BEST TIME!" : "Best time  " + Clock(bestMazeTime),
                    new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter },
                    newMazeRecord ? new Color(0.45f, 0.85f, 0.45f) : new Color(1f, 1f, 1f, 0.7f));
            Text(new Rect(0, 270, uiWidth, 40), Stats(), centreStyle, new Color(1f, 1f, 1f, 0.8f));
            Fill(new Rect(cx - 500, 330, 1000, 2), new Color(Accent.r, Accent.g, Accent.b, 0.7f));
            if (!string.IsNullOrEmpty(mission.radioOnComplete))
                Text(new Rect(cx - 500, 350, 1000, 80), "<i>\"" + mission.radioOnComplete + "\"</i>", new GUIStyle(bodyStyle) { fontSize = 28 }, Accent);
            Text(new Rect(cx - 500, 440, 1000, 380), mission.debrief, bodyStyle, new Color(0.9f, 0.9f, 0.88f));

            bool last = missionIndex >= missions.Length - 1;
            if (Special)
            {
                if (Button(new Rect(cx - 500, 880, 480, 70), highlands ? "PLAY AGAIN" : "RUN AGAIN")) StartMission(missionIndex);
            }
            else if (Button(new Rect(cx - 500, 880, 480, 70), last ? "EPILOGUE" : "NEXT MISSION"))
            {
                ClearMission();
                if (last) SetView(View.Ending); else OpenBriefing(missionIndex + 1);
            }
            if (Button(new Rect(cx + 20, 880, 480, 70), "MAIN MENU")) { ClearMission(); SetView(View.MainMenu); }
        }

        private void DrawFailed()
        {
            Fill(new Rect(0, 0, uiWidth, 1080), new Color(0.12f, 0f, 0f, 0.8f));
            float cx = uiWidth / 2f;
            if (survival)
            {
                int cleared = waveRunning ? wave - 1 : wave;
                Text(new Rect(0, 250, uiWidth, 90), "OVERRUN", centreTitleStyle, Color.white);
                Text(new Rect(0, 345, uiWidth, 50), "You held for " + Mathf.Max(0, cleared) + (cleared == 1 ? " wave" : " waves"),
                    new GUIStyle(centreStyle) { fontSize = 40 }, Accent);
                Text(new Rect(0, 400, uiWidth, 40), newRecord ? "NEW RECORD!" : "Best: wave " + bestWave, centreStyle,
                    newRecord ? new Color(0.45f, 0.85f, 0.45f) : new Color(1f, 1f, 1f, 0.8f));
            }
            else
            {
                Text(new Rect(0, 280, uiWidth, 90), "MISSION FAILED", centreTitleStyle, Color.white);
                Text(new Rect(0, 380, uiWidth, 40), "Wren was killed in action. Overwatch has lost contact.", centreStyle, new Color(1f, 1f, 1f, 0.8f));
            }
            Text(new Rect(0, 445, uiWidth, 40), Stats(), centreStyle, new Color(1f, 1f, 1f, 0.6f));
            if (Button(new Rect(cx - 250, 540, 500, 70), survival ? "TRY AGAIN" : "RETRY MISSION")) StartMission(missionIndex);
            if (Button(new Rect(cx - 250, 624, 500, 70), "MAIN MENU")) { ClearMission(); SetView(View.MainMenu); }
        }

        private void DrawEnding()
        {
            SidePanel(1180f);
            Text(new Rect(90, 90, 900, 36), GameTitle + "  //  EPILOGUE", smallStyle, Accent);
            Text(new Rect(86, 125, 1100, 80), "HALDEN IS QUIET", headingStyle, Color.white);
            Fill(new Rect(90, 222, 1000, 2), new Color(Accent.r, Accent.g, Accent.b, 0.7f));
            Text(new Rect(90, 250, 1000, 560),
                "The relay station was back in government hands by nightfall. The Meridian Division's accounts were frozen within the week, " +
                "and its surviving officers are still being found in ports along the coast.\n\n" +
                "Colonel Dane Ruvik's file was closed for the second time. This time someone checked.\n\n" +
                "Four names were added to a wall that has no visitors. Captain Elias Brandt went back to flying the highlands, and never charges soldiers for the seat.\n\n" +
                "Callsign Wren was offered a desk and declined it.\n\n" +
                "Thank you for playing.",
                bodyStyle, new Color(0.9f, 0.9f, 0.88f));
            if (Button(new Rect(90, 930, 360, 70), "MAIN MENU")) SetView(View.MainMenu);
        }
    }
}
