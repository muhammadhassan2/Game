using System.Collections.Generic;
using Shooter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the ships anchored off the highlands coast: a container ship, a grey warship and
/// two patrol boats. Each has a generated hull with a pointed bow and a superstructure of simple parts.
/// They are scenery, out of reach beyond the shallows, and rock gently on the water.
/// </summary>
public static class ShipBuilder
{
    private const string GeneratedFolder = "Assets/Generated";

    /// <summary>Hull shape: pointed bow at +Z, square stern at -Z, narrower at the keel than at the deck.</summary>
    private static Mesh HullMesh(string name, float length, float beam, float depth)
    {
        const int stations = 14;
        List<Vector3> vertices = new List<Vector3>();
        List<int> triangles = new List<int>();
        float half = length / 2f;

        // Rings of four corners (deck left/right, keel left/right) from stern to bow.
        for (int i = 0; i <= stations; i++)
        {
            float t = i / (float)stations;
            float z = Mathf.Lerp(-half, half, t);
            float taper = t < 0.62f ? 1f : Mathf.Cos((t - 0.62f) / 0.38f * Mathf.PI * 0.5f);
            float stern = t < 0.08f ? Mathf.Lerp(0.85f, 1f, t / 0.08f) : 1f;
            float width = Mathf.Max(0.02f, beam / 2f * taper * stern);
            float rise = t > 0.8f ? (t - 0.8f) / 0.2f * depth * 0.18f : 0f; // The bow sweeps up.
            vertices.Add(new Vector3(-width, rise, z));
            vertices.Add(new Vector3(width, rise, z));
            vertices.Add(new Vector3(-width * 0.55f, -depth, z * 0.96f));
            vertices.Add(new Vector3(width * 0.55f, -depth, z * 0.96f));
        }
        for (int i = 0; i < stations; i++)
        {
            int a = i * 4, b = a + 4;
            // Deck, port side, starboard side, bottom.
            triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            triangles.AddRange(new[] { a, a + 2, b, b, a + 2, b + 2 });
            triangles.AddRange(new[] { a + 1, b + 1, a + 3, a + 3, b + 1, b + 3 });
            triangles.AddRange(new[] { a + 2, a + 3, b + 2, b + 2, a + 3, b + 3 });
        }
        // Stern plate.
        triangles.AddRange(new[] { 0, 1, 2, 2, 1, 3 });

        // Separate the faces so each is flat-shaded.
        Vector3[] flat = new Vector3[triangles.Count];
        int[] indices = new int[triangles.Count];
        for (int i = 0; i < triangles.Count; i++)
        {
            flat[i] = vertices[triangles[i]];
            indices[i] = i;
        }
        Mesh mesh = new Mesh { name = name, vertices = flat, triangles = indices };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        string path = GeneratedFolder + "/" + name + ".asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static GameObject Piece(string name, Transform parent, Vector3 centre, Vector3 size, Material material, PrimitiveType type = PrimitiveType.Cube)
    {
        GameObject piece = GameObject.CreatePrimitive(type);
        Object.DestroyImmediate(piece.GetComponent<Collider>());
        piece.name = name;
        piece.transform.SetParent(parent, false);
        piece.transform.localPosition = centre;
        piece.transform.localScale = type == PrimitiveType.Cylinder ? new Vector3(size.x, size.y / 2f, size.z) : size;
        Renderer renderer = piece.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return piece;
    }

    private static Transform Hull(string name, Transform parent, Vector3 position, float yaw, float length, float beam, float freeboard, float draught,
        Material upper, Material lower)
    {
        GameObject ship = new GameObject(name);
        ship.transform.SetParent(parent);
        ship.transform.position = position;
        ship.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        // Upper hull above the waterline, a red band below it.
        GameObject hull = new GameObject("Hull");
        hull.transform.SetParent(ship.transform, false);
        hull.transform.localPosition = new Vector3(0f, freeboard, 0f);
        hull.AddComponent<MeshFilter>().sharedMesh = HullMesh("ShipHull_" + name.Replace(" ", ""), length, beam, freeboard + draught);
        MeshRenderer renderer = hull.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = upper;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        Piece("Waterline", ship.transform, new Vector3(0f, 0.05f, -length * 0.06f), new Vector3(beam * 0.9f, 0.5f, length * 0.74f), lower);

        // Solid, so a swimmer cannot pass through the hull.
        BoxCollider solid = ship.AddComponent<BoxCollider>();
        solid.center = new Vector3(0f, (freeboard - draught) / 2f, -length * 0.04f);
        solid.size = new Vector3(beam * 0.9f, freeboard + draught, length * 0.88f);

        Bobbing bob = ship.AddComponent<Bobbing>();
        bob.height = Mathf.Lerp(0.3f, 0.12f, Mathf.InverseLerp(15f, 110f, length));
        bob.roll = Mathf.Lerp(3f, 0.8f, Mathf.InverseLerp(15f, 110f, length));
        bob.pitch = bob.roll * 0.4f;
        bob.period = Mathf.Lerp(3.5f, 8f, Mathf.InverseLerp(15f, 110f, length));
        return ship.transform;
    }

    /// <summary>Makes a big ship boardable: its large parts become solid and its deck can be climbed onto.</summary>
    private static void MakeBoardable(Transform ship, string displayName, float deck)
    {
        foreach (Renderer renderer in ship.GetComponentsInChildren<Renderer>())
        {
            Transform piece = renderer.transform;
            if (piece.parent != ship || piece.name == "Hull" || piece.name == "Waterline") continue;
            Vector3 size = piece.localScale;
            // Thin things (masts, windows, barrels) stay walk-through; they are too small to matter.
            if (Mathf.Min(size.x, size.z) < 1.5f) continue;
            piece.gameObject.AddComponent<BoxCollider>();
        }
        ShipDeck boarding = ship.gameObject.AddComponent<ShipDeck>();
        boarding.displayName = displayName;
        boarding.deckHeight = deck;

        // A big ship barely moves, so standing on its deck is steady.
        Bobbing bob = ship.GetComponent<Bobbing>();
        if (bob != null)
        {
            bob.height = 0.04f;
            bob.roll = 0.35f;
            bob.pitch = 0.12f;
            bob.period = 9f;
        }
    }

    public static void Build(Transform root, float seaLevel, float coastX)
    {
        GameObject fleet = new GameObject("Ships");
        fleet.transform.SetParent(root);
        Transform t = fleet.transform;

        Material black = ShooterSceneBuilder.FlatMaterial("ShipHullBlack", new Color(0.09f, 0.1f, 0.12f), 0.35f, 0.2f);
        Material red = ShooterSceneBuilder.FlatMaterial("ShipHullRed", new Color(0.45f, 0.12f, 0.1f), 0.3f);
        Material white = ShooterSceneBuilder.FlatMaterial("ShipWhite", new Color(0.86f, 0.86f, 0.82f), 0.4f);
        Material grey = ShooterSceneBuilder.FlatMaterial("ShipNavyGrey", new Color(0.42f, 0.46f, 0.5f), 0.4f, 0.3f);
        Material darkGrey = ShooterSceneBuilder.FlatMaterial("ShipDarkGrey", new Color(0.22f, 0.24f, 0.27f), 0.4f, 0.3f);
        Material glass = ShooterSceneBuilder.FlatMaterial("ShipGlass", new Color(0.12f, 0.2f, 0.26f), 0.9f, 0.4f);
        Material[] paints =
        {
            ShooterSceneBuilder.TextureMaterial("container_side", new Color(0.72f, 0.3f, 0.22f), "DepotContainerRed"),
            ShooterSceneBuilder.TextureMaterial("container_side", new Color(0.25f, 0.42f, 0.62f), "DepotContainerBlue"),
            ShooterSceneBuilder.TextureMaterial("container_side", new Color(0.3f, 0.5f, 0.32f), "DepotContainerGreen"),
        };

        // Container ship, broadside to the coast.
        {
            const float length = 104f, beam = 16f, deck = 5f;
            Transform ship = Hull("Container Ship", t, new Vector3(coastX + 175f, seaLevel, 70f), 8f, length, beam, deck, 3f, black, red);
            // Bridge tower at the stern.
            Piece("Tower", ship, new Vector3(0f, deck + 7f, -38f), new Vector3(9f, 14f, 9f), white);
            Piece("Bridge", ship, new Vector3(0f, deck + 15.2f, -37.5f), new Vector3(16f, 2.6f, 7f), white);
            Piece("Bridge Windows", ship, new Vector3(0f, deck + 15.4f, -33.9f), new Vector3(15f, 1.1f, 0.2f), glass);
            Piece("Funnel", ship, new Vector3(0f, deck + 17f, -43f), new Vector3(3.6f, 7f, 3.6f), red, PrimitiveType.Cylinder);
            Piece("Mast", ship, new Vector3(0f, deck + 20f, -36f), new Vector3(0.4f, 8f, 0.4f), darkGrey, PrimitiveType.Cylinder);
            Piece("Foremast", ship, new Vector3(0f, deck + 5f, 40f), new Vector3(0.4f, 10f, 0.4f), darkGrey, PrimitiveType.Cylinder);
            // Containers stacked along the deck.
            System.Random random = new System.Random(5);
            for (int row = 0; row < 5; row++)
                for (int column = 0; column < 3; column++)
                {
                    int stack = 1 + random.Next(3);
                    for (int level = 0; level < stack; level++)
                        Piece("Container", ship, new Vector3((column - 1) * 2.7f, deck + 1.3f + level * 2.6f, -26f + row * 12.6f),
                            new Vector3(2.44f, 2.6f, 12.19f), paints[random.Next(paints.Length)]);
                }
            MakeBoardable(ship, "CONTAINER SHIP", deck);
        }

        // Warship, further out and bow-on to the south.
        {
            const float length = 86f, beam = 10f, deck = 3.6f;
            Transform ship = Hull("Warship", t, new Vector3(coastX + 215f, seaLevel, -95f), 172f, length, beam, deck, 2.6f, grey, darkGrey);
            Piece("Deckhouse", ship, new Vector3(0f, deck + 2f, -4f), new Vector3(5.4f, 4f, 30f), grey);
            Piece("Bridge", ship, new Vector3(0f, deck + 5.4f, 6f), new Vector3(5.4f, 2.8f, 9f), grey);
            Piece("Bridge Windows", ship, new Vector3(0f, deck + 5.8f, 10.55f), new Vector3(5f, 0.9f, 0.2f), glass);
            Piece("Mast", ship, new Vector3(0f, deck + 11.5f, 3f), new Vector3(0.9f, 9.5f, 0.9f), darkGrey, PrimitiveType.Cylinder);
            Piece("Radar", ship, new Vector3(0f, deck + 14.5f, 3f), new Vector3(4.2f, 0.25f, 1.1f), darkGrey);
            Piece("Yardarm", ship, new Vector3(0f, deck + 12f, 3f), new Vector3(6f, 0.2f, 0.2f), darkGrey);
            Piece("Funnel", ship, new Vector3(0f, deck + 5.6f, -9f), new Vector3(3f, 3.4f, 5f), darkGrey);
            Piece("Hangar", ship, new Vector3(0f, deck + 2.6f, -24f), new Vector3(5.8f, 5.2f, 9f), grey);
            Piece("Gun Turret", ship, new Vector3(0f, deck + 1.1f, 24f), new Vector3(3.6f, 2.2f, 4.2f), grey);
            GameObject barrel = Piece("Gun Barrel", ship, new Vector3(0f, deck + 1.6f, 28.6f), new Vector3(0.28f, 5.6f, 0.28f), darkGrey, PrimitiveType.Cylinder);
            barrel.transform.localRotation = Quaternion.Euler(82f, 0f, 0f);
            Piece("Missile Box", ship, new Vector3(0f, deck + 0.9f, 16.5f), new Vector3(5f, 1.8f, 5f), darkGrey);
            MakeBoardable(ship, "WARSHIP", deck);
        }

        // Patrol boats, closer in.
        for (int i = 0; i < 2; i++)
        {
            const float length = 19f, beam = 4.6f, deck = 1.4f;
            Transform boat = Hull("Patrol Boat " + (i + 1), t, new Vector3(coastX + (i == 0 ? 78f : 96f), seaLevel, i == 0 ? -20f : 150f), i == 0 ? 205f : 320f,
                length, beam, deck, 0.9f, grey, darkGrey);
            Piece("Cabin", boat, new Vector3(0f, deck + 1.1f, -0.5f), new Vector3(3.2f, 2.2f, 5.4f), grey);
            Piece("Cabin Windows", boat, new Vector3(0f, deck + 1.5f, 2.25f), new Vector3(2.9f, 0.7f, 0.12f), glass);
            Piece("Mast", boat, new Vector3(0f, deck + 3.6f, -1.5f), new Vector3(0.18f, 3f, 0.18f), darkGrey, PrimitiveType.Cylinder);
            Piece("Gun Mount", boat, new Vector3(0f, deck + 0.5f, 5.6f), new Vector3(1f, 1f, 1f), darkGrey);
            GameObject barrel = Piece("Gun Barrel", boat, new Vector3(0f, deck + 0.9f, 6.9f), new Vector3(0.12f, 2.2f, 0.12f), darkGrey, PrimitiveType.Cylinder);
            barrel.transform.localRotation = Quaternion.Euler(84f, 0f, 0f);

            // Open helm on the cabin roof: a console, a windscreen and rails, with a clear view all round.
            float roof = deck + 2.2f;
            Piece("Helm Console", boat, new Vector3(0f, roof + 0.45f, 1.1f), new Vector3(1.3f, 0.9f, 0.4f), darkGrey);
            Piece("Helm Screen", boat, new Vector3(0f, roof + 1.1f, 1.3f), new Vector3(1.5f, 0.45f, 0.05f), glass);
            foreach (float side in new[] { -1f, 1f })
            {
                Piece("Rail", boat, new Vector3(side * 1.5f, roof + 0.9f, -0.6f), new Vector3(0.06f, 0.06f, 3.6f), darkGrey);
                Piece("Rail Post", boat, new Vector3(side * 1.5f, roof + 0.45f, 1f), new Vector3(0.06f, 0.9f, 0.06f), darkGrey);
                Piece("Rail Post", boat, new Vector3(side * 1.5f, roof + 0.45f, -2.3f), new Vector3(0.06f, 0.9f, 0.06f), darkGrey);
            }
            Transform seat = new GameObject("Helm").transform;
            seat.SetParent(boat, false);
            seat.localPosition = new Vector3(0f, roof, 0.1f);

            // The boat moves itself, so the idle rocking component comes off.
            Object.DestroyImmediate(boat.GetComponent<Bobbing>());
            Boat helm = boat.gameObject.AddComponent<Boat>();
            helm.seat = seat;
        }
    }
}
