using Shooter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Generates the fourth map: open highlands, cut from Unity's "Terrain Sample Project" (Asset Store).
/// A 600 m piece of one terrain tile is copied at lower resolution with its four main ground layers,
/// so it runs on modest hardware and renders in URP. The package's own trees and grass are HDRP-only
/// and are left out; the forest map's trees are planted instead.
/// </summary>
public static class HighlandsBuilder
{
    private const string SourcePath = "Assets/ThirdParty/UnityTerrainDemo/Terrain_1_1.asset";
    private const string DataPath = "Assets/Generated/HighlandsTerrain.asset";
    private const string MaterialPath = "Assets/Generated/HighlandsTerrain.mat";

    /// <summary>The spot on the source tile (metres) that becomes the middle of the map: gentle ground all round.</summary>
    private const float OriginX = 660f, OriginZ = 330f;
    private const float Crop = 600f;
    public const float PlayHalfSize = 170f;
    private const int HeightResolution = 513;
    private const int AlphaResolution = 512;
    private const int MaxLayers = 4;
    private const string WaterPath = "Assets/Generated/SeaWater.mat";

    /// <summary>The sea, on the east side of the map. Heights are measured from the middle of the map.</summary>
    public const float SeaLevel = -1.5f;
    /// <summary>Where the land starts to fall away to the shore (metres east of the middle).</summary>
    private const float CoastStart = 118f;
    private const float CoastX = 150f;
    /// <summary>How far east the player can swim.</summary>
    public const float SeaEdge = 560f;
    private const string WaterNormalPath = "Assets/ThirdParty/UnityTerrainDemo/Textures/Water_Normal.png";
    /// <summary>West edge of the sheet of water.</summary>
    public const float SeaMinX = CoastStart - 40f;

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

    public static GameObject Build()
    {
        GameObject map = new GameObject("Map Highlands");
        Transform root = map.transform;

        TerrainData source = AssetDatabase.LoadAssetAtPath<TerrainData>(SourcePath);
        Terrain terrain = null;
        if (source == null)
        {
            Debug.LogWarning("[Shooter] Terrain sample not found at " + SourcePath + ". The highlands map is flat.");
            ShooterSceneBuilder.Box("Ground", root, new Vector3(0f, -0.5f, 0f), new Vector3(Crop, 1f, Crop),
                ShooterSceneBuilder.TextureMaterial("concrete_floor_worn_001", new Color(0.5f, 0.6f, 0.4f)), 5f);
        }
        else
        {
            TerrainData data = BuildData(source);
            // Its name matters: the game looks for "Ground".
            GameObject ground = Terrain.CreateTerrainGameObject(data);
            ground.name = "Ground";
            ground.transform.SetParent(root);
            float middle = data.GetInterpolatedHeight(0.5f, 0.5f);
            ground.transform.position = new Vector3(-Crop / 2f, -middle, -Crop / 2f);

            terrain = ground.GetComponent<Terrain>();
            terrain.materialTemplate = TerrainMaterial();
            terrain.heightmapPixelError = 12f;
            terrain.basemapDistance = 70f;
            terrain.drawInstanced = false; // Instanced drawing left the ground invisible on this project's URP setup.
            terrain.shadowCastingMode = ShadowCastingMode.Off;
            terrain.drawTreesAndFoliage = false;
            terrain.allowAutoConnect = false;
        }

        BuildBoundary(root);
        if (terrain != null)
        {
            BuildTrees(root, terrain);
            BuildSea(root);
            // A helicopter to fly, on open ground beside the start.
            Vector3 pad = new Vector3(-11f, 0f, 10f);
            pad.y = terrain.SampleHeight(pad) + terrain.transform.position.y;
            ShooterSceneBuilder.FlyableHelicopter(root, pad, 200f);

            float[,] parked = { { 126f, -84f, 200f }, { 104f, 60f, 40f }, { -56f, 141f, 300f }, { -131f, 50f, 110f }, { -144f, -146f, 20f } };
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

        GameObject sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
        Object.DestroyImmediate(sea.GetComponent<Collider>());
        sea.name = "Sea";
        sea.transform.SetParent(root);
        // Only the east side: the plane starts just inland of the coast and runs out to sea.
        sea.transform.position = new Vector3(CoastStart - 40f + 600f, SeaLevel, 0f);
        sea.transform.localScale = new Vector3(120f, 1f, 240f);
        Renderer renderer = sea.GetComponent<Renderer>();
        renderer.sharedMaterial = water;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        sea.AddComponent<Sea>();

        // The land model stops 300 m out; past that a flat sea bed carries on at the same depth.
        Material bed = ShooterSceneBuilder.TextureMaterial("concrete_floor_worn_001", new Color(0.35f, 0.4f, 0.36f), "SeaBed");
        float start = Crop / 2f - 1f, far = SeaEdge + 60f;
        GameObject floor = ShooterSceneBuilder.Box("Ground", root, new Vector3((start + far) / 2f, SeaLevel - 9f - 0.5f, 0f),
            new Vector3(far - start, 1f, PlayHalfSize * 2f + 80f), bed, 6f);
        floor.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
    }

    /// <summary>Copies the chosen piece of the source tile into a smaller terrain of its own.</summary>
    private static TerrainData BuildData(TerrainData source)
    {
        AssetDatabase.DeleteAsset(DataPath);
        TerrainData data = new TerrainData();
        AssetDatabase.CreateAsset(data, DataPath);
        data.heightmapResolution = HeightResolution;
        data.size = new Vector3(Crop, source.size.y, Crop);

        float minX = OriginX - Crop / 2f, minZ = OriginZ - Crop / 2f;
        float[,] heights = new float[HeightResolution, HeightResolution];
        float middleHeight = source.GetInterpolatedHeight(OriginX / source.size.x, OriginZ / source.size.z);
        for (int z = 0; z < HeightResolution; z++)
            for (int x = 0; x < HeightResolution; x++)
            {
                float localX = Crop * x / (HeightResolution - 1f), localZ = Crop * z / (HeightResolution - 1f);
                float u = (minX + localX) / source.size.x;
                float v = (minZ + localZ) / source.size.z;
                float height = source.GetInterpolatedHeight(u, v) - middleHeight;
                height = Shore(localX - Crop / 2f, localZ - Crop / 2f, height);
                heights[z, x] = Mathf.Max(0f, height + middleHeight) / source.size.y;
            }
        data.SetHeights(0, 0, heights);

        // Ground textures: keep the layers that cover most of this piece.
        int sourceResolution = source.alphamapResolution;
        int startX = Mathf.Clamp(Mathf.RoundToInt(minX / source.size.x * sourceResolution), 0, sourceResolution - 1);
        int startZ = Mathf.Clamp(Mathf.RoundToInt(minZ / source.size.z * sourceResolution), 0, sourceResolution - 1);
        int width = Mathf.Min(Mathf.RoundToInt(Crop / source.size.x * sourceResolution), sourceResolution - startX);
        int depth = Mathf.Min(Mathf.RoundToInt(Crop / source.size.z * sourceResolution), sourceResolution - startZ);
        float[,,] maps = source.GetAlphamaps(startX, startZ, width, depth);
        TerrainLayer[] sourceLayers = source.terrainLayers;
        int layerCount = sourceLayers.Length;

        double[] cover = new double[layerCount];
        for (int z = 0; z < depth; z += 4)
            for (int x = 0; x < width; x += 4)
                for (int layer = 0; layer < layerCount; layer++) cover[layer] += maps[z, x, layer];

        int kept = Mathf.Min(MaxLayers, layerCount);
        int[] chosen = new int[kept];
        bool[] used = new bool[layerCount];
        for (int i = 0; i < kept; i++)
        {
            int best = -1;
            for (int layer = 0; layer < layerCount; layer++)
                if (!used[layer] && sourceLayers[layer] != null && (best < 0 || cover[layer] > cover[best])) best = layer;
            if (best < 0) { kept = i; break; }
            used[best] = true;
            chosen[i] = best;
        }

        TerrainLayer[] layers = new TerrainLayer[kept];
        for (int i = 0; i < kept; i++) layers[i] = sourceLayers[chosen[i]];
        data.terrainLayers = layers;
        data.alphamapResolution = AlphaResolution;
        data.baseMapResolution = 512;

        // The beach and the sea bed are pebbles (or the nearest thing this piece of land has).
        int beach = -1;
        for (int i = 0; i < kept; i++)
        {
            string layerName = layers[i].name;
            if (layerName.Contains("Pebbles") || layerName.Contains("Sand")) { beach = i; break; }
        }

        float[,,] target = new float[AlphaResolution, AlphaResolution, kept];
        for (int z = 0; z < AlphaResolution; z++)
            for (int x = 0; x < AlphaResolution; x++)
            {
                int sx = Mathf.Min(width - 1, x * width / AlphaResolution);
                int sz = Mathf.Min(depth - 1, z * depth / AlphaResolution);
                float total = 0f;
                for (int i = 0; i < kept; i++) total += maps[sz, sx, chosen[i]];
                for (int i = 0; i < kept; i++)
                    target[z, x, i] = total > 0.001f ? maps[sz, sx, chosen[i]] / total : (i == 0 ? 1f : 0f);

                if (beach < 0) continue;
                int hx = Mathf.Min(HeightResolution - 1, x * (HeightResolution - 1) / AlphaResolution);
                int hz = Mathf.Min(HeightResolution - 1, z * (HeightResolution - 1) / AlphaResolution);
                float above = heights[hz, hx] * source.size.y - middleHeight - SeaLevel;
                float sand = 1f - Mathf.Clamp01((above - 0.3f) / 1.6f);
                if (sand <= 0f) continue;
                for (int i = 0; i < kept; i++)
                    target[z, x, i] = Mathf.Lerp(target[z, x, i], i == beach ? 1f : 0f, sand);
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

    /// <summary>Invisible walls round the playable square. The land carries on behind them as far as the eye can see.</summary>
    private static void BuildBoundary(Transform root)
    {
        GameObject walls = new GameObject("Boundary");
        walls.transform.SetParent(root);
        float edge = PlayHalfSize + 4f;
        // The east wall stands out at sea, so there is deep water to swim in.
        float east = SeaEdge, middleX = (east - edge) / 2f, width = east + edge + 2f;
        Vector3[] offsets = { new Vector3(middleX, 0f, edge), new Vector3(middleX, 0f, -edge), new Vector3(east, 0f, 0f), new Vector3(-edge, 0f, 0f) };
        for (int i = 0; i < offsets.Length; i++)
        {
            GameObject limit = new GameObject("Boundary");
            limit.transform.SetParent(walls.transform);
            limit.transform.position = offsets[i] + Vector3.up * 20f;
            limit.AddComponent<BoxCollider>().size = i < 2 ? new Vector3(width, 140f, 1f) : new Vector3(1f, 140f, edge * 2f + 2f);
        }
    }

    /// <summary>Scattered trees: loose groups to fight among inside the playable square, and more beyond it.</summary>
    private static void BuildTrees(Transform root, Terrain terrain)
    {
        if (ForestBuilder.TreeMeshes == null || ForestBuilder.TreeMeshes.Length == 0) return;
        GameObject trees = new GameObject("Trees");
        trees.transform.SetParent(root);
        System.Random random = new System.Random(23);
        TerrainData data = terrain.terrainData;
        System.Collections.Generic.List<Vector2> placed = new System.Collections.Generic.List<Vector2>();

        float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

        void Plant(int wanted, float half, float innerHalf, bool collider)
        {
            int count = 0;
            for (int attempt = 0; attempt < 6000 && count < wanted; attempt++)
            {
                float x = Range(-half, half), z = Range(-half, half);
                if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < innerHalf) continue;
                if (x * x + z * z < 22f * 22f) continue; // Keep the start clear, with room for the helicopter's rotor.
                float u = (x + Crop / 2f) / Crop, v = (z + Crop / 2f) / Crop;
                if (data.GetSteepness(u, v) > 22f) continue;
                // Trees stand in groups, with open ground between them to drive across.
                if (Mathf.PerlinNoise(x * 0.018f + 40f, z * 0.018f + 12f) < 0.52f) continue;
                Vector2 point = new Vector2(x, z);
                bool crowded = false;
                foreach (Vector2 other in placed)
                    if ((other - point).sqrMagnitude < 5f * 5f) { crowded = true; break; }
                if (crowded) continue;

                int variant = random.Next(ForestBuilder.TreeMeshes.Length);
                GameObject tree = new GameObject("Tree");
                tree.transform.SetParent(trees.transform);
                float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
                if (y < SeaLevel + 1.2f) { Object.DestroyImmediate(tree); continue; }
                tree.transform.position = new Vector3(x, y - 0.2f, z);
                tree.transform.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
                tree.transform.localScale = Vector3.one * Range(0.9f, 1.5f);
                tree.AddComponent<MeshFilter>().sharedMesh = ForestBuilder.TreeMeshes[variant];
                tree.AddComponent<MeshRenderer>().sharedMaterials = new[] { ForestBuilder.BarkMaterial, ForestBuilder.LeavesMaterial };
                if (collider)
                {
                    CapsuleCollider capsule = tree.AddComponent<CapsuleCollider>();
                    capsule.radius = ForestBuilder.TreeTrunkRadius[variant] * 0.85f;
                    capsule.height = 6f;
                    capsule.center = new Vector3(0f, 3f, 0f);
                }
                placed.Add(point);
                count++;
            }
        }

        Plant(170, PlayHalfSize - 2f, 0f, true);
        Plant(110, Crop / 2f - 20f, PlayHalfSize + 6f, false);
    }
}
