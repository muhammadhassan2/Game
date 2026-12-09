using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Switches between the maps in the scene. Only one is active at a time; switching rebuilds
    /// the navigation mesh for soldiers and puts the jeep back at its parking spot.
    /// </summary>
    public class MapManager : MonoBehaviour
    {
        public static MapManager Instance { get; private set; }

        public const int Forest = 0;
        public const int Maze = 2;
        public const int Highlands = 3;

        [Header("Assigned by the scene builder")]
        public GameObject[] maps = new GameObject[0];
        public string[] mapNames = new string[0];
        public float[] fogDensity = new float[0];
        public Color[] fogColour = new Color[0];
        public NavMeshBaker baker;
        /// <summary>Size of the area soldiers can walk in, per map. Zero keeps the default.</summary>
        public Vector3[] navBounds = new Vector3[0];
        public Vector3[] navCentre = new Vector3[0];
        public float[] navVoxel = new float[0];
        private Vector3 defaultNavBounds;
        /// <summary>Which maps have a sea, how high its surface is and where it starts (east of this x).</summary>
        public bool[] hasWater = new bool[0];
        public float[] waterLevel = new float[0];
        public float[] waterMinX = new float[0];

        public int Current { get; private set; }
        public int Count => maps.Length;
        /// <summary>How many maps can be chosen for survival and multiplayer. The maze after them is for its own mission only.</summary>
        public int arenaCount = 2;
        public int ArenaCount => Mathf.Clamp(arenaCount, 1, Mathf.Max(1, maps.Length));

        private void Awake()
        {
            Instance = this;
            if (baker != null) defaultNavBounds = baker.boundsSize;
            for (int i = 0; i < maps.Length; i++)
                if (maps[i] != null) maps[i].SetActive(i == Current);
        }

        public string NameOf(int index)
        {
            return index >= 0 && index < mapNames.Length ? mapNames[index] : "MAP " + (index + 1);
        }

        public string CurrentName => NameOf(Current);

        /// <summary>Sets the haze for the current map (also used when the player comes up from under water).</summary>
        public void ApplyFog()
        {
            if (Current < fogDensity.Length) RenderSettings.fogDensity = fogDensity[Current];
            if (Current < fogColour.Length) RenderSettings.fogColor = fogColour[Current];
        }

        /// <summary>Makes a map the active one. Call it only while no soldiers or built pieces are in the world.</summary>
        public void Select(int index)
        {
            if (maps.Length == 0) return;
            index = Mathf.Clamp(index, 0, maps.Length - 1);
            if (index == Current) return;
            Current = index;

            for (int i = 0; i < maps.Length; i++)
                if (maps[i] != null) maps[i].SetActive(i == index);
            Physics.SyncTransforms();

            if (baker != null && maps[index] != null)
            {
                bool custom = index < navBounds.Length && navBounds[index].sqrMagnitude > 0.01f;
                baker.boundsSize = custom ? navBounds[index] : defaultNavBounds;
                baker.boundsCentre = custom && index < navCentre.Length ? navCentre[index] : Vector3.zero;
                baker.voxelSize = index < navVoxel.Length ? navVoxel[index] : 0f;
                baker.Bake(maps[index].transform);
            }
            ApplyFog();

            Water.Active = index < hasWater.Length && hasWater[index];
            Water.Level = index < waterLevel.Length ? waterLevel[index] : 0f;
            Water.MinX = index < waterMinX.Length ? waterMinX[index] : 0f;

            foreach (Vehicle vehicle in Vehicle.All) vehicle.SnapHomeToGround();
            Debug.Log("[Shooter] Map: " + NameOf(index));
        }
    }
}
