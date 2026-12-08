using Shooter;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Generates the second map: an abandoned freight depot. A flat asphalt yard inside a concrete wall,
/// with lanes of shipping containers, two open metal sheds, a small office building and low cover.
/// Same size and centre as the forest map, so spawn points and the jeep work on both.
/// </summary>
public static class DepotBuilder
{
    private const float Half = ForestBuilder.PlayHalfSize;
    private const float ContainerWidth = 2.44f;
    private const float ContainerHeight = 2.6f;
    private const string Models = ShooterSceneBuilder.PH + "/Models";

    public static GameObject Build()
    {
        GameObject map = new GameObject("Map Depot");
        Transform root = map.transform;

        Material asphalt = ShooterSceneBuilder.TextureMaterial("asphalt_02", new Color(0.85f, 0.85f, 0.85f));
        Material concrete = ShooterSceneBuilder.TextureMaterial("concrete_wall_003", Color.white);
        Material floor = ShooterSceneBuilder.TextureMaterial("concrete_floor_worn_001", Color.white);
        Material plaster = ShooterSceneBuilder.TextureMaterial("painted_plaster_wall", new Color(0.9f, 0.88f, 0.8f));
        Material iron = ShooterSceneBuilder.TextureMaterial("corrugated_iron", Color.white);
        Material rust = ShooterSceneBuilder.TextureMaterial("rusty_metal_02", Color.white);
        Material hessian = ShooterSceneBuilder.TextureMaterial("hessian_230", new Color(0.85f, 0.78f, 0.6f));
        Material[] paints =
        {
            ShooterSceneBuilder.TextureMaterial("container_side", new Color(0.72f, 0.3f, 0.22f), "DepotContainerRed"),
            ShooterSceneBuilder.TextureMaterial("container_side", new Color(0.25f, 0.42f, 0.62f), "DepotContainerBlue"),
            ShooterSceneBuilder.TextureMaterial("container_side", new Color(0.3f, 0.5f, 0.32f), "DepotContainerGreen"),
        };

        // Ground: one big slab whose top is at height zero. Its name matters: the game looks for "Ground".
        GameObject ground = ShooterSceneBuilder.Box("Ground", root, new Vector3(0f, -0.5f, 0f), new Vector3(190f, 1f, 190f), asphalt, 5f);
        ground.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

        BuildPerimeter(root, concrete);
        BuildContainers(root, paints);
        BuildShed(root, new Vector3(-36f, 0f, 38f), 180f, iron, rust);
        BuildShed(root, new Vector3(36f, 0f, -38f), 0f, iron, rust);
        BuildOffice(root, new Vector3(-33f, 0f, -36f), plaster, floor);
        BuildYard(root, hessian);
        BuildCover(root);
        return map;
    }

    /// <summary>A box placed by its centre, then turned about the vertical axis.</summary>
    private static GameObject Block(string name, Transform parent, Vector3 centre, Vector3 size, Material material, float tile, float yaw = 0f)
    {
        GameObject box = ShooterSceneBuilder.Box(name, parent, centre, size, material, tile);
        box.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        return box;
    }

    private static void BuildPerimeter(Transform root, Material concrete)
    {
        GameObject walls = new GameObject("Perimeter");
        walls.transform.SetParent(root);
        float length = Half * 2f + 2f;
        float edge = Half + 0.6f;
        Block("Wall North", walls.transform, new Vector3(0f, 2f, edge), new Vector3(length, 4f, 0.6f), concrete, 3f);
        Block("Wall South", walls.transform, new Vector3(0f, 2f, -edge), new Vector3(length, 4f, 0.6f), concrete, 3f);
        Block("Wall East", walls.transform, new Vector3(edge, 2f, 0f), new Vector3(0.6f, 4f, length), concrete, 3f);
        Block("Wall West", walls.transform, new Vector3(-edge, 2f, 0f), new Vector3(0.6f, 4f, length), concrete, 3f);

        // Invisible walls above the concrete keep everything inside, as on the forest map.
        Vector3[] positions = { new Vector3(0f, 8f, Half), new Vector3(0f, 8f, -Half), new Vector3(Half, 8f, 0f), new Vector3(-Half, 8f, 0f) };
        for (int i = 0; i < positions.Length; i++)
        {
            GameObject limit = new GameObject("Boundary");
            limit.transform.SetParent(walls.transform);
            limit.transform.position = positions[i];
            limit.AddComponent<BoxCollider>().size = i < 2 ? new Vector3(length, 30f, 1f) : new Vector3(1f, 30f, length);
        }
    }

    private static void BuildContainers(Transform root, Material[] paints)
    {
        GameObject group = new GameObject("Containers");
        group.transform.SetParent(root);
        const float longBox = 12.19f, shortBox = 6.06f;

        // x, z, yaw (0 = long side north-south, 90 = east-west), length, how many stacked, colour.
        float[,] layout =
        {
            { -14f, 21f, 0f, longBox, 1f, 0f }, { -11.4f, 21f, 0f, longBox, 2f, 1f }, { -14f, 36f, 0f, shortBox, 1f, 2f },
            { 14f, 21f, 0f, longBox, 2f, 1f }, { 14f, 36f, 0f, shortBox, 1f, 0f },
            { 0f, 17f, 90f, shortBox, 1f, 2f }, { 0f, 30f, 90f, longBox, 2f, 0f },
            { -25f, 30f, 90f, shortBox, 1f, 1f }, { 25f, 30f, 90f, shortBox, 2f, 2f },
            { -14f, -22f, 0f, longBox, 1f, 2f }, { -14f, -37f, 0f, shortBox, 2f, 0f },
            { 14f, -22f, 0f, longBox, 1f, 0f }, { 16.6f, -22f, 0f, longBox, 1f, 1f }, { 14f, -37f, 0f, shortBox, 1f, 2f },
            { 0f, -19f, 90f, shortBox, 1f, 1f }, { 0f, -32f, 90f, longBox, 1f, 2f },
            { -21f, 4f, 0f, shortBox, 1f, 0f }, { 21f, 4f, 0f, shortBox, 1f, 1f },
            { -21f, -14f, 0f, shortBox, 1f, 1f }, { 21f, -10f, 0f, shortBox, 2f, 0f },
            { -24f, -25f, 90f, shortBox, 1f, 0f }, { 27f, 16f, 0f, shortBox, 1f, 2f },
            { -33f, -17f, 90f, shortBox, 1f, 2f }, { 33f, 18f, 90f, shortBox, 2f, 0f }, { -6f, -40f, 0f, shortBox, 1f, 1f }, { 7f, 40f, 0f, shortBox, 1f, 0f },
            { 38f, 27f, 0f, shortBox, 1f, 1f }, { -38f, 24f, 0f, shortBox, 2f, 2f }, { -27f, 12f, 90f, shortBox, 1f, 2f }, { 27f, -31f, 90f, shortBox, 1f, 1f },
            { 39f, -24f, 0f, shortBox, 1f, 2f }, { -40f, -24f, 0f, shortBox, 1f, 0f },
            // Outside the wall, so the skyline is not empty.
            { -52f, 10f, 0f, longBox, 3f, 1f }, { 52f, -14f, 0f, longBox, 3f, 0f }, { 8f, 53f, 90f, longBox, 3f, 2f }, { -20f, -53f, 90f, longBox, 3f, 1f },
        };

        for (int i = 0; i < layout.GetLength(0); i++)
        {
            int stack = Mathf.RoundToInt(layout[i, 4]);
            for (int level = 0; level < stack; level++)
            {
                // Upper containers sit slightly askew and take the next colour, as in a real yard.
                Material paint = paints[(Mathf.RoundToInt(layout[i, 5]) + level) % paints.Length];
                Vector3 centre = new Vector3(layout[i, 0], ContainerHeight * (level + 0.5f), layout[i, 1]);
                Block("Container", group.transform, centre, new Vector3(ContainerWidth, ContainerHeight, layout[i, 3]), paint, ContainerHeight,
                    layout[i, 2] + (level > 0 ? 2f : 0f));
            }
        }
    }

    /// <summary>Open-fronted metal shed. The open side faces local +Z.</summary>
    private static void BuildShed(Transform root, Vector3 position, float yaw, Material walls, Material roof)
    {
        GameObject shed = new GameObject("Shed");
        Transform t = shed.transform;
        t.SetParent(root);
        const float width = 10f, depth = 7f, height = 3.6f;
        Block("Back Wall", t, new Vector3(0f, height / 2f, -depth / 2f), new Vector3(width, height, 0.15f), walls, 2.5f);
        Block("Side Wall", t, new Vector3(-width / 2f, height / 2f, 0f), new Vector3(0.15f, height, depth), walls, 2.5f);
        Block("Side Wall", t, new Vector3(width / 2f, height / 2f, 0f), new Vector3(0.15f, height, depth), walls, 2.5f);
        Block("Roof", t, new Vector3(0f, height + 0.08f, 0.2f), new Vector3(width + 0.6f, 0.15f, depth + 1f), roof, 3f);
        Block("Post", t, new Vector3(-width / 2f, height / 2f, depth / 2f), new Vector3(0.2f, height, 0.2f), roof, 2f);
        Block("Post", t, new Vector3(width / 2f, height / 2f, depth / 2f), new Vector3(0.2f, height, 0.2f), roof, 2f);
        Block("Post", t, new Vector3(0f, height / 2f, depth / 2f), new Vector3(0.2f, height, 0.2f), roof, 2f);

        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        string cratePath = Models + "/wooden_military_crate/wooden_military_crate.fbx";
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(-3.2f, 0f, -2.4f), 12f, 1.15f);
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(-3.2f, 0.535f, -2.4f), -8f, 1.15f);
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(2.6f, 0f, -2.2f), 80f, 1.15f);
        ShooterSceneBuilder.Prop(Models + "/barrel_03/barrel_03.fbx", ShooterSceneBuilder.ModelMaterial("barrel_03"), t, new Vector3(4.1f, 0f, -2.6f), 0f, 1f);

        t.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
    }

    /// <summary>Single-storey office: a front door, a side door and a long window to shoot through.</summary>
    private static void BuildOffice(Transform root, Vector3 position, Material walls, Material slab)
    {
        GameObject office = new GameObject("Office");
        Transform t = office.transform;
        t.SetParent(root);
        const float width = 12f, depth = 8f, height = 3.2f, thick = 0.3f, door = 1.8f, doorHeight = 2.2f;
        float lintel = height - doorHeight;

        // Front (north) wall with the main door in the middle.
        float frontPiece = (width - door) / 2f;
        Block("Front Wall", t, new Vector3(-(door + frontPiece) / 2f, height / 2f, depth / 2f), new Vector3(frontPiece, height, thick), walls, 3f);
        Block("Front Wall", t, new Vector3((door + frontPiece) / 2f, height / 2f, depth / 2f), new Vector3(frontPiece, height, thick), walls, 3f);
        Block("Front Lintel", t, new Vector3(0f, doorHeight + lintel / 2f, depth / 2f), new Vector3(door, lintel, thick), walls, 3f);

        // Back wall, solid.
        Block("Back Wall", t, new Vector3(0f, height / 2f, -depth / 2f), new Vector3(width, height, thick), walls, 3f);

        // East wall with a side door.
        float sidePiece = (depth - door) / 2f;
        Block("East Wall", t, new Vector3(width / 2f, height / 2f, -(door + sidePiece) / 2f), new Vector3(thick, height, sidePiece), walls, 3f);
        Block("East Wall", t, new Vector3(width / 2f, height / 2f, (door + sidePiece) / 2f), new Vector3(thick, height, sidePiece), walls, 3f);
        Block("East Lintel", t, new Vector3(width / 2f, doorHeight + lintel / 2f, 0f), new Vector3(thick, lintel, door), walls, 3f);

        // West wall with a window from 1.1 m to 2.2 m.
        Block("West Wall Low", t, new Vector3(-width / 2f, 0.55f, 0f), new Vector3(thick, 1.1f, depth), walls, 3f);
        Block("West Wall High", t, new Vector3(-width / 2f, doorHeight + lintel / 2f, 0f), new Vector3(thick, lintel, depth), walls, 3f);
        Block("West Pillar", t, new Vector3(-width / 2f, 1.65f, -3f), new Vector3(thick, 1.1f, 2f), walls, 3f);
        Block("West Pillar", t, new Vector3(-width / 2f, 1.65f, 3f), new Vector3(thick, 1.1f, 2f), walls, 3f);

        // Inner wall that splits the building into two rooms, with a gap to walk through.
        Block("Inner Wall", t, new Vector3(1f, height / 2f, -1.6f), new Vector3(thick, height, depth - 3.2f - thick), walls, 3f);

        Block("Roof", t, new Vector3(0f, height + 0.1f, 0f), new Vector3(width + 0.6f, 0.2f, depth + 0.6f), slab, 3f);

        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        ShooterSceneBuilder.Prop(Models + "/wooden_military_crate/wooden_military_crate.fbx", crate, t, new Vector3(-4.2f, 0f, -2.8f), 20f, 1.15f);
        ShooterSceneBuilder.Prop(Models + "/ammo_box/ammo_box.fbx", ShooterSceneBuilder.ModelMaterial("ammo_box"), t, new Vector3(-4.2f, 0.535f, -2.8f), 40f, 1.3f, false);
        ShooterSceneBuilder.Prop(Models + "/barrel_03/barrel_03.fbx", ShooterSceneBuilder.ModelMaterial("barrel_03"), t, new Vector3(4.6f, 0f, -3f), 0f, 1f);

        t.SetPositionAndRotation(position, Quaternion.identity);
    }

    /// <summary>The middle of the yard: the same ring of sandbags as the forest camp, for holding out in survival.</summary>
    private static void BuildYard(Transform root, Material hessian)
    {
        GameObject yard = new GameObject("Yard");
        Transform t = yard.transform;
        t.SetParent(root);

        float[,] sandbags = { { 0f, 5.5f, 0f }, { -5f, 3f, 55f }, { 5f, 3f, -55f }, { -6f, -3f, 100f }, { 6f, -3f, -100f } };
        for (int i = 0; i < sandbags.GetLength(0); i++)
            Block("Sandbags", t, new Vector3(sandbags[i, 0], 0.5f, sandbags[i, 1]), new Vector3(3.2f, 1f, 0.8f), hessian, 1f, sandbags[i, 2]);

        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        string cratePath = Models + "/wooden_military_crate/wooden_military_crate.fbx";
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(2.5f, 0f, -4f), 10f, 1.15f);
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(2.5f, 0.535f, -4f), -6f, 1.15f);
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(-3f, 0f, -5f), 80f, 1.15f);
        Material barrel = ShooterSceneBuilder.ModelMaterial("barrel_03");
        ShooterSceneBuilder.Prop(Models + "/barrel_03/barrel_03.fbx", barrel, t, new Vector3(-4.5f, 0f, -1f), 0f, 1f);
        ShooterSceneBuilder.Prop(Models + "/barrel_03/barrel_03.fbx", barrel, t, new Vector3(4.6f, 0f, 0.5f), 50f, 1f);
        ShooterSceneBuilder.Prop(Models + "/covered_car/covered_car.fbx", ShooterSceneBuilder.ModelMaterial("covered_car"), t, new Vector3(9f, 0f, -15f), 70f, 1f);
    }

    /// <summary>Low cover scattered along the lanes: concrete barriers, barrels, crates and tyres.</summary>
    private static void BuildCover(Transform root)
    {
        GameObject cover = new GameObject("Cover");
        Transform t = cover.transform;
        t.SetParent(root);

        Material barrierMaterial = ShooterSceneBuilder.ModelMaterial("concrete_road_barrier");
        string barrierPath = Models + "/concrete_road_barrier/concrete_road_barrier.fbx";
        float[,] barriers =
        {
            { -30f, -3f, 0f }, { 30f, 3f, 0f }, { -30f, 9f, 15f }, { 30f, -9f, 15f },
            { -8f, 12f, 20f }, { 8f, -13f, -15f }, { 6f, 10f, 75f }, { -26f, 16f, 40f },
            { 26f, -18f, 30f }, { -6f, 24f, 0f }, { 7f, -26f, 90f }, { -30f, 22f, 10f }, { 31f, -24f, 80f },
            { -7f, -27f, 60f }, { 20f, 38f, 0f }, { -22f, -38f, 90f },
        };
        for (int i = 0; i < barriers.GetLength(0); i++)
            ShooterSceneBuilder.Prop(barrierPath, barrierMaterial, t, new Vector3(barriers[i, 0], 0f, barriers[i, 1]), barriers[i, 2], 1f);

        Material barrel = ShooterSceneBuilder.ModelMaterial("barrel_03");
        Vector3[] barrels =
        {
            new Vector3(-19f, 0f, 9f), new Vector3(-18.2f, 0f, 9.7f), new Vector3(19f, 0f, -15f), new Vector3(11f, 0f, 14f),
            new Vector3(-11f, 0f, -14f), new Vector3(-16f, 0f, 29f), new Vector3(17.5f, 0f, -30f), new Vector3(30f, 0f, 24f), new Vector3(-31f, 0f, -22f),
        };
        for (int i = 0; i < barrels.Length; i++)
            ShooterSceneBuilder.Prop(Models + "/barrel_03/barrel_03.fbx", barrel, t, barrels[i], i * 40f, 1f);

        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        string cratePath = Models + "/wooden_military_crate/wooden_military_crate.fbx";
        Vector3[] crates =
        {
            new Vector3(-27f, 0f, -8f), new Vector3(-27f, 0.535f, -8f), new Vector3(27f, 0f, 9f), new Vector3(27f, 0.535f, 9f),
            new Vector3(10f, 0f, 26f), new Vector3(-10f, 0f, -29f), new Vector3(24f, 0f, -34f), new Vector3(-24f, 0f, 38f),
        };
        for (int i = 0; i < crates.Length; i++)
            ShooterSceneBuilder.Prop(cratePath, crate, t, crates[i], i * 35f, 1.15f);

        Material tyre = ShooterSceneBuilder.ModelMaterial("old_tyre");
        Vector3[] tyres = { new Vector3(18f, 0f, 9.5f), new Vector3(18.4f, 0.17f, 9.7f), new Vector3(-19.5f, 0f, -18.5f), new Vector3(12f, 0f, -29f), new Vector3(-12f, 0f, 28.5f) };
        for (int i = 0; i < tyres.Length; i++)
            ShooterSceneBuilder.Prop(Models + "/old_tyre/old_tyre.fbx", tyre, t, tyres[i], i * 50f, 1.2f, false, new Vector3(90f, 0f, 0f));
    }
}
