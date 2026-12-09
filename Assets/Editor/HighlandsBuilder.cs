using Shooter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Generates the fourth map: the Halden coast. It is made from one whole tile (1 km square) of Unity's
/// "Terrain Sample Project" (Asset Store), copied at lower resolution so it runs on modest hardware and
/// renders in URP. The land is reshaped here: the hills are raised into mountains, a mountain wall is
/// thrown up round the three landward edges, the east side is lowered into the sea, and ground is
/// levelled for the settlements. The package's own trees and grass are HDRP-only and are left out;
/// the forest map's trees are planted instead.
/// </summary>
public static class HighlandsBuilder
{
    private const string SourcePath = "Assets/ThirdParty/UnityTerrainDemo/Terrain_1_1.asset";
    private const string DataPath = "Assets/Generated/HighlandsTerrain.asset";
    private const string MaterialPath = "Assets/Generated/HighlandsTerrain.mat";
    private const string WaterPath = "Assets/Generated/SeaWater.mat";
    private const string WaterNormalPath = "Assets/ThirdParty/UnityTerrainDemo/Textures/Water_Normal.png";

    /// <summary>The spot on the source tile (metres) that becomes the middle of the map, where the player starts.</summary>
    private const float OriginX = 660f, OriginZ = 330f;
    private const float Tile = 1000f;
    /// <summary>Edges of the land model, measured from the start point.</summary>
    private const float West = -OriginX, East = Tile - OriginX, South = -OriginZ, North = Tile - OriginZ;
    private const int HeightResolution = 1025;
    private const int AlphaResolution = 1024;
    private const int MaxLayers = 4;

    /// <summary>Edges of the area the player can reach. The east edge is out at sea.</summary>
    public const float PlayWest = -596f, PlaySouth = -268f, PlayNorth = 606f;
    /// <summary>How far east the player can swim or sail.</summary>
    public const float SeaEdge = 560f;

    /// <summary>The sea, on the east side of the map. Heights are measured from the start point.</summary>
    public const float SeaLevel = -1.5f;
    /// <summary>Where the land starts to fall away to the shore (metres east of the start).</summary>
    private const float CoastStart = 118f;
    public const float CoastX = 150f;
    /// <summary>West edge of the sheet of water.</summary>
    public const float SeaMinX = CoastStart - 40f;

    /// <summary>Middle and size of the land soldiers can walk on, for building their navigation.</summary>
    public static Vector3 NavCentre => new Vector3((PlayWest + CoastX + 30f) / 2f, 40f, (PlaySouth + PlayNorth) / 2f);
    public static Vector3 NavSize => new Vector3(CoastX + 30f - PlayWest + 10f, 320f, PlayNorth - PlaySouth + 10f);

    // ---------- Shaping the land ----------

    /// <summary>The land east of the coast line is lowered: a shallow shelf you can wade on, then deep water for the ships.</summary>
    private static float Shore(float x, float z, float height)
    {
        // A wavy coast line, so the shore is not a straight edge.
        float wave = 16f * Mathf.Sin(z * 0.021f + 1f) + 6f * Mathf.Sin(z * 0.067f);
        float shifted = x - wave;
        float shelf = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(CoastStart, CoastX + 22f, shifted));
        float deep = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(CoastX + 26f, CoastX + 62f, shifted));
        return Mathf.Lerp(Mathf.Lerp(height, SeaLevel - 0.6f, shelf), SeaLevel - 9f, deep);
    }

    /// <summary>Turns the tile's hills into mountains and walls the landward edges with more of them.</summary>
    private static float Mountains(float x, float z, float height)
    {
        // Everything already well above the start is pushed higher still, and made craggier.
        if (height > 14f)
        {
            float lift = height - 14f;
            float crag = Mathf.PerlinNoise(x * 0.03f + 7f, z * 0.03f + 3f) - 0.5f;
            height += lift * 1.25f + Mathf.Min(lift, 20f) * crag * 0.9f;
        }

        // A mountain wall round the west, north and south edges, so the world does not just stop.
        float inland = Mathf.Min(x - West, Mathf.Min(North - z, z - South));
        float rim = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Clamp01(inland / 130f));
        // The wall dies away toward the coast, so the mountains run down into the sea and do not end in a cliff face.
        rim *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-60f, 105f, x));
        if (rim > 0f)
        {
            float ridge = Mathf.PerlinNoise(x * 0.011f + 20f, z * 0.011f + 50f);
            float peaks = Mathf.PerlinNoise(x * 0.045f, z * 0.045f);
            height += rim * rim * (55f + ridge * 70f + peaks * 16f);
        }
        return height;
    }

    public static GameObject Build()
    {
        GameObject map = new GameObject("Map Highlands");
        Transform root = map.transform;

        TerrainData source = AssetDatabase.LoadAssetAtPath<TerrainData>(SourcePath);
        Terrain terrain = null;
        if (source == null)
        {
            Debug.LogWarning("[Shooter] Terrain sample not found at " + SourcePath + ". The highlands map is flat.");
            ShooterSceneBuilder.Box("Ground", root, new Vector3((West + East) / 2f, -0.5f, (South + North) / 2f), new Vector3(Tile, 1f, Tile),
                ShooterSceneBuilder.TextureMaterial("concrete_floor_worn_001", new Color(0.5f, 0.6f, 0.4f)), 5f);
        }
        else
        {
            TerrainData data = BuildData(source, out float middle);
            // Its name matters: the game looks for "Ground".
            GameObject ground = Terrain.CreateTerrainGameObject(data);
            ground.name = "Ground";
            ground.transform.SetParent(root);
            ground.transform.position = new Vector3(West, -middle, South);

            terrain = ground.GetComponent<Terrain>();
            terrain.materialTemplate = TerrainMaterial();
            terrain.heightmapPixelError = 14f;
            terrain.basemapDistance = 90f;
            terrain.drawInstanced = false; // Instanced drawing left the ground invisible on this project's URP setup.
            terrain.shadowCastingMode = ShadowCastingMode.Off;
            terrain.drawTreesAndFoliage = false;
            terrain.allowAutoConnect = false;
        }

        BuildBoundary(root);
        if (terrain != null)
        {
            HighlandsStructures.Build(root, terrain);
            BuildTrees(root, terrain);
            BuildSea(root);
            // A helicopter to fly, on open ground beside the start.
            Vector3 pad = new Vector3(-11f, 0f, 10f);
            pad.y = terrain.SampleHeight(pad) + terrain.transform.position.y;
            ShooterSceneBuilder.FlyableHelicopter(root, pad, 200f);

            // Parked cars: by the mission's objectives, and in the settlements.
            float[,] parked =
            {
                { 126f, -84f, 200f }, { 104f, 60f, 40f }, { -56f, 141f, 300f }, { -131f, 50f, 110f }, { -144f, -146f, 20f },
                { -318f, 106f, 90f }, { -272f, 112f, 270f }, { -82f, -62f, 140f }, { -112f, 372f, 30f }, { 96f, 232f, 180f }, { -420f, 406f, 0f },
            };
            for (int i = 0; i < parked.GetLength(0); i++)
            {
                Vector3 spot = new Vector3(parked[i, 0], 0f, parked[i, 1]);
                spot.y = terrain.SampleHeight(spot) + terrain.transform.position.y;
                ShooterSceneBuilder.ParkedCar(root, spot, parked[i, 2]);
            }
            ShipBuilder.Build(root, SeaLevel, CoastX);
        }
        return map;
    }

    /// <summary>A wide sheet of water at sea level. It reaches far past the land, to the horizon.</summary>
    private static void BuildSea(Transform root)
    {
        Material water = AssetDatabase.LoadAssetAtPath<Material>(WaterPath);
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (water == null)
        {
            water = new Material(shader);
            AssetDatabase.CreateAsset(water, WaterPath);
        }
        water.shader = shader;
        water.SetFloat("_Surface", 1f);
        water.SetFloat("_Blend", 0f);
        water.SetOverrideTag("RenderType", "Transparent");
        water.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        water.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        water.SetInt("_ZWrite", 0);
        water.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        water.renderQueue = (int)RenderQueue.Transparent;
        water.SetColor("_BaseColor", new Color(0.05f, 0.22f, 0.3f, 0.88f));
        water.SetFloat("_Smoothness", 0.8f);
        water.SetFloat("_Metallic", 0f);
        // Ripples: the water normal texture from the terrain sample, in two layers of different size.
        // A small script (Sea) slides the layers across each other so the surface moves.
        Texture2D ripples = AssetDatabase.LoadAssetAtPath<Texture2D>(WaterNormalPath);
        if (ripples != null)
        {
            water.SetTexture("_BumpMap", ripples);
            water.SetFloat("_BumpScale", 0.55f);
            water.EnableKeyword("_NORMALMAP");
            water.SetTextureScale("_BaseMap", new Vector2(50f, 100f));         // Big swells: one tile every 24 m.
            water.SetTexture("_DetailNormalMap", ripples);
            water.SetFloat("_DetailNormalMapScale", 0.8f);
            water.SetFloat("_DetailAlbedoMapScale", 0f);
            water.SetTextureScale("_DetailAlbedoMap", new Vector2(5.3f, 5.3f)); // Small ripples: detail tiling multiplies the base tiling, about 4.5 m.
            water.EnableKeyword("_DETAIL_MULX2");
        }
        water.SetFloat("_Cull", 0f); // Both sides, so the surface is there when you look up from below.
        water.doubleSidedGI = true;
        EditorUtility.SetDirty(water);

        float middleZ = (South + North) / 2f;
        GameObject sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
        Object.DestroyImmediate(sea.GetComponent<Collider>());
        sea.name = "Sea";
        sea.transform.SetParent(root);
        // Only the east side: the plane starts just inland of the coast and runs out to sea.
        sea.transform.position = new Vector3(SeaMinX + 600f, SeaLevel, middleZ);
        sea.transform.localScale = new Vector3(120f, 1f, 240f);
        Renderer renderer = sea.GetComponent<Renderer>();
        renderer.sharedMaterial = water;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        sea.AddComponent<Sea>();

        // The land model stops a little way out; past that a flat sea bed carries on at the same depth.
        Material bed = ShooterSceneBuilder.TextureMaterial("concrete_floor_worn_001", new Color(0.35f, 0.4f, 0.36f), "SeaBed");
        float start = East - 1f, far = SeaEdge + 60f;
        GameObject floor = ShooterSceneBuilder.Box("Ground", root, new Vector3((start + far) / 2f, SeaLevel - 9f - 0.5f, middleZ),
            new Vector3(far - start, 1f, North - South + 60f), bed, 6f);
        floor.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
    }

    /// <summary>Copies the source tile into a terrain of its own, reshaped as described at the top of this file.</summary>
    private static TerrainData BuildData(TerrainData source, out float middleHeight)
    {
        AssetDatabase.DeleteAsset(DataPath);
        TerrainData data = new TerrainData();
        AssetDatabase.CreateAsset(data, DataPath);
        data.heightmapResolution = HeightResolution;
        data.size = new Vector3(Tile, source.size.y, Tile);

        // Heights in metres above the start point.
        int n = HeightResolution;
        float cell = Tile / (n - 1f);
        float[,] land = new float[n, n];
        middleHeight = source.GetInterpolatedHeight(OriginX / source.size.x, OriginZ / source.size.z);
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float worldX = West + x * cell, worldZ = South + z * cell;
                float height = source.GetInterpolatedHeight(x / (n - 1f), z / (n - 1f)) - middleHeight;
                height = Mountains(worldX, worldZ, height);
                land[z, x] = Shore(worldX, worldZ, height);
            }

        // Level the ground under each settlement, blending back into the slope around it.
        float[,] sites = HighlandsStructures.Sites;
        for (int site = 0; site < sites.GetLength(0); site++)
        {
            float cx = sites[site, 0], cz = sites[site, 1], radius = sites[site, 2];
            const float blend = 18f;
            int ix = Mathf.RoundToInt((cx - West) / cell), iz = Mathf.RoundToInt((cz - South) / cell);
            float level = Mathf.Max(land[Mathf.Clamp(iz, 0, n - 1), Mathf.Clamp(ix, 0, n - 1)], SeaLevel + 1.4f);
            int reach = Mathf.CeilToInt((radius + blend) / cell);
            for (int z = Mathf.Max(0, iz - reach); z <= Mathf.Min(n - 1, iz + reach); z++)
                for (int x = Mathf.Max(0, ix - reach); x <= Mathf.Min(n - 1, ix + reach); x++)
                {
                    float dx = West + x * cell - cx, dz = South + z * cell - cz;
                    float distance = Mathf.Sqrt(dx * dx + dz * dz);
                    float weight = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Clamp01((distance - radius) / blend));
                    land[z, x] = Mathf.Lerp(land[z, x], level, weight);
                }
        }

        float[,] heights = new float[n, n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
                heights[z, x] = Mathf.Clamp01((land[z, x] + middleHeight) / source.size.y);
        data.SetHeights(0, 0, heights);

        // ----- Ground textures -----
        // Four layers: grass, bare soil, pebbles for the beach, and rock for the steep and high ground.
        TerrainLayer[] sourceLayers = source.terrainLayers;
        int layerCount = sourceLayers.Length;
        int sourceResolution = source.alphamapResolution;

        double[] cover = new double[layerCount];
        for (int row = 0; row < sourceResolution; row += 64)
        {
            float[,,] strip = source.GetAlphamaps(0, row, sourceResolution, 1);
            for (int x = 0; x < sourceResolution; x += 16)
                for (int layer = 0; layer < layerCount; layer++) cover[layer] += strip[0, x, layer];
        }

        int[] chosen = new int[MaxLayers];
        bool[] used = new bool[layerCount];
        int kept = 0;
        // The layers this map paints with are taken first, then whatever else covers most ground.
        foreach (string wanted in new[] { "Grass_A", "Grass_Soil", "Pebbles", "Cliff" })
            for (int layer = 0; layer < layerCount && kept < MaxLayers; layer++)
                if (!used[layer] && sourceLayers[layer] != null && sourceLayers[layer].name.Contains(wanted))
                {
                    used[layer] = true;
                    chosen[kept++] = layer;
                    break;
                }
        while (kept < Mathf.Min(MaxLayers, layerCount))
        {
            int best = -1;
            for (int layer = 0; layer < layerCount; layer++)
                if (!used[layer] && sourceLayers[layer] != null && (best < 0 || cover[layer] > cover[best])) best = layer;
            if (best < 0) break;
            used[best] = true;
            chosen[kept++] = best;
        }

        TerrainLayer[] layers = new TerrainLayer[kept];
        int beach = -1, rock = -1, soil = -1;
        for (int i = 0; i < kept; i++)
        {
            layers[i] = sourceLayers[chosen[i]];
            string name = layers[i].name;
            if (beach < 0 && (name.Contains("Pebbles") || name.Contains("Sand"))) beach = i;
            if (rock < 0 && (name.Contains("Cliff") || name.Contains("Rock"))) rock = i;
            if (soil < 0 && name.Contains("Soil")) soil = i;
        }
        data.terrainLayers = layers;
        data.alphamapResolution = AlphaResolution;
        data.baseMapResolution = 1024;

        float[,,] target = new float[AlphaResolution, AlphaResolution, kept];
        for (int z = 0; z < AlphaResolution; z++)
        {
            int sourceRow = Mathf.Min(sourceResolution - 1, z * sourceResolution / AlphaResolution);
            float[,,] strip = source.GetAlphamaps(0, sourceRow, sourceResolution, 1);
            for (int x = 0; x < AlphaResolution; x++)
            {
                int sx = Mathf.Min(sourceResolution - 1, x * sourceResolution / AlphaResolution);
                float total = 0f;
                for (int i = 0; i < kept; i++) total += strip[0, sx, chosen[i]];
                for (int i = 0; i < kept; i++)
                    target[z, x, i] = total > 0.05f ? strip[0, sx, chosen[i]] / total : (i == 0 ? 1f : 0f);

                // What the reshaped land is like here: how high, and how steep.
                int hx = Mathf.Clamp(x * (n - 1) / AlphaResolution, 1, n - 2), hz = Mathf.Clamp(z * (n - 1) / AlphaResolution, 1, n - 2);
                float height = land[hz, hx];
                float slopeX = (land[hz, hx + 1] - land[hz, hx - 1]) / (2f * cell), slopeZ = (land[hz + 1, hx] - land[hz - 1, hx]) / (2f * cell);
                float steep = Mathf.Atan(Mathf.Sqrt(slopeX * slopeX + slopeZ * slopeZ)) * Mathf.Rad2Deg;

                void Paint(int layer, float amount)
                {
                    if (layer < 0 || amount <= 0f) return;
                    amount = Mathf.Clamp01(amount);
                    for (int i = 0; i < kept; i++) target[z, x, i] = Mathf.Lerp(target[z, x, i], i == layer ? 1f : 0f, amount);
                }

                // Rock on the steep faces and the mountain tops, pebbles at the water's edge.
                Paint(rock, Mathf.Max(Mathf.InverseLerp(27f, 40f, steep), Mathf.InverseLerp(55f, 85f, height) * 0.85f));
                Paint(beach, 1f - Mathf.Clamp01((height - SeaLevel - 0.3f) / 1.6f));
            }
        }

        // Trodden earth in the settlements.
        if (soil >= 0)
            for (int site = 0; site < sites.GetLength(0); site++)
            {
                float cx = sites[site, 0], cz = sites[site, 1], radius = sites[site, 2];
                float alphaCell = Tile / AlphaResolution;
                int ix = Mathf.RoundToInt((cx - West) / alphaCell), iz = Mathf.RoundToInt((cz - South) / alphaCell);
                int reach = Mathf.CeilToInt((radius + 6f) / alphaCell);
                for (int z = Mathf.Max(0, iz - reach); z <= Mathf.Min(AlphaResolution - 1, iz + reach); z++)
                    for (int x = Mathf.Max(0, ix - reach); x <= Mathf.Min(AlphaResolution - 1, ix + reach); x++)
                    {
                        float dx = West + x * alphaCell - cx, dz = South + z * alphaCell - cz;
                        float patchy = 0.55f + 0.45f * Mathf.PerlinNoise(dx * 0.12f + site * 9f, dz * 0.12f);
                        float amount = Mathf.Clamp01(1f - (Mathf.Sqrt(dx * dx + dz * dz) - radius * 0.7f) / (radius * 0.3f + 6f)) * 0.85f * patchy;
                        if (amount <= 0f) continue;
                        for (int i = 0; i < kept; i++) target[z, x, i] = Mathf.Lerp(target[z, x, i], i == soil ? 1f : 0f, amount);
                    }
            }
        data.SetAlphamaps(0, 0, target);

        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
        return data;
    }

    private static Material TerrainMaterial()
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        Shader shader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, MaterialPath);
        }
        else if (shader != null) material.shader = shader;
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>Invisible walls round the playable area: in the mountains on three sides, out at sea on the fourth.</summary>
    private static void BuildBoundary(Transform root)
    {
        GameObject walls = new GameObject("Boundary");
        walls.transform.SetParent(root);
        float middleX = (PlayWest + SeaEdge) / 2f, middleZ = (PlaySouth + PlayNorth) / 2f;
        float width = SeaEdge - PlayWest + 4f, depth = PlayNorth - PlaySouth + 4f;
        const float tall = 600f;
        Vector3[] centres =
        {
            new Vector3(middleX, 0f, PlayNorth), new Vector3(middleX, 0f, PlaySouth),
            new Vector3(SeaEdge, 0f, middleZ), new Vector3(PlayWest, 0f, middleZ),
        };
        for (int i = 0; i < centres.Length; i++)
        {
            GameObject limit = new GameObject("Boundary");
            limit.transform.SetParent(walls.transform);
            limit.transform.position = centres[i] + Vector3.up * 200f;
            limit.AddComponent<BoxCollider>().size = i < 2 ? new Vector3(width, tall, 1f) : new Vector3(1f, tall, depth);
        }
    }

    /// <summary>Trees in loose groves across the lower ground, leaving the settlements, the start and the steep slopes clear.</summary>
    private static void BuildTrees(Transform root, Terrain terrain)
    {
        if (ForestBuilder.TreeMeshes == null || ForestBuilder.TreeMeshes.Length == 0) return;
        GameObject trees = new GameObject("Trees");
        trees.transform.SetParent(root);
        System.Random random = new System.Random(23);
        TerrainData data = terrain.terrainData;
        System.Collections.Generic.List<Vector2> placed = new System.Collections.Generic.List<Vector2>();
        float[,] sites = HighlandsStructures.Sites;

        float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

        const int wanted = 480;
        int count = 0;
        for (int attempt = 0; attempt < 40000 && count < wanted; attempt++)
        {
            float x = Range(PlayWest + 4f, CoastX), z = Range(PlaySouth + 4f, PlayNorth - 4f);
            if (x * x + z * z < 22f * 22f) continue; // Keep the start clear, with room for the helicopter's rotor.
            float u = (x - West) / Tile, v = (z - South) / Tile;
            if (data.GetSteepness(u, v) > 24f) continue;
            // Trees stand in groups, with open ground between them to drive across.
            if (Mathf.PerlinNoise(x * 0.016f + 40f, z * 0.016f + 12f) < 0.5f) continue;

            bool inSettlement = false;
            for (int site = 0; site < sites.GetLength(0) && !inSettlement; site++)
            {
                float dx = x - sites[site, 0], dz = z - sites[site, 1], keep = sites[site, 2] + 6f;
                inSettlement = dx * dx + dz * dz < keep * keep;
            }
            if (inSettlement) continue;

            Vector2 point = new Vector2(x, z);
            bool crowded = false;
            foreach (Vector2 other in placed)
                if ((other - point).sqrMagnitude < 5.5f * 5.5f) { crowded = true; break; }
            if (crowded) continue;

            float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            // Not in the water, and not up on the bare mountain tops.
            if (y < SeaLevel + 1.2f || y > 70f) continue;

            int variant = random.Next(ForestBuilder.TreeMeshes.Length);
            GameObject tree = new GameObject("Tree");
            tree.transform.SetParent(trees.transform);
            tree.transform.position = new Vector3(x, y - 0.2f, z);
            tree.transform.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
            tree.transform.localScale = Vector3.one * Range(0.9f, 1.5f);
            tree.AddComponent<MeshFilter>().sharedMesh = ForestBuilder.TreeMeshes[variant];
            tree.AddComponent<MeshRenderer>().sharedMaterials = new[] { ForestBuilder.BarkMaterial, ForestBuilder.LeavesMaterial };
            CapsuleCollider capsule = tree.AddComponent<CapsuleCollider>();
            capsule.radius = ForestBuilder.TreeTrunkRadius[variant] * 0.85f;
            capsule.height = 6f;
            capsule.center = new Vector3(0f, 3f, 0f);
            placed.Add(point);
            count++;
        }
    }
}
