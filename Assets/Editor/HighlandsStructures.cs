using Shooter;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The buildings on the highlands map: a town, a village, a harbour with a pier, a farm,
/// a survey post, an outpost and a hill fort. Each group stands on ground that the terrain
/// builder has levelled for it (see Sites). Houses have doors and windows and can be entered.
/// </summary>
public static class HighlandsStructures
{
    /// <summary>Centre (x, z) and radius of the levelled ground under each group of buildings.</summary>
    public static readonly float[,] Sites =
    {
        { -70f, -80f, 40f },    // 0 Village
        { -300f, 110f, 62f },   // 1 Town
        { -120f, 380f, 30f },   // 2 Outpost
        { 106f, 215f, 26f },    // 3 Harbour
        { 136f, -104f, 13f },   // 4 Survey post
        { 30f, 160f, 22f },     // 5 Farm
        { -420f, 420f, 30f },   // 6 Hill fort
    };

    public const int Village = 0, Town = 1, Outpost = 2, Harbour = 3, Survey = 4, Farm = 5, Fort = 6;
    private const string Models = ShooterSceneBuilder.PH + "/Models";

    private static Material plaster, plasterWarm, concrete, iron, rust, planks, hessian, lamp;
    private static Terrain ground;

    public static Vector3 SiteCentre(int site)
    {
        return new Vector3(Sites[site, 0], 0f, Sites[site, 1]);
    }

    private static float Height(float x, float z)
    {
        return ground.SampleHeight(new Vector3(x, 0f, z)) + ground.transform.position.y;
    }

    private static GameObject Box(string name, Transform parent, Vector3 centre, Vector3 size, Material material, float tile = 3f)
    {
        GameObject box = ShooterSceneBuilder.Box(name, parent, centre, size, material, tile);
        box.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        return box;
    }

    /// <summary>Puts a finished structure (built round its own origin) on the ground at a spot within a site.</summary>
    private static void Place(Transform structure, int site, float offsetX, float offsetZ, float yaw)
    {
        float x = Sites[site, 0] + offsetX, z = Sites[site, 1] + offsetZ;
        structure.SetPositionAndRotation(new Vector3(x, Height(x, z), z), Quaternion.Euler(0f, yaw, 0f));
    }

    private static Transform Root(string name, Transform parent)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(parent);
        return t;
    }

    public static void Build(Transform root, Terrain terrain)
    {
        ground = terrain;
        plaster = ShooterSceneBuilder.TextureMaterial("painted_plaster_wall", new Color(0.9f, 0.88f, 0.8f));
        plasterWarm = ShooterSceneBuilder.TextureMaterial("painted_plaster_wall", new Color(0.86f, 0.74f, 0.58f), "PlasterWarm");
        concrete = ShooterSceneBuilder.TextureMaterial("concrete_wall_003", Color.white);
        iron = ShooterSceneBuilder.TextureMaterial("corrugated_iron", Color.white);
        rust = ShooterSceneBuilder.TextureMaterial("rusty_metal_02", Color.white);
        planks = ShooterSceneBuilder.TextureMaterial("weathered_brown_planks", Color.white, "BuildWood");
        hessian = ShooterSceneBuilder.TextureMaterial("hessian_230", new Color(0.85f, 0.78f, 0.6f));
        lamp = ShooterSceneBuilder.FlatMaterial("MastLamp", new Color(1f, 0.2f, 0.15f), 0.2f);
        lamp.EnableKeyword("_EMISSION");
        lamp.SetColor("_EmissionColor", new Color(3f, 0.4f, 0.3f));

        Transform all = Root("Structures", root);
        BuildTown(Root("Town", all));
        BuildVillage(Root("Village", all));
        BuildOutpost(Root("Outpost", all));
        BuildHarbour(Root("Harbour", all));
        BuildSurveyPost(Root("Survey Post", all));
        BuildFarm(Root("Farm", all));
        BuildFort(Root("Hill Fort", all));
        BuildExtras(Root("Extras", all));
    }

    // ---------- Poly Haven props from the Downloads folder: fire pits, cannons, fuel cans, boulders, paving ----------

    private static void Item(Transform parent, string id, int site, float offsetX, float offsetZ, float yaw, float scale, bool solid = true)
    {
        float x = Sites[site, 0] + offsetX, z = Sites[site, 1] + offsetZ;
        string path = Models + "/" + id + "/" + id + ".fbx";
        LighterMesh(path);
        // Finely modelled props get simple box colliders: exact ones would cost far more than they are worth.
        bool boxes = solid && id == "cannon_01";
        GameObject item = ShooterSceneBuilder.Prop(path, ShooterSceneBuilder.ModelMaterial(id), parent,
            new Vector3(x, Height(x, z), z), yaw, scale, solid && !boxes);
        if (item != null && boxes) BoxColliders(item);
    }

    /// <summary>Asks Unity to make lower-detail versions of a dense model, which it then shows at a distance.</summary>
    private static void LighterMesh(string path)
    {
        UnityEditor.ModelImporter importer = UnityEditor.AssetImporter.GetAtPath(path) as UnityEditor.ModelImporter;
        if (importer == null || (importer.isReadable && importer.generateMeshLods)) return;
        importer.isReadable = true;
        importer.generateMeshLods = true;
        importer.SaveAndReimport();
    }

    private static void BoxColliders(GameObject item)
    {
        foreach (Renderer renderer in item.GetComponentsInChildren<Renderer>())
            renderer.gameObject.AddComponent<BoxCollider>();
    }

    private static void Paving(Transform parent, Material stones, int site, float offsetX, float offsetZ, float width, float depth, float yaw)
    {
        float x = Sites[site, 0] + offsetX, z = Sites[site, 1] + offsetZ;
        GameObject slab = Box("Paving", parent, new Vector3(x, Height(x, z) + 0.02f, z), new Vector3(width, 0.14f, depth), stones, 2.5f);
        slab.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    private static void BuildExtras(Transform t)
    {
        // Cobbles in the town square, on the harbour quay and round the village well.
        Material stones = ShooterSceneBuilder.TextureMaterial("multicolored_pebble_floor", new Color(0.9f, 0.9f, 0.88f));
        Paving(t, stones, Town, 0f, 0f, 30f, 20f, 0f);
        Paving(t, stones, Harbour, 12f, 0f, 14f, 34f, 0f);
        Paving(t, stones, Village, 0f, 0f, 13f, 13f, 30f);

        // Camp fires.
        Item(t, "stone_fire_pit", Village, 7f, -7f, 0f, 1f);
        Item(t, "stone_fire_pit", Outpost, 0f, 3f, 40f, 1f);
        Item(t, "stone_fire_pit", Fort, -2f, -7f, 80f, 1f);
        Item(t, "stone_fire_pit", Farm, -3f, -3f, 10f, 1f);
        Item(t, "stone_fire_pit", Town, -14f, 1f, 120f, 1f);

        // Old cannons: a battery on the quay facing the sea, and a pair covering the fort gate.
        Item(t, "cannon_01", Harbour, 17f, 10f, 90f, 1f);
        Item(t, "cannon_01", Harbour, 17f, -10f, 90f, 1f);
        Item(t, "cannon_01", Fort, -9f, -17f, 180f, 1f);
        Item(t, "cannon_01", Fort, 9f, -17f, 180f, 1f);
        Item(t, "cannon_01", Town, 0f, 6f, 180f, 1f);

        // Fuel and oil by the sheds.
        float[,] cans =
        {
            { Town, -24f, -30f }, { Town, -23f, -31.2f }, { Town, 31f, -33f }, { Town, 5f, 34f },
            { Harbour, 2f, 5f }, { Harbour, 3f, -6f }, { Harbour, 2.6f, -7.2f },
            { Farm, 5f, -1f }, { Fort, 8f, -3f }, { Fort, 7f, -4f }, { Outpost, 3f, -6f }, { Village, 9f, 3f }, { Survey, -1f, 1f },
        };
        for (int i = 0; i < cans.GetLength(0); i++)
            Item(t, i % 3 == 2 ? "oil_tin" : "metal_jerrycan", (int)cans[i, 0], cans[i, 1], cans[i, 2], i * 47f, 1f, false);

        // Boulders on the slopes and by the tracks: cover in the open, and something for the eye on the mountainsides.
        string boulder = ShooterSceneBuilder.PH + "/Nature/namaqualand_boulder_02";
        Material rock = ShooterSceneBuilder.PbrMaterial("Nature_namaqualand_boulder_02", boulder, "namaqualand_boulder_02", new Color(0.82f, 0.8f, 0.76f));
        rock.enableInstancing = true;
        TerrainData data = ground.terrainData;
        Vector3 corner = ground.transform.position;
        System.Random random = new System.Random(61);
        int placed = 0;
        LighterMesh(boulder + "/namaqualand_boulder_02.fbx");
        for (int attempt = 0; attempt < 4000 && placed < 34; attempt++)
        {
            float x = HighlandsBuilder.PlayWest + 8f + (float)random.NextDouble() * (HighlandsBuilder.CoastX - 20f - HighlandsBuilder.PlayWest);
            float z = HighlandsBuilder.PlaySouth + 8f + (float)random.NextDouble() * (HighlandsBuilder.PlayNorth - HighlandsBuilder.PlaySouth - 16f);
            float yaw = (float)random.NextDouble() * 360f, size = 1.2f + (float)random.NextDouble() * 1.8f;
            if (x * x + z * z < 30f * 30f) continue;
            float steep = data.GetSteepness((x - corner.x) / data.size.x, (z - corner.z) / data.size.z);
            if (steep < 6f || steep > 34f) continue;
            bool inSettlement = false;
            for (int site = 0; site < Sites.GetLength(0) && !inSettlement; site++)
            {
                float dx = x - Sites[site, 0], dz = z - Sites[site, 1], keep = Sites[site, 2] + 8f;
                inSettlement = dx * dx + dz * dz < keep * keep;
            }
            if (inSettlement) continue;
            GameObject stone = ShooterSceneBuilder.Prop(boulder + "/namaqualand_boulder_02.fbx", rock, t, new Vector3(x, Height(x, z) - 0.25f * size, z), yaw, size, false);
            if (stone == null) continue;
            BoxColliders(stone);
            placed++;
        }
    }

    // ---------- Kit ----------

    /// <summary>
    /// A house you can walk into: a door in the front (+Z) wall, a window in each side wall and a pitched or flat roof.
    /// </summary>
    private static Transform House(Transform parent, float width, float depth, float height, Material walls, Material roof, bool pitched)
    {
        Transform t = Root("House", parent);
        const float thick = 0.25f, door = 1.5f, doorHeight = 2.15f, sill = 1f, windowTop = 2.05f, window = 1.5f;
        float halfW = width / 2f, halfD = depth / 2f;

        // Front wall with the doorway.
        float piece = (width - door) / 2f;
        Box("Front Wall", t, new Vector3(-(door + piece) / 2f, height / 2f, halfD), new Vector3(piece, height, thick), walls);
        Box("Front Wall", t, new Vector3((door + piece) / 2f, height / 2f, halfD), new Vector3(piece, height, thick), walls);
        Box("Lintel", t, new Vector3(0f, (height + doorHeight) / 2f, halfD), new Vector3(door, height - doorHeight, thick), walls);
        Box("Back Wall", t, new Vector3(0f, height / 2f, -halfD), new Vector3(width, height, thick), walls);

        // Side walls, each with a window opening.
        foreach (float side in new[] { -1f, 1f })
        {
            float sidePiece = (depth - window) / 2f;
            Box("Side Wall", t, new Vector3(side * halfW, height / 2f, -(window + sidePiece) / 2f), new Vector3(thick, height, sidePiece), walls);
            Box("Side Wall", t, new Vector3(side * halfW, height / 2f, (window + sidePiece) / 2f), new Vector3(thick, height, sidePiece), walls);
            Box("Sill", t, new Vector3(side * halfW, sill / 2f, 0f), new Vector3(thick, sill, window), walls);
            Box("Window Head", t, new Vector3(side * halfW, (height + windowTop) / 2f, 0f), new Vector3(thick, height - windowTop, window), walls);
        }

        if (pitched)
        {
            // Two sloping halves meeting at a ridge that runs front to back, and the triangles under them filled in.
            const float pitch = 27f;
            float rise = Mathf.Tan(pitch * Mathf.Deg2Rad) * (halfW + 0.4f);
            float slope = (halfW + 0.4f) / Mathf.Cos(pitch * Mathf.Deg2Rad);
            foreach (float side in new[] { -1f, 1f })
            {
                GameObject half = Box("Roof", t, new Vector3(side * (halfW + 0.4f) / 2f, height + rise / 2f, 0f), new Vector3(slope, 0.14f, depth + 0.9f), roof);
                half.transform.localRotation = Quaternion.Euler(0f, 0f, -side * pitch);
            }
            Box("Gable", t, new Vector3(0f, height + rise * 0.3f, halfD), new Vector3(width * 0.55f, rise * 0.6f, thick), walls);
            Box("Gable", t, new Vector3(0f, height + rise * 0.3f, -halfD), new Vector3(width * 0.55f, rise * 0.6f, thick), walls);
        }
        else Box("Roof", t, new Vector3(0f, height + 0.1f, 0f), new Vector3(width + 0.7f, 0.2f, depth + 0.7f), roof);
        return t;
    }

    /// <summary>A big shed with a wide opening in the front (+Z) wall, for vehicles and stores.</summary>
    private static Transform Warehouse(Transform parent, float width, float depth, float height)
    {
        Transform t = Root("Warehouse", parent);
        const float thick = 0.2f, gate = 6f, gateHeight = 4.2f;
        float halfW = width / 2f, halfD = depth / 2f, piece = (width - gate) / 2f;
        Box("Front Wall", t, new Vector3(-(gate + piece) / 2f, height / 2f, halfD), new Vector3(piece, height, thick), iron, 2.5f);
        Box("Front Wall", t, new Vector3((gate + piece) / 2f, height / 2f, halfD), new Vector3(piece, height, thick), iron, 2.5f);
        Box("Gate Head", t, new Vector3(0f, (height + gateHeight) / 2f, halfD), new Vector3(gate, height - gateHeight, thick), iron, 2.5f);
        Box("Back Wall", t, new Vector3(0f, height / 2f, -halfD), new Vector3(width, height, thick), iron, 2.5f);
        Box("Side Wall", t, new Vector3(-halfW, height / 2f, 0f), new Vector3(thick, height, depth), iron, 2.5f);
        Box("Side Wall", t, new Vector3(halfW, height / 2f, 0f), new Vector3(thick, height, depth), iron, 2.5f);
        const float pitch = 14f;
        float rise = Mathf.Tan(pitch * Mathf.Deg2Rad) * (halfW + 0.5f), slope = (halfW + 0.5f) / Mathf.Cos(pitch * Mathf.Deg2Rad);
        foreach (float side in new[] { -1f, 1f })
        {
            GameObject half = Box("Roof", t, new Vector3(side * (halfW + 0.5f) / 2f, height + rise / 2f, 0f), new Vector3(slope, 0.14f, depth + 1f), rust);
            half.transform.localRotation = Quaternion.Euler(0f, 0f, -side * pitch);
        }

        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        string cratePath = Models + "/wooden_military_crate/wooden_military_crate.fbx";
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(-halfW + 1.6f, 0f, -halfD + 1.8f), 10f, 1.15f);
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(-halfW + 1.6f, 0.535f, -halfD + 1.8f), -12f, 1.15f);
        ShooterSceneBuilder.Prop(cratePath, crate, t, new Vector3(halfW - 1.8f, 0f, -halfD + 2.4f), 70f, 1.15f);
        ShooterSceneBuilder.Prop(Models + "/barrel_03/barrel_03.fbx", ShooterSceneBuilder.ModelMaterial("barrel_03"), t, new Vector3(halfW - 1.4f, 0f, 1.5f), 0f, 1f);
        return t;
    }

    /// <summary>A lookout tower: a roofed platform five metres up, reached by a ramp of planks.</summary>
    private static Transform Tower(Transform parent)
    {
        Transform t = Root("Watchtower", parent);
        const float top = 5f, half = 1.7f;
        foreach (float x in new[] { -half, half })
            foreach (float z in new[] { -half, half })
                Box("Post", t, new Vector3(x, (top + 2.5f) / 2f, z), new Vector3(0.22f, top + 2.5f, 0.22f), planks, 2f);
        Box("Platform", t, new Vector3(0f, top - 0.1f, 0f), new Vector3(half * 2f + 0.5f, 0.2f, half * 2f + 0.5f), planks, 2f);
        Box("Roof", t, new Vector3(0f, top + 2.55f, 0f), new Vector3(half * 2f + 1f, 0.14f, half * 2f + 1f), rust, 2f);
        // Rails on three sides; the fourth is where the ramp arrives.
        Box("Rail", t, new Vector3(0f, top + 0.55f, -half), new Vector3(half * 2f, 1.1f, 0.1f), planks, 2f);
        Box("Rail", t, new Vector3(-half, top + 0.55f, 0f), new Vector3(0.1f, 1.1f, half * 2f), planks, 2f);
        Box("Rail", t, new Vector3(0f, top + 0.55f, half), new Vector3(half * 2f, 1.1f, 0.1f), planks, 2f);

        // The ramp runs along the east side and rises gently enough to walk up.
        const float run = 9.6f;
        float angle = Mathf.Atan2(top, run) * Mathf.Rad2Deg, length = Mathf.Sqrt(run * run + top * top);
        GameObject ramp = Box("Ramp", t, new Vector3(half + 0.95f, top / 2f - 0.1f, -run / 2f + half), new Vector3(1.3f, 0.16f, length), planks, 2f);
        ramp.transform.localRotation = Quaternion.Euler(-angle, 0f, 0f);
        Box("Landing", t, new Vector3(half + 0.75f, top - 0.1f, half - 0.3f), new Vector3(1.7f, 0.2f, 1.6f), planks, 2f);
        Box("Ramp Post", t, new Vector3(half + 0.95f, top / 4f, -run / 4f + half), new Vector3(0.16f, top / 2f, 0.16f), planks, 2f);
        return t;
    }

    /// <summary>A tall radio mast with stays and a red lamp on top.</summary>
    private static Transform Mast(Transform parent, float height)
    {
        Transform t = Root("Radio Mast", parent);
        Box("Base", t, new Vector3(0f, 0.3f, 0f), new Vector3(1.6f, 0.6f, 1.6f), concrete);
        Box("Mast", t, new Vector3(0f, height / 2f, 0f), new Vector3(0.3f, height, 0.3f), rust, 2f);
        for (int i = 1; i <= 4; i++)
        {
            float y = height * i / 5f;
            Box("Brace", t, new Vector3(0f, y, 0f), new Vector3(1.4f - i * 0.2f, 0.08f, 0.08f), rust, 2f);
            Box("Brace", t, new Vector3(0f, y, 0f), new Vector3(0.08f, 0.08f, 1.4f - i * 0.2f), rust, 2f);
        }
        Box("Aerial", t, new Vector3(0f, height + 1.2f, 0f), new Vector3(0.06f, 2.4f, 0.06f), rust, 2f);
        GameObject light = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.DestroyImmediate(light.GetComponent<Collider>());
        light.name = "Lamp";
        light.transform.SetParent(t, false);
        light.transform.localPosition = new Vector3(0f, height + 0.2f, 0f);
        light.transform.localScale = Vector3.one * 0.45f;
        light.GetComponent<Renderer>().sharedMaterial = lamp;
        return t;
    }

    /// <summary>A straight length of wall or sandbags between two points of a site.</summary>
    private static void Wall(Transform parent, int site, Vector2 from, Vector2 to, float height, float thick, Material material)
    {
        Vector2 middle = (from + to) / 2f, along = to - from;
        float x = Sites[site, 0] + middle.x, z = Sites[site, 1] + middle.y;
        GameObject wall = Box("Wall", parent, new Vector3(x, Height(x, z) + height / 2f - 0.15f, z), new Vector3(thick, height + 0.3f, along.magnitude), material);
        wall.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(along.x, along.y) * Mathf.Rad2Deg, 0f);
    }

    private static void Props(Transform parent, int site, float[,] crates, float[,] barrels)
    {
        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        string cratePath = Models + "/wooden_military_crate/wooden_military_crate.fbx";
        for (int i = 0; crates != null && i < crates.GetLength(0); i++)
        {
            float x = Sites[site, 0] + crates[i, 0], z = Sites[site, 1] + crates[i, 1];
            ShooterSceneBuilder.Prop(cratePath, crate, parent, new Vector3(x, Height(x, z), z), i * 37f, 1.15f);
        }
        Material barrel = ShooterSceneBuilder.ModelMaterial("barrel_03");
        for (int i = 0; barrels != null && i < barrels.GetLength(0); i++)
        {
            float x = Sites[site, 0] + barrels[i, 0], z = Sites[site, 1] + barrels[i, 1];
            ShooterSceneBuilder.Prop(Models + "/barrel_03/barrel_03.fbx", barrel, parent, new Vector3(x, Height(x, z), z), i * 50f, 1f);
        }
    }

    // ---------- Places ----------

    /// <summary>The town: two rows of houses along a street, a warehouse, a watchtower, a mast and a wall on the far side.</summary>
    private static void BuildTown(Transform t)
    {
        // North row faces south onto the street, south row faces north.
        float[] along = { -42f, -27f, -12f, 12f, 27f, 42f };
        for (int i = 0; i < along.Length; i++)
        {
            bool tall = i % 3 == 1;
            Place(House(t, i % 2 == 0 ? 10f : 8.5f, 7.5f, tall ? 4.2f : 3.2f, i % 2 == 0 ? plaster : plasterWarm, rust, !tall), Town, along[i], 15f, 180f);
            if (i == 2 || i == 3) continue; // The square in the middle of the south row is left open.
            Place(House(t, i % 2 == 0 ? 8.5f : 10f, 7f, 3.2f, i % 2 == 0 ? plasterWarm : plaster, rust, true), Town, along[i], -15f, 0f);
        }
        Place(Warehouse(t, 15f, 20f, 6f), Town, -30f, -42f, 0f);
        Place(Warehouse(t, 13f, 16f, 5.5f), Town, 28f, -44f, 0f);
        Place(Tower(t), Town, 50f, -28f, 0f);
        Place(Tower(t), Town, -52f, 34f, 180f);
        Place(Mast(t, 26f), Town, 44f, 40f, 0f);
        Place(House(t, 12f, 9f, 3.6f, concrete, rust, false), Town, 8f, 40f, 180f);

        // A wall along the west and north sides, with gaps for the road.
        Wall(t, Town, new Vector2(-58f, -30f), new Vector2(-58f, -5f), 2.4f, 0.4f, concrete);
        Wall(t, Town, new Vector2(-58f, 5f), new Vector2(-58f, 24f), 2.4f, 0.4f, concrete);
        Wall(t, Town, new Vector2(-40f, 54f), new Vector2(-6f, 54f), 2.4f, 0.4f, concrete);
        Wall(t, Town, new Vector2(6f, 54f), new Vector2(34f, 54f), 2.4f, 0.4f, concrete);
        // Sandbags across the street at each end, with room to drive round.
        Wall(t, Town, new Vector2(-50f, -4f), new Vector2(-50f, 1f), 1f, 0.8f, hessian);
        Wall(t, Town, new Vector2(54f, -1f), new Vector2(54f, 5f), 1f, 0.8f, hessian);
        Wall(t, Town, new Vector2(-4f, -12f), new Vector2(4f, -12f), 1f, 0.8f, hessian);
        Props(t, Town, new float[,] { { -2f, -18f }, { 3f, -20f }, { -20f, 4f }, { 36f, -3f }, { 20f, -30f } },
            new float[,] { { 6f, -16f }, { -36f, 3f }, { 16f, 4f }, { -6f, 30f } });
    }

    /// <summary>The village: a ring of small houses round a well.</summary>
    private static void BuildVillage(Transform t)
    {
        const int count = 6;
        for (int i = 0; i < count; i++)
        {
            float angle = i * 360f / count + 20f, radians = angle * Mathf.Deg2Rad;
            float x = Mathf.Sin(radians) * 24f, z = Mathf.Cos(radians) * 24f;
            // Doors face the well in the middle.
            Place(House(t, i % 2 == 0 ? 8f : 7f, 6.5f, 3f, i % 2 == 0 ? plasterWarm : plaster, i % 3 == 0 ? planks : rust, true), Village, x, z, angle + 180f);
        }
        Transform well = Root("Well", t);
        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "Well Wall";
        ring.transform.SetParent(well, false);
        ring.transform.localPosition = new Vector3(0f, 0.45f, 0f);
        ring.transform.localScale = new Vector3(2.2f, 0.45f, 2.2f);
        ring.GetComponent<Renderer>().sharedMaterial = concrete;
        Box("Post", well, new Vector3(-1f, 1.4f, 0f), new Vector3(0.14f, 2f, 0.14f), planks, 2f);
        Box("Post", well, new Vector3(1f, 1.4f, 0f), new Vector3(0.14f, 2f, 0.14f), planks, 2f);
        Box("Beam", well, new Vector3(0f, 2.4f, 0f), new Vector3(2.4f, 0.14f, 0.14f), planks, 2f);
        Place(well, Village, 0f, 0f, 30f);
        Props(t, Village, new float[,] { { 5f, 6f }, { -8f, -4f } }, new float[,] { { -4f, 7f }, { 7f, -6f }, { 10f, 2f } });
    }

    /// <summary>The outpost: huts, a tower and a mast behind sandbags.</summary>
    private static void BuildOutpost(Transform t)
    {
        Place(House(t, 7f, 5.5f, 2.8f, concrete, rust, false), Outpost, -10f, 8f, 135f);
        Place(House(t, 7f, 5.5f, 2.8f, concrete, rust, false), Outpost, 10f, 8f, 225f);
        Place(House(t, 9f, 6f, 3f, plaster, rust, true), Outpost, 0f, -12f, 0f);
        Place(Tower(t), Outpost, -16f, -10f, 0f);
        Place(Mast(t, 22f), Outpost, 16f, -12f, 0f);
        Wall(t, Outpost, new Vector2(-22f, 20f), new Vector2(-6f, 24f), 1f, 0.8f, hessian);
        Wall(t, Outpost, new Vector2(6f, 24f), new Vector2(22f, 20f), 1f, 0.8f, hessian);
        Wall(t, Outpost, new Vector2(24f, 12f), new Vector2(24f, -4f), 1f, 0.8f, hessian);
        Props(t, Outpost, new float[,] { { 2f, 2f }, { -4f, 0f } }, new float[,] { { 5f, -3f }, { -12f, -2f } });
    }

    /// <summary>The harbour: two sheds facing the sea and a pier of planks running out over the water.</summary>
    private static void BuildHarbour(Transform t)
    {
        Place(Warehouse(t, 13f, 15f, 5.5f), Harbour, -8f, 11f, 90f);
        Place(Warehouse(t, 13f, 15f, 5.5f), Harbour, -8f, -11f, 90f);
        Place(House(t, 7f, 5.5f, 3f, plaster, rust, true), Harbour, -18f, 22f, 150f);

        // Pier: from the levelled quay down to a deck a metre above the water, then out past the shallows.
        float quayX = Sites[Harbour, 0] + 20f, z = Sites[Harbour, 1];
        float quayY = Height(quayX, z), deckY = HighlandsBuilder.SeaLevel + 1f;
        float deckStart = quayX + 10f, deckEnd = HighlandsBuilder.CoastX + 78f;
        Transform pier = Root("Pier", t);
        float drop = quayY - deckY, run = deckStart - quayX;
        GameObject ramp = Box("Pier Ramp", pier, new Vector3((quayX + deckStart) / 2f, (quayY + deckY) / 2f - 0.1f, z),
            new Vector3(Mathf.Sqrt(run * run + drop * drop) + 0.4f, 0.2f, 3.2f), planks, 2f);
        ramp.transform.rotation = Quaternion.Euler(0f, 0f, -Mathf.Atan2(drop, run) * Mathf.Rad2Deg);
        Box("Pier Deck", pier, new Vector3((deckStart + deckEnd) / 2f, deckY - 0.1f, z), new Vector3(deckEnd - deckStart, 0.2f, 3.2f), planks, 2f);
        Box("Pier Head", pier, new Vector3(deckEnd - 3f, deckY - 0.1f, z), new Vector3(6f, 0.2f, 9f), planks, 2f);
        for (float x = deckStart + 2f; x < deckEnd; x += 7f)
            foreach (float side in new[] { -1.4f, 1.4f })
                Box("Pile", pier, new Vector3(x, deckY - 5f, z + side), new Vector3(0.3f, 10f, 0.3f), planks, 2f);
        Props(t, Harbour, new float[,] { { 10f, 4f }, { 12f, -3f }, { 14f, 5f } }, new float[,] { { 9f, -5f }, { 16f, -2f } });
    }

    /// <summary>The survey post where the mission's field radio stands: a hut and its mast.</summary>
    private static void BuildSurveyPost(Transform t)
    {
        Place(House(t, 6.5f, 5f, 2.8f, concrete, rust, false), Survey, 2f, -3f, 300f);
        Place(Mast(t, 18f), Survey, -6f, 6f, 0f);
    }

    /// <summary>The farm: a house, a barn and a yard fenced with planks.</summary>
    private static void BuildFarm(Transform t)
    {
        Place(House(t, 10f, 7f, 3.2f, plasterWarm, planks, true), Farm, -8f, 6f, 120f);
        Place(Warehouse(t, 11f, 13f, 5f), Farm, 9f, -6f, 300f);
        Wall(t, Farm, new Vector2(-18f, -16f), new Vector2(2f, -18f), 1f, 0.12f, planks);
        Wall(t, Farm, new Vector2(-18f, -16f), new Vector2(-20f, -2f), 1f, 0.12f, planks);
        Props(t, Farm, new float[,] { { -2f, -8f } }, new float[,] { { 1f, 8f }, { 3f, 7f } });
    }

    /// <summary>The hill fort: a square of concrete wall with a gate, barracks, a store and two towers.</summary>
    private static void BuildFort(Transform t)
    {
        const float half = 22f;
        Wall(t, Fort, new Vector2(-half, -half), new Vector2(-half, half), 3f, 0.5f, concrete);
        Wall(t, Fort, new Vector2(half, -half), new Vector2(half, half), 3f, 0.5f, concrete);
        Wall(t, Fort, new Vector2(-half, half), new Vector2(half, half), 3f, 0.5f, concrete);
        // The south wall has the gate, wide enough for the jeep.
        Wall(t, Fort, new Vector2(-half, -half), new Vector2(-4f, -half), 3f, 0.5f, concrete);
        Wall(t, Fort, new Vector2(4f, -half), new Vector2(half, -half), 3f, 0.5f, concrete);
        Place(House(t, 12f, 7f, 3.2f, concrete, rust, false), Fort, -10f, 11f, 180f);
        Place(House(t, 8f, 6f, 3f, concrete, rust, false), Fort, 11f, 12f, 180f);
        Place(Warehouse(t, 11f, 12f, 5f), Fort, 12f, -8f, 270f);
        Place(Tower(t), Fort, -15f, -13f, 0f);
        Place(Mast(t, 24f), Fort, 0f, 17f, 0f);
        Props(t, Fort, new float[,] { { -3f, -2f }, { -5f, 0f }, { 2f, 3f } }, new float[,] { { -12f, 0f }, { 4f, -14f } });
    }
}
