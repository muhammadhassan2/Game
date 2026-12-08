using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>
/// Generates the forest map: rolling ground, lightweight trees (bark trunk + leaf cards),
/// rocks, stumps, ferns and a small camp. Built to run on integrated graphics.
/// </summary>
public static class ForestBuilder
{
    public const float PlayHalfSize = 45f;
    private const float GroundHalfSize = 95f;
    private const string GeneratedFolder = "Assets/Generated";
    private const string Nature = ShooterSceneBuilder.PH + "/Nature";

    private static System.Random random;
    /// <summary>The generated tree meshes and materials, kept so other maps can plant the same trees.</summary>
    public static Mesh[] TreeMeshes;
    public static float[] TreeTrunkRadius;
    public static Material BarkMaterial, LeavesMaterial;
    private static readonly List<Vector2> treePositions = new List<Vector2>();

    /// <summary>Terrain height at a world position. The centre is a flat clearing; the edges rise into hills.</summary>
    public static float GroundHeight(float x, float z)
    {
        float large = Mathf.PerlinNoise(x * 0.035f + 11.3f, z * 0.035f + 7.1f) * 2f - 1f;
        float small = Mathf.PerlinNoise(x * 0.09f + 3.7f, z * 0.09f + 19.2f) * 2f - 1f;
        float height = large * 2.2f + small * 0.7f;

        float distance = Mathf.Sqrt(x * x + z * z);
        height *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 20f, distance));

        float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
        float rim = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(PlayHalfSize + 1f, 88f, edge));
        return height + rim * rim * 16f;
    }

    private static Vector3 OnGround(float x, float z, float lift = 0f)
    {
        return new Vector3(x, GroundHeight(x, z) + lift, z);
    }

    public static GameObject Build()
    {
        random = new System.Random(20261112);
        treePositions.Clear();
        Directory.CreateDirectory(GeneratedFolder);

        GameObject map = new GameObject("Map");
        Transform root = map.transform;

        BuildGround(root);
        BuildBoundary(root);
        BuildTrees(root);
        BuildRocksAndWood(root);
        BuildPlants(root);
        BuildCamp(root);
        return map;
    }

    // ---------- Ground ----------

    private static void BuildGround(Transform root)
    {
        const float step = 2.5f;
        int cells = Mathf.RoundToInt(GroundHalfSize * 2f / step);
        int side = cells + 1;
        Vector3[] vertices = new Vector3[side * side];
        Vector2[] uvs = new Vector2[side * side];
        int[] triangles = new int[cells * cells * 6];

        for (int z = 0; z < side; z++)
        {
            for (int x = 0; x < side; x++)
            {
                float wx = -GroundHalfSize + x * step;
                float wz = -GroundHalfSize + z * step;
                vertices[z * side + x] = new Vector3(wx, GroundHeight(wx, wz), wz);
                uvs[z * side + x] = new Vector2(wx / 5f, wz / 5f);
            }
        }

        int t = 0;
        for (int z = 0; z < cells; z++)
        {
            for (int x = 0; x < cells; x++)
            {
                int i = z * side + x;
                triangles[t++] = i; triangles[t++] = i + side; triangles[t++] = i + side + 1;
                triangles[t++] = i; triangles[t++] = i + side + 1; triangles[t++] = i + 1;
            }
        }

        Mesh mesh = new Mesh { name = "Forest Ground" };
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        mesh = SaveMesh(mesh, "ForestGround");

        GameObject ground = new GameObject("Ground");
        ground.transform.SetParent(root);
        ground.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = ground.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = ShooterSceneBuilder.TextureMaterial("forrest_ground_01", new Color(0.9f, 0.92f, 0.85f));
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        ground.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    private static void BuildBoundary(Transform root)
    {
        // Invisible walls keep the player and soldiers inside the playable forest.
        float length = PlayHalfSize * 2f + 2f;
        Vector3[] positions =
        {
            new Vector3(0f, 8f, PlayHalfSize), new Vector3(0f, 8f, -PlayHalfSize),
            new Vector3(PlayHalfSize, 8f, 0f), new Vector3(-PlayHalfSize, 8f, 0f),
        };
        for (int i = 0; i < positions.Length; i++)
        {
            GameObject wall = new GameObject("Boundary");
            wall.transform.SetParent(root);
            wall.transform.position = positions[i];
            wall.AddComponent<BoxCollider>().size = i < 2 ? new Vector3(length, 30f, 1f) : new Vector3(1f, 30f, length);
        }
    }

    // ---------- Trees ----------

    private static void BuildTrees(Transform root)
    {
        Material bark = ShooterSceneBuilder.TextureMaterial("bark_brown_02", new Color(0.8f, 0.75f, 0.7f));
        bark.enableInstancing = true;
        Material leaves = CutoutMaterial("Leaves_Jacaranda",
            Nature + "/jacaranda_tree/jacaranda_tree_leaves_diff.jpg",
            Nature + "/jacaranda_tree/jacaranda_tree_leaves_alpha.jpg",
            new Color(0.8f, 0.95f, 0.7f));

        const int variants = 5;
        Mesh[] meshes = new Mesh[variants];
        float[] trunkRadius = new float[variants];
        for (int i = 0; i < variants; i++) meshes[i] = BuildTreeMesh(i, out trunkRadius[i]);
        TreeMeshes = meshes;
        TreeTrunkRadius = trunkRadius;
        BarkMaterial = bark;
        LeavesMaterial = leaves;

        GameObject trees = new GameObject("Trees");
        trees.transform.SetParent(root);

        // Inside the playable area: trees you can take cover behind.
        int placed = 0;
        for (int attempt = 0; attempt < 4000 && placed < 80; attempt++)
        {
            float x = Range(-PlayHalfSize + 2f, PlayHalfSize - 2f);
            float z = Range(-PlayHalfSize + 2f, PlayHalfSize - 2f);
            if (x * x + z * z < 11f * 11f) continue; // Keep the camp clearing open.
            if (!FarFromTrees(x, z, 4.2f)) continue;
            PlaceTree(trees.transform, meshes, trunkRadius, bark, leaves, x, z, true);
            placed++;
        }

        // Outside the boundary: background forest on the rising hills.
        placed = 0;
        for (int attempt = 0; attempt < 4000 && placed < 60; attempt++)
        {
            float x = Range(-78f, 78f);
            float z = Range(-78f, 78f);
            if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < PlayHalfSize + 1.5f) continue;
            if (!FarFromTrees(x, z, 5f)) continue;
            PlaceTree(trees.transform, meshes, trunkRadius, bark, leaves, x, z, false);
            placed++;
        }
    }

    private static bool FarFromTrees(float x, float z, float minDistance)
    {
        Vector2 point = new Vector2(x, z);
        foreach (Vector2 other in treePositions)
            if ((other - point).sqrMagnitude < minDistance * minDistance) return false;
        return true;
    }

    private static void PlaceTree(Transform parent, Mesh[] meshes, float[] trunkRadius, Material bark, Material leaves, float x, float z, bool collider)
    {
        int variant = random.Next(meshes.Length);
        float scale = Range(0.85f, 1.35f);

        GameObject tree = new GameObject("Tree");
        tree.transform.SetParent(parent);
        tree.transform.position = OnGround(x, z, -0.15f);
        tree.transform.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
        tree.transform.localScale = Vector3.one * scale;
        tree.AddComponent<MeshFilter>().sharedMesh = meshes[variant];
        tree.AddComponent<MeshRenderer>().sharedMaterials = new[] { bark, leaves };

        if (collider)
        {
            CapsuleCollider capsule = tree.AddComponent<CapsuleCollider>();
            capsule.radius = trunkRadius[variant] * 0.85f;
            capsule.height = 6f;
            capsule.center = new Vector3(0f, 3f, 0f);
        }
        treePositions.Add(new Vector2(x, z));
    }

    /// <summary>One tree: a bent, tapered trunk with branches (submesh 0) and a crown of leaf cards (submesh 1).</summary>
    private static Mesh BuildTreeMesh(int variant, out float baseRadius)
    {
        System.Random rng = new System.Random(1000 + variant * 77);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        List<Vector3> vertices = new List<Vector3>();
        List<Vector3> normals = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> trunkTriangles = new List<int>();
        List<int> leafTriangles = new List<int>();

        // A tube through a list of points with matching radii.
        void Tube(List<Vector3> points, List<float> radii, int sides, float uvRepeat)
        {
            int start = vertices.Count;
            float length = 0f;
            for (int ring = 0; ring < points.Count; ring++)
            {
                if (ring > 0) length += Vector3.Distance(points[ring], points[ring - 1]);
                Vector3 axis = ring < points.Count - 1 ? points[ring + 1] - points[ring] : points[ring] - points[ring - 1];
                axis.Normalize();
                Vector3 side = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
                Vector3 forward = Vector3.Cross(side, axis);
                for (int s = 0; s <= sides; s++)
                {
                    float angle = s / (float)sides * Mathf.PI * 2f;
                    Vector3 direction = side * Mathf.Cos(angle) + forward * Mathf.Sin(angle);
                    vertices.Add(points[ring] + direction * radii[ring]);
                    normals.Add(direction);
                    uvs.Add(new Vector2(s / (float)sides * uvRepeat, length / 1.6f));
                }
            }
            int stride = sides + 1;
            for (int ring = 0; ring < points.Count - 1; ring++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int a = start + ring * stride + s;
                    int b = a + stride;
                    trunkTriangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            }
        }

        // Trunk.
        float height = R(6.5f, 9.5f);
        baseRadius = R(0.28f, 0.42f);
        List<Vector3> trunkPoints = new List<Vector3>();
        List<float> trunkRadii = new List<float>();
        Vector3 lean = new Vector3(R(-0.5f, 0.5f), 0f, R(-0.5f, 0.5f));
        const int rings = 6;
        for (int i = 0; i <= rings; i++)
        {
            float f = i / (float)rings;
            Vector3 wobble = new Vector3(R(-0.12f, 0.12f), 0f, R(-0.12f, 0.12f)) * (i > 0 ? 1f : 0f);
            trunkPoints.Add(new Vector3(0f, f * height, 0f) + lean * f * f + wobble);
            // Flare at the roots, taper to the top.
            trunkRadii.Add(Mathf.Lerp(baseRadius, baseRadius * 0.3f, f) * (i == 0 ? 1.5f : 1f));
        }
        Tube(trunkPoints, trunkRadii, 8, 2f);

        Vector3 top = trunkPoints[rings];
        Vector3 crownCenter = top + Vector3.down * height * 0.12f;

        // Leaf card: a quad from 'origin' along 'direction', using one frond of the leaf texture.
        Rect[] fronds = { new Rect(0.15f, 0.52f, 0.85f, 0.46f), new Rect(0.0f, 0.28f, 0.44f, 0.39f), new Rect(0.24f, 0.0f, 0.76f, 0.41f) };
        bool[] stemOnRight = { false, false, true };

        void Card(Vector3 origin, Vector3 direction, float length)
        {
            int frond = rng.Next(fronds.Length);
            Rect rect = fronds[frond];
            float width = length * rect.height / rect.width;
            Vector3 across = Vector3.Cross(direction, new Vector3(R(-1f, 1f), R(0.2f, 1f), R(-1f, 1f)).normalized).normalized;
            if (across.sqrMagnitude < 0.01f) across = Vector3.Cross(direction, Vector3.up).normalized;
            Vector3 droop = Vector3.down * length * 0.18f;

            Vector3 nearA = origin - across * width * 0.5f;
            Vector3 nearB = origin + across * width * 0.5f;
            Vector3 farA = nearA + direction * length + droop;
            Vector3 farB = nearB + direction * length + droop;

            float uNear = stemOnRight[frond] ? rect.xMax : rect.xMin;
            float uFar = stemOnRight[frond] ? rect.xMin : rect.xMax;

            int start = vertices.Count;
            vertices.Add(nearA); uvs.Add(new Vector2(uNear, rect.yMin));
            vertices.Add(nearB); uvs.Add(new Vector2(uNear, rect.yMax));
            vertices.Add(farB); uvs.Add(new Vector2(uFar, rect.yMax));
            vertices.Add(farA); uvs.Add(new Vector2(uFar, rect.yMin));
            // Soft, rounded shading: normals point out of the crown and upwards.
            foreach (Vector3 p in new[] { nearA, nearB, farB, farA })
                normals.Add(((p - crownCenter).normalized * 0.6f + Vector3.up * 0.7f).normalized);
            leafTriangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }

        // Branches, each ending in a cluster of fronds.
        int clusters = rng.Next(6, 9);
        for (int c = 0; c < clusters; c++)
        {
            float along = c == 0 ? 1f : R(0.55f, 0.95f);
            Vector3 from = Vector3.Lerp(trunkPoints[3], top, Mathf.InverseLerp(0.5f, 1f, along));
            float angle = c / (float)clusters * Mathf.PI * 2f + R(-0.4f, 0.4f);
            float reach = c == 0 ? 0.3f : R(1.6f, 3.2f);
            Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 end = from + outward * reach + Vector3.up * R(0.6f, 2.0f);

            if (c > 0)
            {
                Vector3 mid = Vector3.Lerp(from, end, 0.5f) + Vector3.up * 0.25f;
                Tube(new List<Vector3> { from, mid, end }, new List<float> { baseRadius * 0.28f, baseRadius * 0.18f, 0.03f }, 5, 1f);
            }

            int cards = rng.Next(6, 8);
            for (int k = 0; k < cards; k++)
            {
                float a = k / (float)cards * Mathf.PI * 2f + R(-0.3f, 0.3f);
                Vector3 direction = (new Vector3(Mathf.Cos(a), R(-0.15f, 0.55f), Mathf.Sin(a)) + outward * 0.5f).normalized;
                Card(end + new Vector3(R(-0.2f, 0.2f), R(-0.2f, 0.2f), R(-0.2f, 0.2f)), direction, R(1.9f, 2.9f));
            }
        }

        Mesh mesh = new Mesh { name = "Tree " + variant, subMeshCount = 2 };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(trunkTriangles, 0);
        mesh.SetTriangles(leafTriangles, 1);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return SaveMesh(mesh, "Tree_" + variant);
    }

    // ---------- Rocks, stumps, fallen wood ----------

    private static void BuildRocksAndWood(Transform root)
    {
        GameObject group = new GameObject("Rocks And Wood");
        group.transform.SetParent(root);

        Scatter(group.transform, "rock_09", 10, 1.2f, 2.6f, true, 0.12f, false);
        Scatter(group.transform, "rock_moss_set_01", 10, 1.0f, 2.2f, true, 0.1f, false);
        Scatter(group.transform, "rock_moss_set_02", 8, 1.0f, 2.2f, true, 0.1f, false);
        Scatter(group.transform, "boulder_01", 3, 0.9f, 1.4f, true, 0.15f, false);
        Scatter(group.transform, "tree_stump_01", 5, 0.9f, 1.3f, true, 0.03f, false);
        Scatter(group.transform, "dead_tree_trunk", 3, 0.9f, 1.2f, true, 0.05f, false);
        Scatter(group.transform, "dry_branches_medium_01", 8, 0.9f, 1.4f, false, 0.01f, false);
    }

    // ---------- Undergrowth ----------

    private static void BuildPlants(Transform root)
    {
        GameObject group = new GameObject("Plants");
        group.transform.SetParent(root);

        Scatter(group.transform, "fern_02", 34, 0.9f, 1.6f, false, 0.02f, true);
        Scatter(group.transform, "shrub_sorrel_01", 30, 0.9f, 1.6f, false, 0.02f, true);
        Scatter(group.transform, "weed_plant_02", 8, 0.9f, 1.4f, false, 0.02f, true);
    }

    /// <summary>
    /// Places copies of the meshes in a Poly Haven model at random spots in the playable forest.
    /// Sets of several objects (rock sets) are split so each piece is placed on its own.
    /// </summary>
    private static void Scatter(Transform parent, string id, int count, float minScale, float maxScale, bool colliders, float sink, bool cutout)
    {
        string modelPath = Nature + "/" + id + "/" + id + ".fbx";
        ModelImporter importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (importer != null && (!importer.isReadable || !importer.generateMeshLods))
        {
            importer.isReadable = true;
            importer.generateMeshLods = true; // Automatic lower-detail versions for distant objects.
            importer.SaveAndReimport();
        }

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        if (asset == null)
        {
            Debug.LogWarning("[Shooter] Missing nature model " + modelPath);
            return;
        }

        string folder = Nature + "/" + id;
        Material material = cutout
            ? CutoutMaterial("Plant_" + id, folder + "/" + id + "_diff.jpg", folder + "/" + id + "_alpha.jpg", Color.white)
            : ShooterSceneBuilder.PbrMaterial("Nature_" + id, folder, id, Color.white);
        material.enableInstancing = true;

        MeshFilter[] sources = asset.GetComponentsInChildren<MeshFilter>(true);
        if (sources.Length == 0) return;

        for (int i = 0; i < count; i++)
        {
            MeshFilter source = sources[random.Next(sources.Length)];
            if (source.sharedMesh == null) continue;

            float x = 0f, z = 0f;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                x = Range(-PlayHalfSize + 3f, PlayHalfSize - 3f);
                z = Range(-PlayHalfSize + 3f, PlayHalfSize - 3f);
                bool inClearing = x * x + z * z < 9f * 9f;
                if (!inClearing && (!colliders || FarFromTrees(x, z, 2.2f))) break;
            }

            GameObject piece = new GameObject(id);
            piece.transform.SetParent(parent);
            piece.transform.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f) * source.transform.rotation;
            piece.transform.localScale = source.transform.lossyScale * Range(minScale, maxScale);
            piece.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
            MeshRenderer renderer = piece.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (cutout) renderer.shadowCastingMode = ShadowCastingMode.Off;

            // Rest the piece on the ground, sunk in slightly.
            Bounds bounds = renderer.bounds;
            float ground = GroundHeight(x, z);
            piece.transform.position += new Vector3(x - bounds.center.x, ground - bounds.min.y - bounds.size.y * sink, z - bounds.center.z);

            if (colliders) piece.AddComponent<MeshCollider>().sharedMesh = source.sharedMesh;
        }
    }

    // ---------- Camp in the clearing ----------

    private static void BuildCamp(Transform root)
    {
        GameObject camp = new GameObject("Camp");
        camp.transform.SetParent(root);
        Transform t = camp.transform;
        const string models = ShooterSceneBuilder.PH + "/Models";

        Material hessian = ShooterSceneBuilder.TextureMaterial("hessian_230", new Color(0.85f, 0.78f, 0.6f));
        float[,] sandbags = { { 0f, 5.5f, 0f }, { -5f, 3f, 55f }, { 5f, 3f, -55f }, { -6f, -3f, 100f }, { 6f, -3f, -100f } };
        for (int i = 0; i < sandbags.GetLength(0); i++)
        {
            GameObject bag = ShooterSceneBuilder.Box("Sandbags " + (i + 1), t, OnGround(sandbags[i, 0], sandbags[i, 1], 0.45f), new Vector3(3.2f, 1f, 0.8f), hessian, 1f);
            bag.transform.rotation = Quaternion.Euler(0f, sandbags[i, 2], 0f);
        }

        Material crate = ShooterSceneBuilder.ModelMaterial("wooden_military_crate");
        float[,] crates = { { 2.5f, 0f, -4f, 10f }, { 2.5f, 0.535f, -4f, -6f }, { -3f, 0f, -5f, 80f }, { 3.8f, 0f, -3.2f, 95f } };
        for (int i = 0; i < crates.GetLength(0); i++)
            ShooterSceneBuilder.Prop(models + "/wooden_military_crate/wooden_military_crate.fbx", crate, t,
                OnGround(crates[i, 0], crates[i, 2], crates[i, 1]), crates[i, 3], 1.15f);

        Material barrel = ShooterSceneBuilder.ModelMaterial("barrel_03");
        Vector3[] barrels = { new Vector3(-4.5f, 0f, -1f), new Vector3(-5.2f, 0f, -1.7f), new Vector3(4.6f, 0f, 0.5f) };
        for (int i = 0; i < barrels.Length; i++)
            ShooterSceneBuilder.Prop(models + "/barrel_03/barrel_03.fbx", barrel, t, OnGround(barrels[i].x, barrels[i].z), i * 50f, 1f);

        Material ammo = ShooterSceneBuilder.ModelMaterial("ammo_box");
        ShooterSceneBuilder.Prop(models + "/ammo_box/ammo_box.fbx", ammo, t, OnGround(2.5f, -4f, 1.07f), 20f, 1.3f, false);
        ShooterSceneBuilder.Prop(models + "/ammo_box/ammo_box.fbx", ammo, t, OnGround(-2.2f, -4.2f), 70f, 1.3f, false);

        Material jerrycan = ShooterSceneBuilder.ModelMaterial("metal_jerrycan_green");
        ShooterSceneBuilder.Prop(models + "/metal_jerrycan_green/metal_jerrycan_green.fbx", jerrycan, t, OnGround(-4f, -2.4f), 30f, 1f, false);

        Material car = ShooterSceneBuilder.ModelMaterial("covered_car");
        ShooterSceneBuilder.Prop(models + "/covered_car/covered_car.fbx", car, t, OnGround(7.5f, -6f), 35f, 1f);
    }

    // ---------- Helpers ----------

    private static float Range(float min, float max)
    {
        return min + (float)random.NextDouble() * (max - min);
    }

    private static Mesh SaveMesh(Mesh mesh, string name)
    {
        string path = GeneratedFolder + "/" + name + ".asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    /// <summary>Double-sided, alpha-clipped foliage material. Combines a colour image and a separate alpha image.</summary>
    private static Material CutoutMaterial(string name, string diffusePath, string alphaPath, Color tint)
    {
        string combinedPath = Path.ChangeExtension(diffusePath, null) + "_rgba.png";
        if (!File.Exists(combinedPath) && File.Exists(diffusePath) && File.Exists(alphaPath))
        {
            Texture2D colour = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            colour.LoadImage(File.ReadAllBytes(diffusePath));
            Texture2D alpha = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            alpha.LoadImage(File.ReadAllBytes(alphaPath));

            Color32[] pixels = colour.GetPixels32();
            Color32[] alphaPixels = alpha.GetPixels32();
            if (alphaPixels.Length == pixels.Length)
            {
                for (int i = 0; i < pixels.Length; i++) pixels[i].a = alphaPixels[i].r;
                Texture2D combined = new Texture2D(colour.width, colour.height, TextureFormat.RGBA32, false);
                combined.SetPixels32(pixels);
                File.WriteAllBytes(combinedPath, combined.EncodeToPNG());
                Object.DestroyImmediate(combined);
            }
            Object.DestroyImmediate(colour);
            Object.DestroyImmediate(alpha);
            AssetDatabase.ImportAsset(combinedPath);
        }

        TextureImporter importer = AssetImporter.GetAtPath(combinedPath) as TextureImporter;
        if (importer != null && (!importer.mipMapsPreserveCoverage || !importer.alphaIsTransparency))
        {
            importer.alphaIsTransparency = true;
            importer.mipMapsPreserveCoverage = true;
            importer.alphaTestReferenceValue = 0.35f;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
        }

        string materialPath = ShooterSceneBuilder.MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, materialPath);
        }

        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(combinedPath);
        if (texture != null) material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", tint);
        material.SetFloat("_Smoothness", 0.15f);
        material.SetFloat("_AlphaClip", 1f);
        material.SetFloat("_Cutoff", 0.35f);
        material.SetFloat("_Cull", 0f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.SetOverrideTag("RenderType", "TransparentCutout");
        material.renderQueue = (int)RenderQueue.AlphaTest;
        material.doubleSidedGI = true;
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }
}
