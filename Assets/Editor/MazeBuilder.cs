using Shooter;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Generates the third map: a concrete maze. The player starts in an open room in the middle;
/// the corridors are wide enough to fight in and the walls are too high to see over.
/// The wall layout comes from MazeLayout, which the mission also reads.
/// </summary>
public static class MazeBuilder
{
    private const float WallHeight = 4.6f;
    private const float Thick = 0.5f;
    private const string Models = ShooterSceneBuilder.PH + "/Models";

    public static GameObject Build()
    {
        GameObject map = new GameObject("Map Maze");
        Transform root = map.transform;

        Material floor = ShooterSceneBuilder.TextureMaterial("concrete_floor_worn_001", new Color(0.8f, 0.8f, 0.8f));
        Material concrete = ShooterSceneBuilder.TextureMaterial("concrete_wall_003", Color.white);
        Material plaster = ShooterSceneBuilder.TextureMaterial("painted_plaster_wall", new Color(0.86f, 0.8f, 0.66f));

        // Ground: its name matters, the game looks for "Ground".
        GameObject ground = ShooterSceneBuilder.Box("Ground", root, new Vector3(0f, -0.5f, 0f), new Vector3(190f, 1f, 190f), floor, 5f);
        ground.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

        MazeLayout.Generate(out bool[,] south, out bool[,] west);
        int size = MazeLayout.Size;
        float cell = MazeLayout.Cell;
        float minX = MazeLayout.Centre.x - MazeLayout.Half;
        float minZ = MazeLayout.Centre.y - MazeLayout.Half;

        GameObject walls = new GameObject("Walls");
        walls.transform.SetParent(root);

        // Join neighbouring wall pieces into long runs, so the maze is a few hundred boxes at most.
        for (int y = 0; y <= size; y++)
        {
            int runStart = -1;
            for (int x = 0; x <= size; x++)
            {
                bool wall = x < size && south[x, y];
                if (wall && runStart < 0) runStart = x;
                if (!wall && runStart >= 0)
                {
                    float from = minX + runStart * cell, to = minX + x * cell;
                    bool outer = y == 0 || y == size;
                    ShooterSceneBuilder.Box("Maze Wall", walls.transform, new Vector3((from + to) / 2f, WallHeight / 2f, minZ + y * cell),
                        new Vector3(to - from + Thick, WallHeight, Thick), outer || (y + runStart) % 3 != 0 ? concrete : plaster, 3f);
                    runStart = -1;
                }
            }
        }
        for (int x = 0; x <= size; x++)
        {
            int runStart = -1;
            for (int y = 0; y <= size; y++)
            {
                bool wall = y < size && west[x, y];
                if (wall && runStart < 0) runStart = y;
                if (!wall && runStart >= 0)
                {
                    float from = minZ + runStart * cell, to = minZ + y * cell;
                    bool outer = x == 0 || x == size;
                    ShooterSceneBuilder.Box("Maze Wall", walls.transform, new Vector3(minX + x * cell, WallHeight / 2f, (from + to) / 2f),
                        new Vector3(Thick, WallHeight, to - from + Thick), outer || (x + runStart) % 3 != 0 ? concrete : plaster, 3f);
                    runStart = -1;
                }
            }
        }

        // Invisible walls above the outer wall keep everything inside.
        float half = MazeLayout.Half;
        Vector3 middle = new Vector3(MazeLayout.Centre.x, 14f, MazeLayout.Centre.y);
        Vector3[] offsets = { new Vector3(0f, 0f, half), new Vector3(0f, 0f, -half), new Vector3(half, 0f, 0f), new Vector3(-half, 0f, 0f) };
        for (int i = 0; i < offsets.Length; i++)
        {
            GameObject limit = new GameObject("Boundary");
            limit.transform.SetParent(walls.transform);
            limit.transform.position = middle + offsets[i];
            limit.AddComponent<BoxCollider>().size = i < 2 ? new Vector3(half * 2f + 2f, 30f, 1f) : new Vector3(1f, 30f, half * 2f + 2f);
        }

        BuildProps(root);
        return map;
    }

    /// <summary>Crates and barrels in some corridors: cover to fight from, and landmarks to navigate by.</summary>
    private static void BuildProps(Transform root)
    {
        GameObject props = new GameObject("Props");
        Transform t = props.transform;
        t.SetParent(root);

        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        string cratePath = Models + "/wooden_military_crate/wooden_military_crate.fbx";
        Material barrel = ShooterSceneBuilder.ModelMaterial("barrel_03");
        string barrelPath = Models + "/barrel_03/barrel_03.fbx";

        System.Random random = new System.Random(7);
        float reach = MazeLayout.Cell / 2f - 1.3f;
        for (int x = 0; x < MazeLayout.Size; x++)
            for (int y = 0; y < MazeLayout.Size; y++)
            {
                bool inRoom = x >= MazeLayout.RoomMin && x <= MazeLayout.RoomMax && y >= MazeLayout.RoomMin && y <= MazeLayout.RoomMax;
                bool objective = new Vector2Int(x, y) == MazeLayout.ExitCell;
                foreach (Vector2Int cache in MazeLayout.CacheCells) objective |= cache == new Vector2Int(x, y);
                // Decide first, so the random sequence (and the layout) is the same on every build.
                double roll = random.NextDouble();
                float side = random.Next(2) == 0 ? -1f : 1f, along = random.Next(2) == 0 ? -1f : 1f;
                float yaw = random.Next(360);
                if (inRoom || objective || roll > 0.2) continue;

                // Tucked into a corner of the cell, so the corridor stays open.
                Vector2 centre = MazeLayout.CellCentre(x, y);
                Vector3 position = new Vector3(centre.x + side * reach, 0f, centre.y + along * reach);
                if (roll < 0.1)
                {
                    ShooterSceneBuilder.Prop(cratePath, crate, t, position, yaw, 1.15f);
                    if (roll < 0.05) ShooterSceneBuilder.Prop(cratePath, crate, t, position + Vector3.up * 0.535f, yaw + 20f, 1.15f);
                }
                else ShooterSceneBuilder.Prop(barrelPath, barrel, t, position, yaw, 1f);
            }
    }
}
