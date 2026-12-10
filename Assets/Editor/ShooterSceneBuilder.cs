using System;
using System.Collections.Generic;
using System.IO;
using Shooter;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Builds the shooter map, player, weapons and soldier prefab using the downloaded
/// Poly Haven (PBR textures, sky, props) and Quaternius (soldier, rifle) assets.
/// Menu: Tools > Shooter > Build Scene.
/// </summary>
public static class ShooterSceneBuilder
{
    private const string ScenePath = "Assets/Scenes/Shooter.unity";
    public const string MaterialFolder = "Assets/Materials/Shooter";
    private const string PrefabFolder = "Assets/Prefabs";
    private const string AnimationFolder = "Assets/Animations";
    public const string PH = "Assets/ThirdParty/PolyHaven";
    private const string QT = "Assets/ThirdParty/Quaternius";
    private const float MapHalfSize = ForestBuilder.PlayHalfSize;

    private static readonly Dictionary<string, Mesh> meshCache = new Dictionary<string, Mesh>();
    private static Material grenadeMat;
    private static RuntimeAnimatorController soldierController;

    [MenuItem("Tools/Shooter/Build Scene")]
    public static void Build()
    {
        Directory.CreateDirectory(MaterialFolder);
        Directory.CreateDirectory(PrefabFolder);
        Directory.CreateDirectory(AnimationFolder);
        Directory.CreateDirectory("Assets/Scenes");
        AssetDatabase.Refresh();
        meshCache.Clear();

        // Remove materials from the earlier flat-colour version.
        foreach (string old in new[] { "Asphalt", "Concrete", "Plaster", "ContainerRust", "ContainerBlue", "ContainerGreen", "Wood", "Sandbag",
                     "Metal", "GunMetal", "Uniform", "Vest", "Skin", "Helmet", "HostileMark" })
            AssetDatabase.DeleteAsset(MaterialFolder + "/" + old + ".mat");

        grenadeMat = FlatMaterial("Grenade", new Color(0.16f, 0.24f, 0.13f), 0.3f);

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        PlayerSettings.runInBackground = true;
        GameObject map = ForestBuilder.Build();
        GameObject depot = DepotBuilder.Build();
        depot.SetActive(false);
        GameObject maze = MazeBuilder.Build();
        maze.SetActive(false);
        GameObject highlands = HighlandsBuilder.Build();
        highlands.SetActive(false);
        ConfigureForIntegratedGraphics();
        Camera cam = BuildPlayer(out WeaponController weapons);
        SetupSkyAndLighting();
        SetupPostProcessing(cam);
        Enemy soldierPrefab = BuildSoldierPrefab();
        weapons.grenadePrefab = BuildGrenadePrefab();

        GameObject systems = new GameObject("Game");
        systems.AddComponent<GameManager>();
        NavMeshBaker baker = systems.AddComponent<NavMeshBaker>();
        baker.mapRoot = map.transform;
        baker.boundsSize = new Vector3(MapHalfSize * 2f + 6f, 60f, MapHalfSize * 2f + 6f);
        EnemySpawner spawner = systems.AddComponent<EnemySpawner>();
        spawner.enemyPrefab = soldierPrefab;
        spawner.mapHalfSize = MapHalfSize - 5f;
        spawner.minDistanceFromPlayer = 26f;
        spawner.helicopterPrefab = BuildHelicopterPrefab();
        spawner.dronePrefab = BuildDronePrefab();

        MapManager maps = systems.AddComponent<MapManager>();
        maps.maps = new[] { map, depot, maze, highlands };
        maps.mapNames = new[] { "HALDEN FOREST", "FREIGHT DEPOT", "THE LABYRINTH", "HALDEN COAST" };
        maps.arenaCount = 2;
        maps.fogDensity = new[] { 0.013f, 0.007f, 0.016f, 0.0028f };
        maps.fogColour = new[] { new Color(0.60f, 0.68f, 0.66f), new Color(0.66f, 0.70f, 0.74f), new Color(0.56f, 0.58f, 0.6f), new Color(0.66f, 0.72f, 0.76f) };
        maps.navBounds = new[] { Vector3.zero, Vector3.zero, Vector3.zero, HighlandsBuilder.NavSize };
        maps.navCentre = new[] { Vector3.zero, Vector3.zero, Vector3.zero, HighlandsBuilder.NavCentre };
        maps.navVoxel = new[] { 0f, 0f, 0f, 0.45f };
        maps.hasWater = new[] { false, false, false, true };
        maps.waterLevel = new[] { 0f, 0f, 0f, HighlandsBuilder.SeaLevel };
        maps.waterMinX = new[] { 0f, 0f, 0f, HighlandsBuilder.SeaMinX };
        maps.baker = baker;

        BuildLoot(systems, weapons);
        BuildJeep(new Vector3(0f, 0f, -8.5f), 270f);

        BuildCampaignObjects(systems, cam);
        BuildMultiplayerObjects(systems);

        EditorSceneManager.SaveScene(scene, ScenePath);

        var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        buildScenes.RemoveAll(s => s.path == ScenePath);
        buildScenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = buildScenes.ToArray();

        AssetDatabase.SaveAssets();
        Debug.Log("[Shooter] Scene built and saved to " + ScenePath);
    }

    // ---------- Sky, lighting, post-processing ----------

    private static void SetupSkyAndLighting()
    {
        Light sun = Object.FindAnyObjectByType<Light>();
        string hdrPath = PH + "/HDRI/kloofendal_48d_partly_cloudy_puresky.hdr";

        TextureImporter importer = AssetImporter.GetAtPath(hdrPath) as TextureImporter;
        if (importer != null)
        {
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.maxTextureSize = 4096;
            importer.wrapModeU = TextureWrapMode.Repeat;
            importer.wrapModeV = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }

        Texture2D sky = AssetDatabase.LoadAssetAtPath<Texture2D>(hdrPath);
        Vector3 sunDirection = new Vector3(0.4f, 0.7f, -0.5f).normalized;

        if (sky != null)
        {
            string skyMaterialPath = MaterialFolder + "/Sky.mat";
            AssetDatabase.DeleteAsset(skyMaterialPath);
            Material skyMaterial = new Material(Shader.Find("Skybox/Panoramic"));
            skyMaterial.SetTexture("_MainTex", sky);
            skyMaterial.SetFloat("_Mapping", 1f);
            skyMaterial.SetFloat("_ImageType", 0f);
            skyMaterial.SetFloat("_Exposure", 0.9f);
            skyMaterial.SetFloat("_Rotation", 0f);
            AssetDatabase.CreateAsset(skyMaterial, skyMaterialPath);
            RenderSettings.skybox = skyMaterial;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.74f, 0.82f);
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.50f, 0.40f);
            RenderSettings.ambientGroundColor = new Color(0.20f, 0.19f, 0.14f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;

            // Find the sun in the sky image so the directional light matches it.
            RenderTexture rt = RenderTexture.GetTemporary(256, 128, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            Graphics.Blit(sky, rt);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D small = new Texture2D(256, 128, TextureFormat.RGBAFloat, false, true);
            small.ReadPixels(new Rect(0, 0, 256, 128), 0, 0);
            small.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);

            Color[] pixels = small.GetPixels();
            int best = 0;
            float bestLuminance = -1f;
            for (int i = 0; i < pixels.Length; i++)
            {
                float luminance = pixels[i].r * 0.2126f + pixels[i].g * 0.7152f + pixels[i].b * 0.0722f;
                if (luminance > bestLuminance) { bestLuminance = luminance; best = i; }
            }
            Object.DestroyImmediate(small);

            float u = (best % 256 + 0.5f) / 256f;
            float v = (best / 256 + 0.5f) / 128f;
            Vector3 direction = SkyDirection(u, v);
            if (direction.y < 0.05f) direction = SkyDirection(u, 1f - v);
            if (direction.y >= 0.05f) sunDirection = direction;
        }

        if (sun != null)
        {
            sun.transform.rotation = Quaternion.LookRotation(-sunDirection);
            sun.color = new Color(1f, 0.95f, 0.86f);
            sun.intensity = 1.6f;
            sun.shadows = LightShadows.Soft;
            RenderSettings.sun = sun;
        }

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.60f, 0.68f, 0.66f);
        RenderSettings.fogDensity = 0.013f;
        DynamicGI.UpdateEnvironment();
    }

    /// <summary>Direction for a point on a latitude-longitude sky image (matches Skybox/Panoramic).</summary>
    private static Vector3 SkyDirection(float u, float v)
    {
        float longitude = (0.5f - u) * 2f * Mathf.PI;
        float latitude = (1f - v) * Mathf.PI;
        return new Vector3(Mathf.Sin(latitude) * Mathf.Cos(longitude), Mathf.Cos(latitude), Mathf.Sin(latitude) * Mathf.Sin(longitude));
    }

    private static void SetupPostProcessing(Camera cam)
    {
        string profilePath = MaterialFolder + "/ShooterPostProcess.asset";
        AssetDatabase.DeleteAsset(profilePath);
        VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, profilePath);

        T Add<T>() where T : VolumeComponent
        {
            T component = profile.Add<T>(false);
            component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(component, profile);
            return component;
        }

        Tonemapping tonemapping = Add<Tonemapping>();
        tonemapping.mode.Override(TonemappingMode.ACES);

        Bloom bloom = Add<Bloom>();
        bloom.threshold.Override(1f);
        bloom.intensity.Override(0.35f);
        bloom.scatter.Override(0.6f);

        ColorAdjustments color = Add<ColorAdjustments>();
        color.postExposure.Override(0.35f);
        color.contrast.Override(12f);
        color.saturation.Override(-6f);

        Vignette vignette = Add<Vignette>();
        vignette.intensity.Override(0.27f);
        vignette.smoothness.Override(0.4f);

        EditorUtility.SetDirty(profile);

        GameObject volumeObject = new GameObject("Post Processing");
        Volume volume = volumeObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = profile;

        cam.allowHDR = true;
        UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
    }

    /// <summary>Render settings sized for integrated graphics (Intel UHD class).</summary>
    private static void ConfigureForIntegratedGraphics()
    {
        UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp == null) return;

        urp.shadowDistance = 40f;
        urp.shadowCascadeCount = 2;
        urp.renderScale = 0.85f;
        urp.msaaSampleCount = 1;

        SerializedObject serialized = new SerializedObject(urp);
        SerializedProperty shadowResolution = serialized.FindProperty("m_MainLightShadowmapResolution");
        if (shadowResolution != null) shadowResolution.intValue = 1024;
        SerializedProperty additionalLights = serialized.FindProperty("m_AdditionalLightShadowsSupported");
        if (additionalLights != null) additionalLights.boolValue = false;
        serialized.ApplyModifiedProperties();

        // Screen-space ambient occlusion is too expensive on this class of GPU.
        SerializedProperty renderers = serialized.FindProperty("m_RendererDataList");
        if (renderers != null)
        {
            for (int i = 0; i < renderers.arraySize; i++)
            {
                ScriptableRendererData data = renderers.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
                if (data == null) continue;
                // Ambient occlusion is removed completely. A feature that is only switched off has its
                // shaders left out of the built game, and the renderer then fails to start (black screen).
                SerializedObject dataObject = new SerializedObject(data);
                SerializedProperty features = dataObject.FindProperty("m_RendererFeatures");
                SerializedProperty featureMap = dataObject.FindProperty("m_RendererFeatureMap");
                for (int f = features.arraySize - 1; f >= 0; f--)
                {
                    Object feature = features.GetArrayElementAtIndex(f).objectReferenceValue;
                    if (feature != null && !feature.GetType().Name.Contains("AmbientOcclusion")) continue;
                    int size = features.arraySize;
                    features.DeleteArrayElementAtIndex(f);
                    if (features.arraySize == size) features.DeleteArrayElementAtIndex(f);
                    if (featureMap != null && f < featureMap.arraySize) featureMap.DeleteArrayElementAtIndex(f);
                    if (feature != null) AssetDatabase.RemoveObjectFromAsset(feature);
                }
                dataObject.ApplyModifiedProperties();
                EditorUtility.SetDirty(data);
            }
        }
        EditorUtility.SetDirty(urp);
    }

    // ---------- Campaign: menu camera, mission props, fonts, audio ----------

    private static void BuildCampaignObjects(GameObject systems, Camera playerCamera)
    {
        MissionManager missions = systems.AddComponent<MissionManager>();
        missions.titleFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/ThirdParty/Fonts/SairaStencilOne-Regular.ttf");
        missions.bodyFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/ThirdParty/Fonts/Rajdhani-SemiBold.ttf");

        // Camera that slowly circles the camp behind the home page.
        GameObject menuCameraObject = new GameObject("Menu Camera");
        Camera menuCamera = menuCameraObject.AddComponent<Camera>();
        menuCamera.fieldOfView = 55f;
        menuCamera.nearClipPlane = 0.1f;
        menuCamera.farClipPlane = 220f;
        menuCamera.allowHDR = true;
        menuCamera.depth = 5f;
        menuCameraObject.transform.position = new Vector3(17f, ForestBuilder.GroundHeight(0f, 0f) + 5f, 0f);
        UniversalAdditionalCameraData menuData = menuCamera.GetUniversalAdditionalCameraData();
        menuData.renderPostProcessing = true;
        menuData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
        missions.menuCamera = menuCamera;
        playerCamera.enabled = false;

        // Glowing column that marks the current objective.
        string beaconPath = MaterialFolder + "/ObjectiveBeacon.mat";
        AssetDatabase.DeleteAsset(beaconPath);
        Material beacon = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        beacon.SetFloat("_Surface", 1f);
        beacon.SetFloat("_Blend", 0f);
        beacon.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        beacon.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        beacon.SetFloat("_ZWrite", 0f);
        beacon.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        beacon.SetOverrideTag("RenderType", "Transparent");
        beacon.renderQueue = (int)RenderQueue.Transparent;
        beacon.SetColor("_BaseColor", new Color(1f, 0.62f, 0.16f, 0.22f));
        AssetDatabase.CreateAsset(beacon, beaconPath);
        missions.beaconMaterial = beacon;

        missions.cachePrefab = BuildCachePrefab();
        missions.radioPrefab = BuildRadioPrefab();
        missions.prisonerPrefab = BuildPrisonerPrefab();

        // Recorded audio, when the files are present in Assets/ThirdParty/Audio.
        GameAudio audio = systems.AddComponent<GameAudio>();
        audio.rifleShot = FindAudio("rifle_shot");
        audio.pistolShot = FindAudio("pistol_shot");
        audio.enemyShot = FindAudio("enemy_shot");
        audio.reload = FindAudio("reload");
        audio.explosion = FindAudio("explosion");
        audio.akShot = FindAudio("ak_shot");
        audio.heavyShot = FindAudio("heavy_shot");
        audio.rocketLaunch = FindAudio("rocket_launch");
        audio.explosions = FindAudioSet("explosion_", 4);
        audio.helicopterRotor = FindAudio("helicopter_rotor");
        AudioClip akEnemy = FindAudio("ak_enemy_shot");
        if (akEnemy != null) audio.enemyShot = akEnemy;
        audio.uiClick = FindAudio("ui_click");
        audio.forestAmbience = FindAudio("ambience_forest");
        audio.menuMusic = FindAudio("music_menu");
        audio.impact = FindAudio("impact");
        audio.bodyFall = FindAudio("body_fall");
        audio.footsteps = FindAudioSet("footstep_", 5);
        audio.ricochets = FindAudioSet("ricochet_", 4);

        systems.AddComponent<SettingsMenu>();
    }

    private static AudioClip[] FindAudioSet(string prefix, int count)
    {
        List<AudioClip> clips = new List<AudioClip>();
        for (int i = 0; i < count; i++)
        {
            AudioClip clip = FindAudio(prefix + i);
            if (clip != null) clips.Add(clip);
        }
        return clips.ToArray();
    }

    private static AudioClip FindAudio(string name)
    {
        if (!AssetDatabase.IsValidFolder("Assets/ThirdParty/Audio")) return null;
        foreach (string guid in AssetDatabase.FindAssets(name + " t:AudioClip", new[] { "Assets/ThirdParty/Audio" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == name) return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }
        return null;
    }

    /// <summary>Stack of military crates, barrels and ammo that mission 2 asks the player to blow up.</summary>
    private static GameObject BuildCachePrefab()
    {
        GameObject cache = new GameObject("Supply Cache");
        BoxCollider box = cache.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.6f, 0f);
        box.size = new Vector3(3.2f, 1.2f, 1.9f);
        NavMeshObstacle obstacle = cache.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.center = box.center;
        obstacle.size = box.size;
        obstacle.carving = true;

        Transform t = cache.transform;
        Material crate = ModelMaterial("wooden_military_crate");
        string cratePath = PH + "/Models/wooden_military_crate/wooden_military_crate.fbx";
        Prop(cratePath, crate, t, new Vector3(-0.75f, 0f, 0.35f), 4f, 1.15f, false);
        Prop(cratePath, crate, t, new Vector3(0.75f, 0f, 0.35f), -3f, 1.15f, false);
        Prop(cratePath, crate, t, new Vector3(0f, 0f, -0.4f), 8f, 1.15f, false);
        Prop(cratePath, crate, t, new Vector3(0f, 0.535f, 0.3f), -10f, 1.15f, false);
        Prop(PH + "/Models/barrel_03/barrel_03.fbx", ModelMaterial("barrel_03"), t, new Vector3(1.25f, 0f, -0.45f), 0f, 1f, false);
        Prop(PH + "/Models/barrel_03/barrel_03.fbx", ModelMaterial("barrel_03"), t, new Vector3(-1.25f, 0f, -0.45f), 60f, 1f, false);
        Prop(PH + "/Models/ammo_box/ammo_box.fbx", ModelMaterial("ammo_box"), t, new Vector3(0.1f, 1.07f, 0.3f), 25f, 1.3f, false);
        Prop(PH + "/Models/metal_jerrycan_green/metal_jerrycan_green.fbx", ModelMaterial("metal_jerrycan_green"), t, new Vector3(-0.6f, 0f, -0.9f), 30f, 1f, false);

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(cache, PrefabFolder + "/SupplyCache.prefab");
        Object.DestroyImmediate(cache);
        return prefab;
    }

    /// <summary>Field radio on a crate: the intel objective in mission 3.</summary>
    private static GameObject BuildRadioPrefab()
    {
        GameObject station = new GameObject("Field Radio");
        BoxCollider box = station.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.5f, 0f);
        box.size = new Vector3(1.5f, 1f, 0.7f);
        NavMeshObstacle obstacle = station.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.center = box.center;
        obstacle.size = box.size;
        obstacle.carving = true;

        Transform t = station.transform;
        Prop(PH + "/Models/wooden_military_crate/wooden_military_crate.fbx", ModelMaterial("wooden_military_crate"), t, Vector3.zero, 0f, 1.15f, false);
        Prop(PH + "/Models/vintage_radio_transceiver/vintage_radio_transceiver.fbx", ModelMaterial("vintage_radio_transceiver"), t,
            new Vector3(0f, 0.535f, 0f), 0f, 1f, false);
        Prop(PH + "/Models/ammo_box/ammo_box.fbx", ModelMaterial("ammo_box"), t, new Vector3(0.95f, 0f, 0.1f), 15f, 1.3f, false);

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(station, PrefabFolder + "/FieldRadio.prefab");
        Object.DestroyImmediate(station);
        return prefab;
    }

    // ---------- Multiplayer: network manager, player prefab, match prefab ----------

    private static void BuildMultiplayerObjects(GameObject systems)
    {
        GameObject netPlayer = BuildNetPlayerPrefab();

        GameObject matchObject = new GameObject("NetMatch");
        matchObject.AddComponent<NetworkObject>();
        matchObject.AddComponent<NetMatch>();
        GameObject matchPrefab = PrefabUtility.SaveAsPrefabAsset(matchObject, PrefabFolder + "/NetMatch.prefab");
        Object.DestroyImmediate(matchObject);

        GameObject networkObject = new GameObject("Network");
        NetworkManager network = networkObject.AddComponent<NetworkManager>();
        UnityTransport transport = networkObject.AddComponent<UnityTransport>();
        if (network.NetworkConfig == null) network.NetworkConfig = new NetworkConfig();
        network.NetworkConfig.NetworkTransport = transport;
        network.NetworkConfig.PlayerPrefab = netPlayer;
        network.NetworkConfig.EnableSceneManagement = false;
        network.NetworkConfig.ConnectionApproval = true;
        network.NetworkConfig.TickRate = 30;
        network.RunInBackground = true;

        MultiplayerManager multiplayer = systems.AddComponent<MultiplayerManager>();
        multiplayer.netPlayerPrefab = netPlayer;
        multiplayer.netMatchPrefab = matchPrefab;
        multiplayer.corpsePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabFolder + "/Soldier.prefab");
    }

    /// <summary>What other players see: the soldier model with a rifle, driven by the owner's synced state.</summary>
    private static GameObject BuildNetPlayerPrefab()
    {
        const string RB = "Assets/ThirdParty/Rocketbox";
        string fbxPath = RB + "/Military_Male_01/Military_Male_01.fbx";
        string textures = RB + "/Military_Male_01/Textures/sm002_";

        GameObject root = new GameObject("NetPlayer");
        root.AddComponent<NetworkObject>();
        NetPlayer player = root.AddComponent<NetPlayer>();
        CapsuleCollider body = root.AddComponent<CapsuleCollider>();
        body.center = new Vector3(0f, 0.75f, 0f);
        body.height = 1.5f;
        body.radius = 0.3f;
        player.bodyCollider = body;

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (asset != null)
        {
            GameObject avatar = new GameObject("Avatar");
            avatar.transform.SetParent(root.transform, false);
            player.avatar = avatar;

            GameObject model = Object.Instantiate(asset, avatar.transform);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = asset.transform.localRotation;

            SkinnedMeshRenderer skin = model.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skin != null)
            {
                Material[] materials = skin.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    string slot = materials[i] != null ? materials[i].name : "";
                    if (slot.Contains("body")) materials[i] = SkinMaterial("Soldier_Body", textures + "body_color_acu.tga", textures + "body_normal.tga");
                    else if (slot.Contains("head")) materials[i] = SkinMaterial("Soldier_Head", textures + "head_color.tga", textures + "head_normal.tga");
                    else if (slot.Contains("helmet")) materials[i] = SkinMaterial("Soldier_Helmet", textures + "helmet_color_acu.tga", textures + "helmet_normal.tga");
                    else if (slot.Contains("equipment")) materials[i] = SkinMaterial("Soldier_Equipment", textures + "equipment_color_acu.tga", textures + "equipment_normal.tga");
                    else if (slot.Contains("knife")) materials[i] = SkinMaterial("Soldier_Knife", textures + "combat_knife_color.tga", null);
                }
                skin.sharedMaterials = materials;
                player.tintRenderers = new Renderer[] { skin };
            }

            Animator animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            // Same run and idle controller as the AI soldiers.
            RuntimeAnimatorController controller = soldierController != null
                ? soldierController
                : AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(AnimationFolder + "/Soldier.controller");
            if (controller == null) Debug.LogWarning("[Shooter] Network player has no animation controller.");
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            player.animator = animator;

            Transform Bone(string name) => FindChild(model.transform, "Bip01 " + name);
            Transform chest = Bone("Spine2");
            Transform rifle = ViewModel("Rifle", avatar.transform, M4Path, new Vector3(0f, 180f, 0f), 1f, M4Material(), null, out Vector3 rifleExtents);
            rifle.position = new Vector3(0.09f, 1.30f, 0.33f);
            rifle.rotation = Quaternion.Euler(3f, -12f, 0f);
            Transform rightGrip = new GameObject("Right Grip").transform;
            rightGrip.SetParent(rifle, false);
            rightGrip.localPosition = new Vector3(0f, -0.06f, -0.15f);
            Transform leftGrip = new GameObject("Left Grip").transform;
            leftGrip.SetParent(rifle, false);
            leftGrip.localPosition = new Vector3(0f, -0.015f, 0.12f);
            Transform muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(rifle, false);
            muzzle.localPosition = new Vector3(0f, rifleExtents.y * 0.45f, rifleExtents.z);
            player.muzzle = muzzle;
            if (chest != null) rifle.SetParent(chest, true);

            // SoldierRig sits on the avatar so it positions the model relative to the player root.
            SoldierRig rig = avatar.AddComponent<SoldierRig>();
            rig.animator = animator;
            rig.body = skin;
            rig.model = model.transform;
            rig.rootBone = FindChild(model.transform, "Bip01");
            rig.rifle = rifle;
            rig.rightGrip = rightGrip;
            rig.leftGrip = leftGrip;
            rig.rightUpperArm = Bone("R UpperArm"); rig.rightForearm = Bone("R Forearm"); rig.rightHand = Bone("R Hand");
            rig.leftUpperArm = Bone("L UpperArm"); rig.leftForearm = Bone("L Forearm"); rig.leftHand = Bone("L Hand");
            rig.pelvis = Bone("Pelvis"); rig.chest = chest; rig.head = Bone("Head");
            rig.rightThigh = Bone("R Thigh"); rig.rightCalf = Bone("R Calf"); rig.rightFoot = Bone("R Foot");
            rig.leftThigh = Bone("L Thigh"); rig.leftCalf = Bone("L Calf"); rig.leftFoot = Bone("L Foot");
            player.rig = rig;

            Transform headBone = rig.head;
            GameObject headHitbox = new GameObject("Head Hitbox");
            headHitbox.transform.SetParent(headBone != null ? headBone : root.transform, false);
            headHitbox.transform.position = (headBone != null ? headBone.position : new Vector3(0f, 1.62f, 0f)) + Vector3.up * 0.09f;
            SphereCollider headCollider = headHitbox.AddComponent<SphereCollider>();
            headCollider.radius = 0.14f / Mathf.Max(0.0001f, headHitbox.transform.lossyScale.x);
            headHitbox.AddComponent<HeadHitbox>();
            player.headCollider = headCollider;
        }

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/NetPlayer.prefab");
        Object.DestroyImmediate(root);
        return prefab;
    }

    // ---------- Player and weapons ----------

    private static Camera BuildPlayer(out WeaponController weapons)
    {
        GameObject player = new GameObject("Player");
        player.transform.position = new Vector3(0f, ForestBuilder.GroundHeight(0f, 0f) + 0.1f, 0f);
        CharacterController body = player.AddComponent<CharacterController>();
        body.height = 1.8f;
        body.radius = 0.35f;
        body.center = new Vector3(0f, 0.9f, 0f);
        PlayerController controller = player.AddComponent<PlayerController>();

        Camera cam = Camera.main;
        if (cam == null)
        {
            GameObject camObject = new GameObject("Main Camera");
            camObject.tag = "MainCamera";
            cam = camObject.AddComponent<Camera>();
            camObject.AddComponent<AudioListener>();
        }
        cam.transform.SetParent(player.transform);
        cam.transform.localPosition = new Vector3(0f, 1.65f, 0f);
        cam.transform.localRotation = Quaternion.identity;
        cam.nearClipPlane = 0.03f;
        cam.farClipPlane = 220f;
        cam.fieldOfView = 75f;
        controller.cameraPivot = cam.transform;

        weapons = cam.gameObject.AddComponent<WeaponController>();

        // Building: wooden walls, floors and ramps, with a see-through blueprint while choosing the spot.
        BuildController builder = cam.gameObject.AddComponent<BuildController>();
        builder.woodMaterial = TextureMaterial("weathered_brown_planks", Color.white, "BuildWood");
        builder.ghostMaterial = BlueprintMaterial();
        weapons.arcMaterial = UnlitMaterial("GrenadeArc", new Color(1f, 0.8f, 0.25f, 0.55f), true);

        // How far each weapon is raised when aiming so its iron sights sit on the centre of the screen.
        const float rifleSightRaise = 0.012f;
        const float pistolSightRaise = 0.004f;
        const float marksmanSightRaise = 0.0f;
        const float akSightRaise = 0.008f;

        // Assault rifle: CC0 M4A1 from OpenGameArt, barrel along -Z in the file.
        Transform rifle = ViewModel("Rifle", cam.transform, M4Path, new Vector3(0f, 180f, 0f), 1f, M4Material(), null, out Vector3 rifleExtents);
        Transform rifleMuzzle = new GameObject("Muzzle").transform;
        rifleMuzzle.SetParent(rifle, false);
        rifleMuzzle.localPosition = new Vector3(0f, rifleExtents.y * 0.45f, rifleExtents.z);

        // Pistol: Poly Haven service pistol, barrel along -X in the file. Keep only the assembled "a" parts.
        Material pistolMat = ModelMaterial("service_pistol");
        Transform pistol = ViewModel("Pistol", cam.transform, PH + "/Models/service_pistol/service_pistol.fbx", new Vector3(0f, 90f, 0f), 1f, pistolMat,
            n => n.EndsWith("_a"), out Vector3 pistolExtents);
        Transform pistolMuzzle = new GameObject("Muzzle").transform;
        pistolMuzzle.SetParent(pistol, false);
        pistolMuzzle.localPosition = new Vector3(0f, pistolExtents.y * 0.6f, pistolExtents.z);

        // Marksman rifle: the user's own sniper rifle model (scope, bipod, box magazine), barrel along -X in the file.
        // Its parts are coloured by material name (see GunMaterial).
        Transform marksman = ViewModel("Marksman Rifle", cam.transform, SniperPath, SniperEuler, SniperScale, null, null, out Vector3 marksmanExtents);
        Transform marksmanMuzzle = new GameObject("Muzzle").transform;
        marksmanMuzzle.SetParent(marksman, false);
        marksmanMuzzle.localPosition = new Vector3(0f, marksmanExtents.y * 0.43f, marksmanExtents.z);

        // AK-74M: "AK-74 HDRP" from the Unity Asset Store (Creation Wasteland), real size, barrel along +Z.
        Transform ak = ViewModel("AK", cam.transform, Ak74Path, Vector3.zero, 1f, Ak74Material(), n => n != "mag_elevator", out Vector3 akExtents);
        Transform akMuzzle = new GameObject("Muzzle").transform;
        akMuzzle.SetParent(ak, false);
        akMuzzle.localPosition = new Vector3(0f, akExtents.y * 0.6f, akExtents.z);

        // Rocket launcher: a simple tube, built from parts.
        Transform launcher = LauncherModel("Rocket Launcher", cam.transform);
        Transform launcherMuzzle = new GameObject("Muzzle").transform;
        launcherMuzzle.SetParent(launcher, false);
        launcherMuzzle.localPosition = new Vector3(0f, 0f, 0.6f);

        weapons.weapons = new[]
        {
            new WeaponController.Weapon
            {
                displayName = "Assault Rifle", model = rifle, muzzle = rifleMuzzle,
                hipPosition = new Vector3(0.14f, -rifleExtents.y - 0.06f, 0.44f),
                adsPosition = new Vector3(0f, -rifleExtents.y + rifleSightRaise, 0.4f),
                ejectPosition = new Vector3(0.03f, rifleExtents.y * 0.3f, 0.02f),
                automatic = true, damage = 34f, headshotMultiplier = 2.5f, fireRate = 10.5f, magazineSize = 30, reserveAmmo = 150,
                reloadTime = 1.9f, hipSpread = 2.2f, adsSpread = 0.2f, recoilPitch = 1.05f, recoilYaw = 0.45f, adsFov = 48f,
                muzzleFlashSize = 0.24f,
            },
            new WeaponController.Weapon
            {
                displayName = "Pistol", model = pistol, muzzle = pistolMuzzle,
                hipPosition = new Vector3(0.13f, -pistolExtents.y - 0.055f, 0.42f),
                adsPosition = new Vector3(0f, -pistolExtents.y + pistolSightRaise, 0.36f),
                ejectPosition = new Vector3(0.015f, pistolExtents.y * 0.6f, 0f),
                automatic = false, pistolSound = true, damage = 45f, headshotMultiplier = 2.5f, fireRate = 6f, magazineSize = 12, reserveAmmo = 60,
                reloadTime = 1.3f, hipSpread = 1.4f, adsSpread = 0.3f, recoilPitch = 2.1f, recoilYaw = 0.6f, adsFov = 60f,
                muzzleFlashSize = 0.16f,
            },
            new WeaponController.Weapon
            {
                displayName = "Marksman Rifle", model = marksman, muzzle = marksmanMuzzle,
                hipPosition = new Vector3(0.14f, -marksmanExtents.y - 0.01f, 0.56f),
                adsPosition = new Vector3(0f, -marksmanExtents.y + marksmanSightRaise, 0.52f),
                ejectPosition = new Vector3(0.03f, marksmanExtents.y * 0.5f, -0.1f),
                automatic = false, heavySound = true, shotPitch = 1f, damage = 95f, headshotMultiplier = 2.5f, fireRate = 1.3f, magazineSize = 5, reserveAmmo = 30,
                reloadTime = 2.4f, hipSpread = 3.2f, adsSpread = 0.02f, recoilPitch = 3.4f, recoilYaw = 0.8f, adsFov = 13f,
                muzzleFlashSize = 0.3f, startOwned = false, scoped = true, unlockLevel = Progression.MarksmanFromStart,
            },
            new WeaponController.Weapon
            {
                displayName = "AK-74", model = ak, muzzle = akMuzzle,
                hipPosition = new Vector3(0.15f, -akExtents.y - 0.05f, 0.5f),
                adsPosition = new Vector3(0f, -akExtents.y + akSightRaise, 0.46f),
                ejectPosition = new Vector3(0.03f, akExtents.y * 0.6f, -0.02f),
                automatic = true, akSound = true, shotPitch = 1f, damage = 46f, headshotMultiplier = 2.5f, fireRate = 8.5f, magazineSize = 30, reserveAmmo = 120,
                reloadTime = 2.3f, hipSpread = 2.7f, adsSpread = 0.3f, recoilPitch = 1.55f, recoilYaw = 0.75f, adsFov = 50f,
                muzzleFlashSize = 0.3f, startOwned = false, unlockLevel = Progression.AkFromStart,
            },
            new WeaponController.Weapon
            {
                displayName = "Rocket Launcher", model = launcher, muzzle = launcherMuzzle,
                hipPosition = new Vector3(0.2f, -0.13f, 0.3f),
                adsPosition = new Vector3(0.11f, -0.075f, 0.22f),
                automatic = false, launcher = true, damage = 420f, fireRate = 0.8f, magazineSize = 1, reserveAmmo = 4,
                reloadTime = 2.8f, hipSpread = 1f, adsSpread = 0.2f, recoilPitch = 3.5f, recoilYaw = 1f, adsFov = 55f,
                muzzleFlashSize = 0.5f, startOwned = false, unlockLevel = Progression.LauncherFromStart,
            },
        };
        // Hand placement on each weapon, relative to the centre of the model (forward is +Z).
        // Position = wrist; "fingers" = where the hand points; "back" = direction the back of the hand faces.
        Vector3 triggerFingers = new Vector3(0f, 0.3f, 1f), triggerBack = new Vector3(1f, 0.15f, 0f);
        Vector3 supportFingers = new Vector3(0.75f, 0.2f, 0.6f), supportBack = new Vector3(0.1f, -1f, 0.1f);
        AddGrips(weapons.weapons[0], new Vector3(0.02f, -0.125f, -0.225f), triggerFingers, triggerBack,
            new Vector3(-0.055f, -0.07f, 0.09f), supportFingers, supportBack);
        AddGrips(weapons.weapons[1], new Vector3(0.018f, -0.1f, -0.135f), triggerFingers, triggerBack,
            new Vector3(-0.06f, -0.09f, -0.1f), new Vector3(0.75f, 0.25f, 0.6f), new Vector3(-0.55f, -0.45f, 0.7f));
        AddGrips(weapons.weapons[2], new Vector3(0.02f, -0.045f, -0.31f), new Vector3(0f, 0.15f, 1f), triggerBack,
            new Vector3(-0.055f, -0.005f, 0.06f), supportFingers, supportBack);
        AddGrips(weapons.weapons[3], new Vector3(0.02f, -0.1f, -0.2f), triggerFingers, triggerBack,
            new Vector3(-0.055f, -0.03f, 0.2f), supportFingers, supportBack);
        AddGrips(weapons.weapons[4], new Vector3(0.01f, -0.13f, -0.02f), triggerFingers, triggerBack,
            new Vector3(-0.03f, -0.1f, 0.24f), supportFingers, supportBack);
        // Optional scopes (T in game). The marksman rifle's own scope is fixed.
        weapons.weapons[0].scopeModel = ScopeModel(rifle, new Vector3(0f, rifleExtents.y + 0.028f, -0.03f));
        weapons.weapons[0].scopeFov = 20f;
        weapons.weapons[3].scopeModel = ScopeModel(ak, new Vector3(0f, akExtents.y * 0.85f + 0.032f, -0.08f));
        weapons.weapons[3].scopeFov = 22f;
        // A compact sight for the pistol and a full one for the launcher.
        weapons.weapons[1].scopeModel = ScopeModel(pistol, new Vector3(0f, pistolExtents.y + 0.02f, -0.02f), 0.55f);
        weapons.weapons[1].scopeFov = 34f;
        weapons.weapons[4].scopeModel = ScopeModel(launcher, new Vector3(0f, 0.088f, 0.12f));
        weapons.weapons[4].scopeFov = 26f;
        // Magazines for the reload animation.
        // The M4 model has its own magazine part; the pistol and marksman rifle get simple ones.
        foreach (Transform part in rifle.GetComponentsInChildren<Transform>(true))
            if (part.name == "Magazine") weapons.weapons[0].magazine = part;
        foreach (Transform part in ak.GetComponentsInChildren<Transform>(true))
            if (part.name == "mag") weapons.weapons[3].magazine = part;

        weapons.weapons[1].magazine = Part("Magazine", pistol, new Vector3(0f, -0.04f, -0.062f), new Vector3(0.02f, 0.1f, 0.034f),
            GunMaterial("DarkGrey"));
        weapons.weapons[1].magazine.localRotation = Quaternion.Euler(14f, 0f, 0f);
        weapons.weapons[1].magazineOutOffset = new Vector3(-0.03f, -0.24f, -0.04f);
        weapons.weapons[1].magazineHandOffset = new Vector3(-0.03f, -0.07f, -0.02f);

        // The sniper rifle has its own box magazine.
        foreach (Transform part in marksman.GetComponentsInChildren<Transform>(true))
            if (part.name == "Magazine") weapons.weapons[2].magazine = part;
        weapons.weapons[2].magazineOutOffset = new Vector3(-0.05f, -0.26f, 0.01f);

        foreach (WeaponController.Weapon weapon in weapons.weapons)
            if (weapon.magazine != null)
                foreach (Renderer renderer in weapon.magazine.GetComponentsInChildren<Renderer>(true)) renderer.shadowCastingMode = ShadowCastingMode.Off;

        BuildFirstPersonArms(cam);

        rifle.localPosition = weapons.weapons[0].hipPosition;
        pistol.localPosition = weapons.weapons[1].hipPosition;
        marksman.localPosition = weapons.weapons[2].hipPosition;
        ak.localPosition = weapons.weapons[3].hipPosition;
        launcher.localPosition = weapons.weapons[4].hipPosition;
        launcher.gameObject.SetActive(false);
        pistol.gameObject.SetActive(false);
        marksman.gameObject.SetActive(false);
        ak.gameObject.SetActive(false);
        return cam;
    }

    private const string Ak74Path = "Assets/ThirdParty/ColdWarWeapons/AK74M/ak74m_unity.fbx";

    /// <summary>The AK-74M's own textures on a URP material (the package ships an HDRP one, which would not render here).</summary>
    private static Material Ak74Material()
    {
        const string folder = "Assets/ThirdParty/ColdWarWeapons/AK74M/ak74m_";
        Material material = FlatMaterial("AK74M", Color.white, 1f);
        Texture2D color = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "AlbedoTransparency.png");
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "Normal.png");
        Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "MetallicSmoothness.png");
        Texture2D occlusion = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "AO.png");
        if (color != null) material.SetTexture("_BaseMap", color);
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
        }
        if (mask != null)
        {
            material.SetTexture("_MetallicGlossMap", mask);
            material.SetFloat("_Smoothness", 0.85f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
        }
        if (occlusion != null)
        {
            material.SetTexture("_OcclusionMap", occlusion);
            material.EnableKeyword("_OCCLUSIONMAP");
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>A telescopic sight on two ring mounts, hidden until the player fits it.</summary>
    private static Transform ScopeModel(Transform weapon, Vector3 localPosition, float scale = 1f)
    {
        Transform root = new GameObject("Scope").transform;
        root.SetParent(weapon, false);
        root.localPosition = localPosition;
        root.localScale = Vector3.one * scale;
        Material black = GunMaterial("DarkGrey");
        Material glass = FlatMaterial("ScopeGlass", new Color(0.1f, 0.16f, 0.22f), 0.95f, 0.6f);

        void Tube(string part, float z, float diameter, float length, Material material)
        {
            GameObject piece = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(piece.GetComponent<Collider>());
            piece.name = part;
            piece.transform.SetParent(root, false);
            piece.transform.localPosition = new Vector3(0f, 0f, z);
            piece.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            piece.transform.localScale = new Vector3(diameter, length / 2f, diameter);
            Renderer renderer = piece.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        Tube("Body", 0f, 0.026f, 0.2f, black);
        Tube("Front Bell", 0.12f, 0.04f, 0.07f, black);
        Tube("Front Lens", 0.156f, 0.034f, 0.004f, glass);
        Tube("Eyepiece", -0.115f, 0.034f, 0.05f, black);
        Tube("Rear Lens", -0.141f, 0.028f, 0.004f, glass);
        foreach (float z in new[] { -0.05f, 0.05f })
        {
            Part("Ring", root, new Vector3(0f, -0.006f, z), new Vector3(0.034f, 0.034f, 0.014f), black).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Part("Mount", root, new Vector3(0f, -0.022f, z), new Vector3(0.016f, 0.018f, 0.02f), black).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
        Part("Turret", root, new Vector3(0f, 0.018f, 0f), new Vector3(0.016f, 0.014f, 0.016f), black).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        root.gameObject.SetActive(false);
        return root;
    }

    /// <summary>Shoulder-fired rocket launcher: a tube with a flared back, a warhead, sights and two grips.</summary>
    private static Transform LauncherModel(string name, Transform parent)
    {
        Transform root = new GameObject(name).transform;
        root.SetParent(parent, false);
        Material green = FlatMaterial("LauncherGreen", new Color(0.19f, 0.23f, 0.13f), 0.35f, 0.2f);
        Material dark = GunMaterial("DarkGrey");
        Material wood = GunMaterial("Wood");

        Transform Tube(string part, Vector3 position, float diameter, float length, Material material, PrimitiveType type = PrimitiveType.Cylinder)
        {
            GameObject piece = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(piece.GetComponent<Collider>());
            piece.name = part;
            piece.transform.SetParent(root, false);
            piece.transform.localPosition = position;
            piece.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            piece.transform.localScale = new Vector3(diameter, length / 2f, diameter);
            Renderer renderer = piece.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return piece.transform;
        }

        Tube("Tube", new Vector3(0f, 0f, 0f), 0.085f, 0.95f, green);
        Tube("Front Ring", new Vector3(0f, 0f, 0.46f), 0.1f, 0.05f, dark);
        Tube("Heat Shield", new Vector3(0f, 0f, 0.02f), 0.1f, 0.3f, wood);
        Tube("Rear Flare", new Vector3(0f, 0f, -0.5f), 0.14f, 0.12f, dark);
        Tube("Warhead", new Vector3(0f, 0f, 0.6f), 0.11f, 0.22f, green, PrimitiveType.Capsule);
        Tube("Warhead Tip", new Vector3(0f, 0f, 0.72f), 0.04f, 0.1f, dark);
        foreach (Renderer renderer in new[]
                 {
                     Part("Grip", root, new Vector3(0f, -0.1f, 0.02f), new Vector3(0.035f, 0.12f, 0.045f), dark).GetComponent<Renderer>(),
                     Part("Fore Grip", root, new Vector3(0f, -0.09f, 0.24f), new Vector3(0.035f, 0.1f, 0.04f), wood).GetComponent<Renderer>(),
                     Part("Trigger Guard", root, new Vector3(0f, -0.06f, 0.07f), new Vector3(0.02f, 0.02f, 0.08f), dark).GetComponent<Renderer>(),
                     Part("Rear Sight", root, new Vector3(0f, 0.065f, -0.08f), new Vector3(0.02f, 0.05f, 0.02f), dark).GetComponent<Renderer>(),
                     Part("Front Sight", root, new Vector3(0f, 0.065f, 0.4f), new Vector3(0.012f, 0.05f, 0.012f), dark).GetComponent<Renderer>(),
                 })
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        return root;
    }

    // ---------- Loot: pickups and supply crates ----------

    private static void BuildLoot(GameObject systems, WeaponController weapons)
    {
        LootManager loot = systems.AddComponent<LootManager>();
        Material wood = TextureMaterial("weathered_brown_planks", Color.white, "BuildWood");
        Material white = FlatMaterial("MedkitWhite", new Color(0.9f, 0.9f, 0.88f), 0.4f);
        Material red = FlatMaterial("MedkitRed", new Color(0.8f, 0.08f, 0.06f), 0.4f);

        loot.ammoPrefab = BuildPickupPrefab("Pickup_Ammo", Pickup.Type.Ammo, new Color(1f, 0.75f, 0.2f), visual =>
        {
            ViewModel("Ammo Box", visual, PH + "/Models/ammo_box/ammo_box.fbx", Vector3.zero, 2.2f, ModelMaterial("ammo_box"), null, out _);
        });
        loot.healthPrefab = BuildPickupPrefab("Pickup_Health", Pickup.Type.Health, new Color(0.3f, 1f, 0.4f), visual =>
        {
            Part("Case", visual, Vector3.zero, new Vector3(0.36f, 0.26f, 0.2f), white);
            foreach (float z in new[] { 0.101f, -0.101f })
            {
                Part("Cross", visual, new Vector3(0f, 0f, z), new Vector3(0.2f, 0.06f, 0.004f), red);
                Part("Cross", visual, new Vector3(0f, 0f, z), new Vector3(0.06f, 0.2f, 0.004f), red);
            }
            Part("Handle", visual, new Vector3(0f, 0.15f, 0f), new Vector3(0.14f, 0.04f, 0.04f), red);
        });
        loot.grenadePrefab = BuildPickupPrefab("Pickup_Grenade", Pickup.Type.Grenade, new Color(1f, 0.35f, 0.2f), visual =>
        {
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.name = "Body";
            body.transform.SetParent(visual, false);
            body.transform.localScale = new Vector3(0.2f, 0.25f, 0.2f);
            body.GetComponent<Renderer>().sharedMaterial = grenadeMat;
            Part("Fuse", visual, new Vector3(0f, 0.15f, 0f), new Vector3(0.07f, 0.08f, 0.07f), GunMaterial("Grey2"));
        });
        loot.materialsPrefab = BuildPickupPrefab("Pickup_Materials", Pickup.Type.Materials, new Color(0.4f, 0.7f, 1f), visual =>
        {
            Part("Plank", visual, new Vector3(0f, -0.07f, 0f), new Vector3(0.6f, 0.06f, 0.16f), wood);
            Part("Plank", visual, new Vector3(0f, 0f, 0.02f), new Vector3(0.6f, 0.06f, 0.16f), wood).localRotation = Quaternion.Euler(0f, 12f, 0f);
            Part("Plank", visual, new Vector3(0f, 0.07f, -0.02f), new Vector3(0.6f, 0.06f, 0.16f), wood).localRotation = Quaternion.Euler(0f, -9f, 0f);
        });

        // Weapons that have to be found: one pickup per weapon the player does not start with.
        loot.weaponPrefabs = new Pickup[weapons.weapons.Length];
        Color weaponGlow = new Color(1f, 1f, 1f);
        loot.weaponPrefabs[2] = BuildPickupPrefab("Pickup_Marksman", Pickup.Type.Weapon, weaponGlow, visual =>
        {
            ViewModel("Marksman Rifle", visual, SniperPath, SniperEuler, SniperScale, null, null, out _);
        });
        loot.weaponPrefabs[3] = BuildPickupPrefab("Pickup_AK", Pickup.Type.Weapon, weaponGlow, visual =>
        {
            ViewModel("AK", visual, Ak74Path, Vector3.zero, 1f, Ak74Material(), null, out _);
        });
        loot.weaponPrefabs[4] = BuildPickupPrefab("Pickup_Launcher", Pickup.Type.Weapon, weaponGlow, visual =>
        {
            LauncherModel("Rocket Launcher", visual);
        });
        loot.weaponPrefabs[2].weaponIndex = 2;
        loot.weaponPrefabs[3].weaponIndex = 3;
        loot.weaponPrefabs[4].weaponIndex = 4;

        Killstreaks streaks = systems.AddComponent<Killstreaks>();
        streaks.planePrefab = BuildCargoPlanePrefab();
        streaks.markerMaterial = UnlitMaterial("AirstrikeMarker", new Color(1f, 0.15f, 0.1f, 0.22f), true);
        EditorUtility.SetDirty(loot.weaponPrefabs[2]);
        EditorUtility.SetDirty(loot.weaponPrefabs[3]);

        loot.cratePrefab = BuildLootCratePrefab();
    }

    /// <summary>Unlit colour, optionally see-through. Used for glows and lamps.</summary>
    private static Material UnlitMaterial(string name, Color colour, bool transparent)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", colour);
        if (transparent)
        {
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetOverrideTag("RenderType", "Transparent");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>A pickup: a spinning model above a coloured disc on the ground.</summary>
    private static Pickup BuildPickupPrefab(string name, Pickup.Type type, Color glow, Action<Transform> fill)
    {
        GameObject root = new GameObject(name);
        Pickup pickup = root.AddComponent<Pickup>();
        pickup.type = type;

        Transform visual = new GameObject("Visual").transform;
        visual.SetParent(root.transform, false);
        visual.localPosition = new Vector3(0f, 0.6f, 0f);
        fill(visual);
        pickup.visual = visual;

        GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Object.DestroyImmediate(disc.GetComponent<Collider>());
        disc.name = "Glow";
        disc.transform.SetParent(root.transform, false);
        disc.transform.localPosition = new Vector3(0f, 0.06f, 0f);
        disc.transform.localScale = new Vector3(0.9f, 0.012f, 0.9f);
        Renderer discRenderer = disc.GetComponent<Renderer>();
        discRenderer.sharedMaterial = UnlitMaterial(name + "_Glow", new Color(glow.r, glow.g, glow.b, 0.55f), true);
        discRenderer.shadowCastingMode = ShadowCastingMode.Off;

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>()) renderer.shadowCastingMode = ShadowCastingMode.Off;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/" + name + ".prefab");
        Object.DestroyImmediate(root);
        return prefab.GetComponent<Pickup>();
    }

    /// <summary>Closed military crate with a spinning marker above it until it has been opened.</summary>
    private static LootCrate BuildLootCratePrefab()
    {
        GameObject root = new GameObject("Loot Crate");
        LootCrate crate = root.AddComponent<LootCrate>();

        string modelPath = PH + "/Models/old_military_crate/old_military_crate.fbx";
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        Vector3 size = new Vector3(1.3f, 0.44f, 0.74f);
        if (asset != null)
        {
            GameObject model = Object.Instantiate(asset, root.transform);
            model.name = "Model";
            model.transform.localScale = asset.transform.localScale * 1.6f;
            // The file holds two crates; keep the closed one.
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.name.EndsWith("_a")) { Object.DestroyImmediate(renderer.gameObject); continue; }
                renderer.sharedMaterial = ModelMaterial("old_military_crate");
            }
            Bounds bounds = WorldBounds(model);
            model.transform.position -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            size = bounds.size;
            crate.renderers = model.GetComponentsInChildren<Renderer>();
        }
        else
        {
            Transform box = Part("Model", root.transform, new Vector3(0f, size.y / 2f, 0f), size, TextureMaterial("weathered_brown_planks", Color.white, "BuildWood"));
            crate.renderers = new[] { box.GetComponent<Renderer>() };
        }

        BoxCollider collider = root.AddComponent<BoxCollider>();
        collider.center = new Vector3(0f, size.y / 2f, 0f);
        collider.size = size;
        NavMeshObstacle obstacle = root.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.center = collider.center;
        obstacle.size = size;
        obstacle.carving = true;

        Transform glow = new GameObject("Glow").transform;
        glow.SetParent(root.transform, false);
        glow.localPosition = new Vector3(0f, size.y + 0.75f, 0f);
        Transform gem = Part("Marker", glow, Vector3.zero, Vector3.one * 0.22f, UnlitMaterial("CrateMarker", new Color(1f, 0.75f, 0.15f), false));
        gem.localRotation = Quaternion.Euler(45f, 0f, 35.26f);
        gem.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        crate.glow = glow.gameObject;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/LootCrate.prefab");
        Object.DestroyImmediate(root);
        return prefab.GetComponent<LootCrate>();
    }

    // ---------- Gunship ----------

    /// <summary>A URP material from a colour map, a normal map and (optionally) a glow map.</summary>
    private static Material MappedMaterial(string name, string colourPath, string normalPath, string emissionPath, float smoothness, float metallic)
    {
        Material material = FlatMaterial(name, Color.white, smoothness, metallic);
        Texture2D colour = AssetDatabase.LoadAssetAtPath<Texture2D>(colourPath);
        Texture2D normal = normalPath != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath) : null;
        Texture2D emission = emissionPath != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(emissionPath) : null;
        if (colour != null) material.SetTexture("_BaseMap", colour);
        if (normal != null)
        {
            ConfigureTexture(normalPath, true, true);
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
        }
        if (emission != null)
        {
            material.SetTexture("_EmissionMap", emission);
            material.SetColor("_EmissionColor", Color.white * 1.6f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>Enemy combat drone: the "Low poly combat drone" model from the Asset Store (VoodooPlay), scaled down to about 1.6 m.</summary>
    private static Drone BuildDronePrefab()
    {
        const string folder = "Assets/ThirdParty/VoodooPlay/Drone";
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Drone.FBX");
        if (asset == null) return null;

        GameObject root = new GameObject("Drone");
        Drone drone = root.AddComponent<Drone>();
        SphereCollider body = root.AddComponent<SphereCollider>();
        body.radius = 0.85f;

        GameObject model = Object.Instantiate(asset, root.transform);
        model.name = "Model";
        model.transform.localRotation = asset.transform.localRotation;
        model.transform.localScale = asset.transform.localScale * 0.45f;
        foreach (Collider collider in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
        Material material = MappedMaterial("CombatDrone", folder + "/Drone_Albedo.png", folder + "/Drone_NormalMap.png", folder + "/Drone_Emission.png", 0.45f, 0.5f);
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = material;
            renderer.sharedMaterials = materials;
        }
        Bounds bounds = WorldBounds(model);
        model.transform.position -= bounds.center;

        Transform muzzle = new GameObject("Muzzle").transform;
        muzzle.SetParent(root.transform, false);
        muzzle.localPosition = new Vector3(0f, -0.25f, bounds.extents.z);
        drone.visual = model.transform;
        drone.muzzle = muzzle;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/Drone.prefab");
        Object.DestroyImmediate(root);
        return prefab.GetComponent<Drone>();
    }

    /// <summary>Which way the cargo aircraft's nose points in its model file, as a turn about the vertical axis.</summary>
    private const float CargoNoseYaw = 90f;

    /// <summary>
    /// The friendly cargo aircraft and the supply container it drops: "Military Cargo Aircraft" from the Asset Store (AC Game Assets).
    /// </summary>
    private static CargoPlane BuildCargoPlanePrefab()
    {
        const string folder = "Assets/ThirdParty/ACGameAssets/CargoAircraft";
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Aircraft1.fbx");
        if (asset == null) return null;

        // The supply container, under a simple parachute.
        SupplyDrop dropPrefab = null;
        GameObject containerAsset = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/cont.fbx");
        if (containerAsset != null)
        {
            GameObject dropRoot = new GameObject("Supply Container");
            SupplyDrop drop = dropRoot.AddComponent<SupplyDrop>();
            GameObject box = Object.Instantiate(containerAsset, dropRoot.transform);
            box.name = "Container";
            box.transform.localRotation = containerAsset.transform.localRotation;
            box.transform.localScale = containerAsset.transform.localScale * 0.34f;
            foreach (Collider collider in box.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
            Material boxMaterial = MappedMaterial("SupplyContainer", folder + "/cont_BaseColor.png", folder + "/cont_Normal_OpenGL.png", null, 0.3f, 0.2f);
            foreach (Renderer renderer in box.GetComponentsInChildren<Renderer>()) renderer.sharedMaterial = boxMaterial;
            Bounds boxBounds = WorldBounds(box);
            box.transform.position -= new Vector3(boxBounds.center.x, boxBounds.min.y, boxBounds.center.z);

            Transform canopy = new GameObject("Parachute").transform;
            canopy.SetParent(dropRoot.transform, false);
            canopy.localPosition = new Vector3(0f, boxBounds.size.y, 0f);
            Material silk = FlatMaterial("ParachuteSilk", new Color(0.82f, 0.8f, 0.7f), 0.2f);
            Material cord = FlatMaterial("ParachuteCord", new Color(0.2f, 0.2f, 0.18f), 0.2f);
            GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(dome.GetComponent<Collider>());
            dome.name = "Canopy";
            dome.transform.SetParent(canopy, false);
            dome.transform.localPosition = new Vector3(0f, 6.2f, 0f);
            dome.transform.localScale = new Vector3(6.4f, 2.6f, 6.4f);
            dome.GetComponent<Renderer>().sharedMaterial = silk;
            for (int i = 0; i < 4; i++)
            {
                float turn = i * 90f + 45f;
                Vector3 rim = Quaternion.Euler(0f, turn, 0f) * new Vector3(2.9f, 5.9f, 0f);
                GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(line.GetComponent<Collider>());
                line.name = "Cord";
                line.transform.SetParent(canopy, false);
                line.transform.localPosition = rim * 0.5f;
                line.transform.localRotation = Quaternion.FromToRotation(Vector3.up, rim.normalized);
                line.transform.localScale = new Vector3(0.04f, rim.magnitude / 2f, 0.04f);
                line.GetComponent<Renderer>().sharedMaterial = cord;
            }
            drop.canopy = canopy;
            GameObject savedDrop = PrefabUtility.SaveAsPrefabAsset(dropRoot, PrefabFolder + "/SupplyContainer.prefab");
            Object.DestroyImmediate(dropRoot);
            dropPrefab = savedDrop.GetComponent<SupplyDrop>();
        }

        GameObject root = new GameObject("Cargo Aircraft");
        CargoPlane plane = root.AddComponent<CargoPlane>();
        plane.containerPrefab = dropPrefab;
        GameObject model = Object.Instantiate(asset, root.transform);
        model.name = "Model";
        model.transform.localRotation = Quaternion.Euler(0f, CargoNoseYaw, 0f) * asset.transform.localRotation;
        model.transform.localScale = asset.transform.localScale;
        foreach (Collider collider in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
        Material paint = MappedMaterial("CargoAircraft", folder + "/Aircraft1_BaseColor_A.png", folder + "/Aircraft1_Normal_OpenGL.png", null, 0.35f, 0.2f);
        List<Transform> rotors = new List<Transform>();
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = paint;
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (renderer.name.StartsWith("Rotor")) rotors.Add(renderer.transform);
        }
        Bounds bounds = WorldBounds(model);
        model.transform.position -= bounds.center;
        plane.rotors = rotors.ToArray();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/CargoAircraft.prefab");
        Object.DestroyImmediate(root);
        return prefab.GetComponent<CargoPlane>();
    }

    /// <summary>
    /// The enemy gunship as the OH-1 Ninja from the Asset Store (Pukamakara), with URP materials made from its own textures.
    /// Returns null if the model is not in the project, and the gunship is then built from boxes instead.
    /// </summary>
    private static Helicopter BuildOh1Prefab()
    {
        const string folder = "Assets/ThirdParty/Pukamakara/OH1";
        string path = folder + "/OH-1_Ninja.fbx";
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null) return null;
        // The file points at materials that were not imported; drop those links so the parts keep their material names.
        bool changed = false;
        foreach (KeyValuePair<AssetImporter.SourceAssetIdentifier, Object> pair in importer.GetExternalObjectMap())
        {
            if (pair.Value != null) continue;
            importer.RemoveRemap(pair.Key);
            changed = true;
        }
        if (changed) importer.SaveAndReimport();
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return null;

        GameObject root = new GameObject("Gunship");
        Helicopter gunship = root.AddComponent<Helicopter>();
        BoxCollider hull = root.AddComponent<BoxCollider>();
        hull.center = new Vector3(0f, 0f, 0.6f);
        hull.size = new Vector3(2.2f, 2.8f, 8f);
        BoxCollider tail = root.AddComponent<BoxCollider>();
        tail.center = new Vector3(0f, 0.3f, -5.2f);
        tail.size = new Vector3(0.9f, 1.8f, 4.2f);
        Transform t = root.transform;

        // The model's nose points along -Z and its rotor mast is at its origin, so it is only turned round.
        GameObject model = Object.Instantiate(asset, t);
        model.name = "OH-1";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * asset.transform.localRotation;
        foreach (Collider collider in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);

        Material fuselage = MappedMaterial("OH1_Fuselage", folder + "/Fuselage_BaseColor.tga", folder + "/Fuselage_Normal.tga", null, 0.35f, 0.2f);
        Material details = MappedMaterial("OH1_Details", folder + "/Details_BaseColor.tga", folder + "/Details_Normal.tga", null, 0.35f, 0.3f);
        Material cockpit = MappedMaterial("OH1_Cockpit", folder + "/Cockpit_BaseColor.tga", null, null, 0.3f, 0.1f);
        Material pilots = MappedMaterial("OH1_Pilots", folder + "/Pilots_BaseColor.tga", null, null, 0.2f, 0f);
        Material lights = UnlitMaterial("OH1_Lights", new Color(1f, 0.25f, 0.2f), false);
        Material glass = FlatMaterial("OH1_Glass", new Color(0.35f, 0.5f, 0.55f, 0.35f), 0.92f, 0f);
        glass.SetFloat("_Surface", 1f);
        glass.SetOverrideTag("RenderType", "Transparent");
        glass.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        glass.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        glass.SetInt("_ZWrite", 0);
        glass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        glass.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(glass);

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                string name = (materials[i] != null ? materials[i].name : "") + " " + renderer.name;
                materials[i] = name.Contains("Glass") ? glass
                    : name.Contains("Light") || name.Contains("Beacon") ? lights
                    : name.Contains("Pilot") ? pilots
                    : name.Contains("Cockpit") || name.Contains("Belt") ? cockpit
                    : name.Contains("Detail") || name.Contains("Rotor") ? details
                    : fuselage;
            }
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        // Each rotor gets a pivot at its hub with plain axes, so it spins true whatever way the part is turned in the file.
        Transform Pivot(string partName, string pivotName)
        {
            Transform part = FindPart(model.transform, partName);
            if (part == null) return null;
            Renderer renderer = part.GetComponent<Renderer>();
            Transform pivot = new GameObject(pivotName).transform;
            pivot.SetParent(t, false);
            pivot.position = renderer != null ? renderer.bounds.center : part.position;
            pivot.rotation = t.rotation;
            part.SetParent(pivot, true);
            return pivot;
        }
        gunship.mainRotor = Pivot("Rotor", "Main Rotor");
        gunship.tailRotor = Pivot("Tail_Rotor", "Tail Rotor");

        Transform gun = new GameObject("Gun").transform;
        gun.SetParent(t, false);
        gun.localPosition = new Vector3(0f, -1.1f, 3.4f);
        gunship.gun = gun;
        MountHelicopterGuns(t, gun);

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/Gunship.prefab");
        Object.DestroyImmediate(root);
        return prefab.GetComponent<Helicopter>();
    }

    /// <summary>
    /// The helicopter's guns, from two Asset Store packages: the heavy gun of "Fixed Machine Gun Turret"
    /// (Leonardo Olivieri Carvalho) under the nose, without its ground stand, and a "PBR Machine Gun" (Ata Khani)
    /// on each side of the cabin. The muzzle the helicopter fires from is moved to the tip of the nose gun.
    /// </summary>
    private static void MountHelicopterGuns(Transform heli, Transform muzzle)
    {
        const string turretFolder = "Assets/ThirdParty/FST/MachineGunTurret";
        GameObject turret = AssetDatabase.LoadAssetAtPath<GameObject>(turretFolder + "/_MG_turret_portable.FBX");
        if (turret != null)
        {
            Material metal = MaskedMaterial("MG_Turret", turretFolder + "/2_AlbedoTransparency.png", turretFolder + "/2_Normal.png", turretFolder + "/2_MetallicSmoothness.png");
            Vector3 centre = new Vector3(0f, -1.22f, 2.75f);
            MountedGun("Nose Gun", heli, turret, 1.7f, centre, n => n != "Stand", s => metal, out float half);
            muzzle.localPosition = centre + new Vector3(0f, 0.03f, half + 0.05f);
            // A short pylon joins the gun to the belly.
            Part("Nose Gun Mount", heli, centre + new Vector3(0f, 0.2f, -0.25f), new Vector3(0.16f, 0.3f, 0.3f), GunMaterial("DarkGrey"));
        }

        const string gunFolder = "Assets/ThirdParty/AtaKhani/MachineGun";
        GameObject machineGun = AssetDatabase.LoadAssetAtPath<GameObject>(gunFolder + "/Machine Gun.fbx");
        if (machineGun != null)
        {
            Material body = MaskedMaterial("MG_Body", gunFolder + "/BaseMap_Gun.png", gunFolder + "/Normal_Gun.png", gunFolder + "/MaskMap_Gun.png");
            Material scope = MaskedMaterial("MG_Scope", gunFolder + "/BaseMap_Scope.png", gunFolder + "/Normal_Scope.png", gunFolder + "/MaskMap_Scope.png");
            for (int side = -1; side <= 1; side += 2)
            {
                // On the tip of the helicopter's own stub wing.
                string label = side < 0 ? "Left" : "Right";
                Vector3 centre = new Vector3(side * 1.98f, -0.4f, 0.25f);
                MountedGun(label + " Side Gun", heli, machineGun, 1.5f, centre, null, s => s.Contains("Scope") ? scope : body, out _);
            }
        }
    }

    /// <summary>
    /// Places a weapon model on a vehicle: barrel along the vehicle's forward, scaled to the given length,
    /// with the middle of the model at localCentre. halfLength is the distance from there to the muzzle end.
    /// </summary>
    private static Transform MountedGun(string name, Transform parent, GameObject asset, float length, Vector3 localCentre,
        Func<string, bool> keep, Func<string, Material> material, out float halfLength)
    {
        Transform root = new GameObject(name).transform;
        root.SetParent(parent, false);
        GameObject model = Object.Instantiate(asset, root);
        model.name = name + " Model";
        foreach (Collider collider in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
        {
            if (keep != null && !keep(renderer.name))
            {
                Object.DestroyImmediate(renderer.gameObject);
                continue;
            }
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = material(materials[i] != null ? materials[i].name : "");
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        Bounds bounds = WorldBounds(model);
        model.transform.localScale *= length / Mathf.Max(0.001f, bounds.size.z);
        bounds = WorldBounds(model);
        model.transform.position += root.position - bounds.center;
        root.localPosition = localCentre;
        halfLength = bounds.extents.z;
        return root;
    }

    /// <summary>URP Lit material from a colour map, a normal map and a mask map (red = metallic, alpha = smoothness).</summary>
    private static Material MaskedMaterial(string name, string colourPath, string normalPath, string maskPath)
    {
        // The packages ship 4K maps; on parts this small 2K looks the same and takes a quarter of the memory.
        foreach (string path in new[] { colourPath, normalPath, maskPath })
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null && importer.maxTextureSize > 2048)
            {
                importer.maxTextureSize = 2048;
                importer.SaveAndReimport();
            }
        }
        Material material = MappedMaterial(name, colourPath, normalPath, null, 1f, 1f);
        Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
        if (mask != null)
        {
            ConfigureTexture(maskPath, false, true);
            material.SetTexture("_MetallicGlossMap", mask);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>
    /// A helicopter the player can fly, parked on the ground: the same OH-1 as the enemy gunship,
    /// with an empty cockpit and the flying controls instead of the enemy's brain.
    /// </summary>
    public static GameObject FlyableHelicopter(Transform parent, Vector3 groundPosition, float yaw)
    {
        Helicopter source = BuildHelicopterPrefab();
        if (source == null) return null;
        GameObject heli = Object.Instantiate(source.gameObject, parent);
        heli.name = "Helicopter";
        Helicopter enemy = heli.GetComponent<Helicopter>();
        Transform rotor = enemy.mainRotor, tail = enemy.tailRotor, gun = enemy.gun;
        Object.DestroyImmediate(enemy);

        Chopper chopper = heli.AddComponent<Chopper>();
        // The crew figures stay hidden until the player climbs in.
        foreach (Renderer renderer in heli.GetComponentsInChildren<Renderer>())
            if (renderer.name.Contains("Pilot")) chopper.pilots = renderer.gameObject;
        chopper.mainRotor = rotor;
        chopper.tailRotor = tail;
        chopper.gunMuzzle = gun;
        chopper.restHeight = 1.75f;
        // The pilot's eyes sit in the front seat of the cockpit; the seat marks where the feet would be.
        Transform seat = new GameObject("Pilot Seat").transform;
        seat.SetParent(heli.transform, false);
        seat.localPosition = new Vector3(0f, -1.2f, 3.1f);
        chopper.seat = seat;

        heli.transform.SetPositionAndRotation(groundPosition + Vector3.up * chopper.restHeight, Quaternion.Euler(0f, yaw, 0f));
        return heli;
    }

    private static Helicopter BuildHelicopterPrefab()
    {
        Helicopter real = BuildOh1Prefab();
        if (real != null) return real;

        GameObject root = new GameObject("Gunship");
        Helicopter gunship = root.AddComponent<Helicopter>();
        BoxCollider hull = root.AddComponent<BoxCollider>();
        hull.center = new Vector3(0f, 0f, 0.2f);
        hull.size = new Vector3(2.4f, 2.6f, 7f);
        BoxCollider tail = root.AddComponent<BoxCollider>();
        tail.center = new Vector3(0f, 0.5f, -4.4f);
        tail.size = new Vector3(0.8f, 1.6f, 3.6f);

        Material paint = FlatMaterial("Gunship", new Color(0.15f, 0.18f, 0.13f), 0.35f);
        Material dark = FlatMaterial("GunshipDark", new Color(0.04f, 0.04f, 0.05f), 0.7f, 0.5f);
        Transform t = root.transform;

        Part("Fuselage", t, new Vector3(0f, 0f, 0.5f), new Vector3(1.9f, 1.9f, 4.4f), paint);
        Part("Nose", t, new Vector3(0f, -0.3f, 3.1f), new Vector3(1.5f, 1.2f, 1.2f), paint);
        Part("Cockpit", t, new Vector3(0f, 0.42f, 2.65f), new Vector3(1.45f, 0.85f, 1.5f), dark);
        Part("Engine", t, new Vector3(0f, 1.15f, 0.1f), new Vector3(1.3f, 0.5f, 2.6f), paint);
        Part("Tail Boom", t, new Vector3(0f, 0.3f, -3.8f), new Vector3(0.5f, 0.5f, 4.4f), paint);
        Part("Tail Fin", t, new Vector3(0f, 1.05f, -5.7f), new Vector3(0.14f, 1.9f, 0.9f), paint);
        Part("Tail Plane", t, new Vector3(0f, 0.4f, -5.2f), new Vector3(2.2f, 0.1f, 0.6f), paint);
        Part("Wings", t, new Vector3(0f, -0.35f, 0.4f), new Vector3(4f, 0.16f, 0.9f), paint);
        foreach (float side in new[] { -1f, 1f })
        {
            Part("Rocket Pod", t, new Vector3(side * 1.75f, -0.6f, 0.45f), new Vector3(0.42f, 0.42f, 1.5f), dark);
            Part("Skid", t, new Vector3(side * 0.95f, -1.45f, 0.6f), new Vector3(0.12f, 0.12f, 3.8f), dark);
            Part("Strut", t, new Vector3(side * 0.95f, -1.15f, 1.6f), new Vector3(0.08f, 0.55f, 0.08f), dark);
            Part("Strut", t, new Vector3(side * 0.95f, -1.15f, -0.4f), new Vector3(0.08f, 0.55f, 0.08f), dark);
        }
        Part("Mast", t, new Vector3(0f, 1.6f, 0.3f), new Vector3(0.22f, 0.5f, 0.22f), dark);

        Transform rotor = new GameObject("Main Rotor").transform;
        rotor.SetParent(t, false);
        rotor.localPosition = new Vector3(0f, 1.9f, 0.3f);
        Part("Blade", rotor, Vector3.zero, new Vector3(12.5f, 0.05f, 0.4f), dark);
        Part("Blade", rotor, Vector3.zero, new Vector3(0.4f, 0.05f, 12.5f), dark);
        gunship.mainRotor = rotor;

        Transform tailRotor = new GameObject("Tail Rotor").transform;
        tailRotor.SetParent(t, false);
        tailRotor.localPosition = new Vector3(0.22f, 1.3f, -5.7f);
        Part("Blade", tailRotor, Vector3.zero, new Vector3(0.04f, 2.2f, 0.18f), dark);
        Part("Blade", tailRotor, Vector3.zero, new Vector3(0.04f, 0.18f, 2.2f), dark);
        gunship.tailRotor = tailRotor;

        Transform gun = new GameObject("Gun").transform;
        gun.SetParent(t, false);
        gun.localPosition = new Vector3(0f, -1.05f, 3.3f);
        Part("Barrel", gun, new Vector3(0f, 0f, 0.2f), new Vector3(0.14f, 0.14f, 1f), dark);
        Part("Turret", gun, new Vector3(0f, 0.12f, -0.2f), new Vector3(0.4f, 0.3f, 0.5f), dark);
        gunship.gun = gun;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/Gunship.prefab");
        Object.DestroyImmediate(root);
        return prefab.GetComponent<Helicopter>();
    }

    // ---------- Jeep ----------

    private static void BuildJeep(Vector3 position, float yaw)
    {
        GameObject jeep = new GameObject("Jeep");
        Transform t = jeep.transform;
        Vehicle vehicle = jeep.AddComponent<Vehicle>();
        Rigidbody body = jeep.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.mass = 1200f;
        BoxCollider box = jeep.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.85f, 0f);
        box.size = new Vector3(1.8f, 0.9f, 3.95f);
        NavMeshObstacle obstacle = jeep.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.center = box.center;
        obstacle.size = box.size;
        obstacle.carving = true;

        Material paint = FlatMaterial("JeepPaint", new Color(0.2f, 0.25f, 0.14f), 0.3f);
        Material dark = FlatMaterial("JeepDark", new Color(0.05f, 0.05f, 0.055f), 0.5f, 0.4f);
        Material seat = FlatMaterial("JeepSeat", new Color(0.24f, 0.17f, 0.1f), 0.2f);
        Material lamp = UnlitMaterial("JeepLamp", new Color(1f, 0.95f, 0.75f), false);

        // Body: the K-131 tactical vehicle from the Asset Store if it is in the project, otherwise one built from boxes.
        if (!BuildCarBody(t, vehicle, true))
        {
        Part("Chassis", t, new Vector3(0f, 0.62f, 0f), new Vector3(1.6f, 0.3f, 3.7f), paint);
        Part("Hood", t, new Vector3(0f, 0.95f, 1.25f), new Vector3(1.5f, 0.36f, 1.2f), paint);
        Part("Grille", t, new Vector3(0f, 0.92f, 1.86f), new Vector3(1.2f, 0.34f, 0.05f), dark);
        Part("Front Bumper", t, new Vector3(0f, 0.55f, 1.95f), new Vector3(1.78f, 0.14f, 0.12f), dark);
        Part("Rear Bumper", t, new Vector3(0f, 0.55f, -1.92f), new Vector3(1.78f, 0.14f, 0.12f), dark);
        Part("Dashboard", t, new Vector3(0f, 1.05f, 0.62f), new Vector3(1.5f, 0.26f, 0.12f), dark);
        Part("Windscreen Top", t, new Vector3(0f, 1.86f, 0.66f), new Vector3(1.5f, 0.06f, 0.06f), paint);
        Part("Tailgate", t, new Vector3(0f, 1f, -1.86f), new Vector3(1.6f, 0.46f, 0.06f), paint);
        Part("Roll Bar", t, new Vector3(0f, 1.9f, -0.55f), new Vector3(1.55f, 0.07f, 0.07f), dark);
        foreach (float side in new[] { -1f, 1f })
        {
            Part("Fender", t, new Vector3(side * 0.84f, 0.88f, 1.3f), new Vector3(0.3f, 0.07f, 1f), paint);
            Part("Fender", t, new Vector3(side * 0.84f, 0.88f, -1.3f), new Vector3(0.3f, 0.07f, 1f), paint);
            Part("Door", t, new Vector3(side * 0.78f, 0.98f, 0f), new Vector3(0.06f, 0.42f, 1.3f), paint);
            Part("Bed Side", t, new Vector3(side * 0.78f, 1f, -1.25f), new Vector3(0.06f, 0.46f, 1.25f), paint);
            Part("Windscreen Pillar", t, new Vector3(side * 0.72f, 1.5f, 0.66f), new Vector3(0.06f, 0.7f, 0.06f), paint);
            Part("Roll Bar Post", t, new Vector3(side * 0.74f, 1.45f, -0.55f), new Vector3(0.07f, 0.9f, 0.07f), dark);
            Part("Seat", t, new Vector3(side * 0.4f, 0.86f, -0.05f), new Vector3(0.5f, 0.14f, 0.5f), seat);
            Part("Seat Back", t, new Vector3(side * 0.4f, 1.16f, -0.34f), new Vector3(0.5f, 0.5f, 0.1f), seat);

            GameObject light = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(light.GetComponent<Collider>());
            light.name = "Headlight";
            light.transform.SetParent(t, false);
            light.transform.localPosition = new Vector3(side * 0.52f, 0.98f, 1.86f);
            light.transform.localScale = new Vector3(0.2f, 0.2f, 0.08f);
            light.GetComponent<Renderer>().sharedMaterial = lamp;
        }

        GameObject steering = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Object.DestroyImmediate(steering.GetComponent<Collider>());
        steering.name = "Steering Wheel";
        steering.transform.SetParent(t, false);
        steering.transform.localPosition = new Vector3(-0.4f, 1.18f, 0.46f);
        steering.transform.localRotation = Quaternion.Euler(65f, 0f, 0f);
        steering.transform.localScale = new Vector3(0.34f, 0.015f, 0.34f);
        steering.GetComponent<Renderer>().sharedMaterial = dark;

        // Wheels: front left, front right, rear left, rear right.
        Vector3[] wheelPositions = { new Vector3(-0.84f, 0.4f, 1.3f), new Vector3(0.84f, 0.4f, 1.3f), new Vector3(-0.84f, 0.4f, -1.3f), new Vector3(0.84f, 0.4f, -1.3f) };
        vehicle.wheels = new Transform[4];
        for (int i = 0; i < 4; i++) vehicle.wheels[i] = BuildWheel(t, wheelPositions[i], Quaternion.identity, dark);
        BuildWheel(t, new Vector3(0f, 1.1f, -2.02f), Quaternion.Euler(0f, 90f, 0f), dark).name = "Spare Wheel";
        vehicle.wheelRadius = 0.4f;
        }

        // Mounted machine gun on the roll bar.
        Transform gunYaw = new GameObject("Gun Yaw").transform;
        gunYaw.SetParent(t, false);
        gunYaw.localPosition = new Vector3(0f, 1.95f, -0.55f);
        Part("Pintle", gunYaw, new Vector3(0f, 0.04f, 0f), new Vector3(0.1f, 0.14f, 0.1f), dark);
        Transform gunPitch = new GameObject("Gun Pitch").transform;
        gunPitch.SetParent(gunYaw, false);
        gunPitch.localPosition = new Vector3(0f, 0.14f, 0f);
        Part("Receiver", gunPitch, new Vector3(0f, 0f, -0.05f), new Vector3(0.1f, 0.13f, 0.6f), dark);
        Part("Barrel", gunPitch, new Vector3(0f, 0.01f, 0.5f), new Vector3(0.045f, 0.045f, 0.6f), dark);
        Part("Ammo Box", gunPitch, new Vector3(-0.14f, -0.03f, 0.02f), new Vector3(0.16f, 0.18f, 0.24f), paint);
        Part("Grip", gunPitch, new Vector3(0f, -0.02f, -0.4f), new Vector3(0.26f, 0.04f, 0.04f), dark);
        Transform gunMuzzle = new GameObject("Muzzle").transform;
        gunMuzzle.SetParent(gunPitch, false);
        gunMuzzle.localPosition = new Vector3(0f, 0.01f, 0.82f);
        vehicle.gunYaw = gunYaw;
        vehicle.gunPitch = gunPitch;
        vehicle.gunMuzzle = gunMuzzle;

        // Seats: where the player's feet go.
        Transform driverSeat = new GameObject("Driver Seat").transform;
        driverSeat.SetParent(t, false);
        driverSeat.localPosition = new Vector3(-0.4f, 0.05f, -0.05f);
        Transform gunnerSeat = new GameObject("Gunner Seat").transform;
        gunnerSeat.SetParent(t, false);
        gunnerSeat.localPosition = new Vector3(0f, 0.62f, -1.25f);
        vehicle.seats = new[] { driverSeat, gunnerSeat };

        vehicle.renderers = jeep.GetComponentsInChildren<Renderer>();
        t.SetPositionAndRotation(new Vector3(position.x, ForestBuilder.GroundHeight(position.x, position.z), position.z), Quaternion.Euler(0f, yaw, 0f));
    }

    private const string CarFolder = "Assets/ThirdParty/GrDesert/K131";
    /// <summary>The model is far larger than the real car; this brings it to about 3.9 m long.</summary>
    private const float CarScale = 0.62f;

    /// <summary>URP materials for the K-131 from its own colour and normal textures (the package's materials are not imported).</summary>
    private static Material CarMaterial(string part)
    {
        string udim = part == "Wheel" ? "1001" : part == "Inside" ? "1003" : part == "Shovel" ? "1004" : "1002";
        string prefix = CarFolder + "/K-131_Texture_" + part + "_";
        bool glass = part == "Glass";
        float smoothness = glass ? 0.9f : part == "Carbody" ? 0.3f : 0.2f;
        Material material = FlatMaterial("K131_" + part, glass ? new Color(0.5f, 0.62f, 0.66f, 0.22f) : Color.white, smoothness, glass ? 0f : 0.05f);
        Texture2D colour = AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "BaseColor." + udim + ".png");
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "Normal." + udim + ".png");
        if (glass)
        {
            // See-through, so the driver can look out through the windscreen.
            material.SetFloat("_Surface", 1f);
            material.SetOverrideTag("RenderType", "Transparent");
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }
        else
        {
            if (colour != null) material.SetTexture("_BaseMap", colour);
            if (normal != null)
            {
                ConfigureTexture(prefix + "Normal." + udim + ".png", true, true);
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }
        }
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>
    /// Places the K-131 model under a root, nose along +Z, wheels on the ground, with URP materials.
    /// openTop picks the version with the roof taken off. Returns null if the model is not in the project.
    /// </summary>
    public static GameObject CarModel(Transform parent, bool openTop)
    {
        string path = CarFolder + (openTop ? "/Mesh_K-131_TakeOff.fbx" : "/Mesh_K-131.fbx");
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null) return null;
        // The file points at materials that were not imported; drop those links so the parts keep their material names.
        bool changed = false;
        foreach (KeyValuePair<AssetImporter.SourceAssetIdentifier, Object> pair in importer.GetExternalObjectMap())
        {
            if (pair.Value != null) continue;
            importer.RemoveRemap(pair.Key);
            changed = true;
        }
        if (changed) importer.SaveAndReimport();

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return null;
        GameObject model = Object.Instantiate(asset, parent);
        model.name = "K-131";
        model.transform.localPosition = Vector3.zero;
        // The model's nose points along +X.
        model.transform.localRotation = Quaternion.Euler(0f, -90f, 0f) * asset.transform.localRotation;
        model.transform.localScale = asset.transform.localScale * CarScale;
        foreach (Collider collider in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                string name = materials[i] != null ? materials[i].name : "Carbody";
                string part = "Carbody";
                foreach (string known in new[] { "Glass", "Inside", "Leather", "Shovel", "Wheel" })
                    if (name.Contains(known)) part = known;
                materials[i] = CarMaterial(part);
            }
            renderer.sharedMaterials = materials;
        }
        Bounds bounds = WorldBounds(model);
        model.transform.position -= new Vector3(bounds.center.x - parent.position.x, bounds.min.y - parent.position.y, bounds.center.z - parent.position.z);
        return model;
    }

    /// <summary>Fits the K-131 as the jeep's body and hooks up its wheels. False if the model is missing.</summary>
    private static bool BuildCarBody(Transform t, Vehicle vehicle, bool openTop)
    {
        GameObject model = CarModel(t, openTop);
        if (model == null) return false;

        // Each axle's two wheels are one mesh, so they spin together and do not turn with the steering.
        Transform Axle(string name)
        {
            Transform wheel = FindPart(model.transform, name);
            if (wheel == null) return null;
            Renderer renderer = wheel.GetComponent<Renderer>();
            Transform pivot = new GameObject(name + " Axle").transform;
            pivot.SetParent(t, false);
            pivot.position = renderer != null ? renderer.bounds.center : wheel.position;
            pivot.rotation = t.rotation;
            wheel.SetParent(pivot, true);
            if (renderer != null) vehicle.wheelRadius = renderer.bounds.size.y / 2f;
            return pivot;
        }
        vehicle.wheels = new Transform[] { null, null, Axle("Wheel_Front"), Axle("Wheel_Back") };
        return true;
    }

    /// <summary>A parked K-131 with its roof on, as scenery and cover.</summary>
    public static GameObject ParkedCar(Transform parent, Vector3 groundPosition, float yaw)
    {
        GameObject car = new GameObject("Parked Car");
        car.transform.SetParent(parent);
        if (CarModel(car.transform, false) == null)
        {
            Object.DestroyImmediate(car);
            return null;
        }
        BoxCollider box = car.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.95f, 0f);
        box.size = new Vector3(1.8f, 1.7f, 3.8f);
        car.transform.SetPositionAndRotation(groundPosition, Quaternion.Euler(0f, yaw, 0f));
        return car;
    }

    /// <summary>A wheel that spins about its local X axis: a scanned tyre around a dark hub.</summary>
    private static Transform BuildWheel(Transform parent, Vector3 localPosition, Quaternion localRotation, Material hubMaterial)
    {
        Transform pivot = new GameObject("Wheel").transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = localPosition;
        pivot.localRotation = localRotation;

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(PH + "/Models/old_tyre/old_tyre.fbx");
        if (asset != null)
        {
            GameObject tyre = Object.Instantiate(asset, pivot);
            tyre.name = "Tyre";
            // The tyre lies with its axle along Z in the file; turn it so the axle is the wheel's X axis.
            tyre.transform.localRotation = Quaternion.Euler(0f, 90f, 0f) * asset.transform.localRotation;
            tyre.transform.localScale = asset.transform.localScale * (0.8f / 0.6f);
            foreach (Renderer renderer in tyre.GetComponentsInChildren<Renderer>()) renderer.sharedMaterial = ModelMaterial("old_tyre");
            foreach (Collider collider in tyre.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
            Bounds bounds = WorldBounds(tyre);
            tyre.transform.position -= bounds.center - pivot.position;
        }

        GameObject hub = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Object.DestroyImmediate(hub.GetComponent<Collider>());
        hub.name = "Hub";
        hub.transform.SetParent(pivot, false);
        hub.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        hub.transform.localScale = new Vector3(asset != null ? 0.46f : 0.8f, asset != null ? 0.085f : 0.11f, asset != null ? 0.46f : 0.8f);
        hub.GetComponent<Renderer>().sharedMaterial = hubMaterial;
        return pivot;
    }

    /// <summary>Material that draws nothing, for hiding one part of a combined mesh.</summary>
    private static Material InvisibleMaterial()
    {
        Material material = FlatMaterial("Invisible", new Color(0f, 0f, 0f, 0f), 0f);
        material.SetFloat("_AlphaClip", 1f);
        material.SetFloat("_Cutoff", 0.5f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.renderQueue = (int)RenderQueue.AlphaTest;
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>See-through material for the building preview.</summary>
    private static Material BlueprintMaterial()
    {
        string path = MaterialFolder + "/Blueprint.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", new Color(0.3f, 0.7f, 1f, 0.4f));
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_Cull", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>A small visual-only box (no collider), positioned relative to its parent.</summary>
    private static Transform Part(string name, Transform parent, Vector3 localPosition, Vector3 size, Material material)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(part.GetComponent<Collider>());
        part.name = name;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = size;
        part.GetComponent<Renderer>().sharedMaterial = material;
        return part.transform;
    }

    private static void AddGrips(WeaponController.Weapon weapon, Vector3 right, Vector3 rightFingers, Vector3 rightBack,
        Vector3 left, Vector3 leftFingers, Vector3 leftBack)
    {
        Transform rightGrip = new GameObject("Right Grip").transform;
        rightGrip.SetParent(weapon.model, false);
        rightGrip.localPosition = right;
        rightGrip.localRotation = Quaternion.LookRotation(rightFingers.normalized, rightBack.normalized);
        weapon.rightGrip = rightGrip;
        Transform leftGrip = new GameObject("Left Grip").transform;
        leftGrip.SetParent(weapon.model, false);
        leftGrip.localPosition = left;
        leftGrip.localRotation = Quaternion.LookRotation(leftFingers.normalized, leftBack.normalized);
        weapon.leftGrip = leftGrip;
    }

    /// <summary>
    /// First-person arms: the soldier body hung from the camera with its head hidden.
    /// FirstPersonArms places its hands on the current weapon every frame.
    /// </summary>
    private static void BuildFirstPersonArms(Camera cam)
    {
        const string RB = "Assets/ThirdParty/Rocketbox";
        string textures = RB + "/Military_Male_01/Textures/sm002_";
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(RB + "/Military_Male_01/Military_Male_01.fbx");
        if (asset == null)
        {
            Debug.LogWarning("[Shooter] Missing soldier model for first-person arms.");
            return;
        }

        GameObject body = Object.Instantiate(asset, cam.transform);
        body.name = "View Arms";
        // Shoulders sit below and slightly ahead of the eyes, shifted toward the weapon so both hands reach it.
        body.transform.localPosition = new Vector3(0.06f, -1.67f, 0.1f);
        body.transform.localRotation = asset.transform.localRotation;

        Animator animator = body.GetComponent<Animator>();
        if (animator != null) Object.DestroyImmediate(animator);

        foreach (SkinnedMeshRenderer skin in body.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            Material[] materials = skin.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                string slot = materials[i] != null ? materials[i].name : "";
                // Only the sleeves and gloves should ever be seen: the head, helmet, vest gear
                // (with its antenna) and knife sit right under the camera and would poke into view.
                if (slot.Contains("body")) materials[i] = SkinMaterial("Soldier_Body", textures + "body_color_acu.tga", textures + "body_normal.tga");
                else materials[i] = InvisibleMaterial();
            }
            skin.sharedMaterials = materials;
            skin.shadowCastingMode = ShadowCastingMode.Off;
            skin.updateWhenOffscreen = true;
        }

        Transform Bone(string name) => FindChild(body.transform, "Bip01 " + name);
        FirstPersonArms arms = cam.gameObject.AddComponent<FirstPersonArms>();
        arms.body = body.transform;
        arms.rightUpperArm = Bone("R UpperArm"); arms.rightForearm = Bone("R Forearm"); arms.rightHand = Bone("R Hand");
        arms.leftUpperArm = Bone("L UpperArm"); arms.leftForearm = Bone("L Forearm"); arms.leftHand = Bone("L Hand");
        arms.head = Bone("Head");
    }

    /// <summary>
    /// Creates a first-person weapon root under the camera with the model centred on it,
    /// barrel pointing forward. Returns the half-size of the model.
    /// </summary>
    /// <summary>Materials for the bolt-action rifle's scope, lens and cloth wrap, by the model's own material names.</summary>
    private static Material MarksmanExtras(string sourceMaterial)
    {
        if (!sourceMaterial.Contains("accesories")) return null;
        if (sourceMaterial.Contains("glass")) return FlatMaterial("ScopeGlass", new Color(0.1f, 0.16f, 0.22f), 0.95f, 0.6f);
        return PbrMaterial("Model_bolt_action_rifle_7_62_accesories", PH + "/Models/bolt_action_rifle_7_62",
            "bolt_action_rifle_7_62_accesories", Color.white);
    }

    /// <param name="extras">Optional: returns a material for parts that are add-ons (by source material name), or null.
    /// Add-on parts are left out of the size measurement, so adding them does not move the weapon's tuned positions.</param>
    private static Transform ViewModel(string name, Transform cam, string modelPath, Vector3 euler, float scale, Material material,
        Func<string, bool> keep, out Vector3 extents, Func<string, Material> extras = null)
    {
        Transform root = new GameObject(name).transform;
        root.SetParent(cam, false);
        extents = new Vector3(0.03f, 0.05f, 0.3f);

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        if (asset == null)
        {
            Debug.LogWarning("[Shooter] Missing weapon model " + modelPath);
            return root;
        }

        GameObject model = Object.Instantiate(asset, root);
        model.name = name + " Model";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.Euler(euler) * asset.transform.localRotation;
        model.transform.localScale = asset.transform.localScale * scale;

        List<GameObject> addOns = new List<GameObject>();
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
        {
            if (renderer == null) continue;
            if (keep != null && !keep(renderer.name))
            {
                Object.DestroyImmediate(renderer.gameObject);
                continue;
            }
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            Material[] materials = renderer.sharedMaterials;
            bool addOn = false;
            for (int i = 0; i < materials.Length; i++)
            {
                string source = materials[i] != null ? materials[i].name : "";
                Material extra = extras != null ? extras(source) : null;
                if (extra != null) addOn = true;
                materials[i] = extra != null ? extra : material != null ? material : GunMaterial(source);
            }
            renderer.sharedMaterials = materials;
            if (addOn) addOns.Add(renderer.gameObject);
        }
        foreach (Collider collider in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);

        foreach (GameObject part in addOns) part.SetActive(false);
        Bounds bounds = WorldBounds(model);
        foreach (GameObject part in addOns) part.SetActive(true);
        model.transform.position -= bounds.center - root.position;
        extents = bounds.extents;
        return root;
    }

    // ---------- Prefabs ----------

    private static Enemy BuildSoldierPrefab()
    {
        const string RB = "Assets/ThirdParty/Rocketbox";
        string fbxPath = RB + "/Military_Male_01/Military_Male_01.fbx";
        string textures = RB + "/Military_Male_01/Textures/sm002_";

        GameObject soldier = new GameObject("Soldier");
        CapsuleCollider bodyCollider = soldier.AddComponent<CapsuleCollider>();
        bodyCollider.center = new Vector3(0f, 0.75f, 0f);
        bodyCollider.height = 1.5f;
        bodyCollider.radius = 0.3f;
        Rigidbody rigidbody = soldier.AddComponent<Rigidbody>();
        rigidbody.isKinematic = true;
        rigidbody.mass = 70f;
        NavMeshAgent agent = soldier.AddComponent<NavMeshAgent>();
        agent.height = 1.85f;
        agent.radius = 0.4f;
        agent.speed = 3.6f;
        agent.angularSpeed = 420f;
        agent.acceleration = 22f;
        agent.stoppingDistance = 1.2f;
        Enemy enemy = soldier.AddComponent<Enemy>();
        // Difficulty: soldiers take a moment to react and miss more often at range.
        enemy.accuracy = 0.3f;
        enemy.damage = 6f;
        enemy.reactionTime = 0.9f;
        enemy.burstInterval = 1.9f;
        enemy.preferredRange = 16f;

        Transform eye = new GameObject("Eye").transform;
        eye.SetParent(soldier.transform, false);
        eye.localPosition = new Vector3(0f, 1.68f, 0.2f);
        enemy.eye = eye;

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (asset == null)
        {
            Debug.LogWarning("[Shooter] Missing soldier model " + fbxPath);
        }
        else
        {
            GameObject model = Object.Instantiate(asset, soldier.transform);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = asset.transform.localRotation;

            // Materials from the avatar's own texture set.
            SkinnedMeshRenderer skin = model.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skin != null)
            {
                Material[] materials = skin.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    string slot = materials[i] != null ? materials[i].name : "";
                    if (slot.Contains("body")) materials[i] = SkinMaterial("Soldier_Body", textures + "body_color_acu.tga", textures + "body_normal.tga");
                    else if (slot.Contains("head")) materials[i] = SkinMaterial("Soldier_Head", textures + "head_color.tga", textures + "head_normal.tga");
                    else if (slot.Contains("helmet")) materials[i] = SkinMaterial("Soldier_Helmet", textures + "helmet_color_acu.tga", textures + "helmet_normal.tga");
                    else if (slot.Contains("equipment")) materials[i] = SkinMaterial("Soldier_Equipment", textures + "equipment_color_acu.tga", textures + "equipment_normal.tga");
                    else if (slot.Contains("knife")) materials[i] = SkinMaterial("Soldier_Knife", textures + "combat_knife_color.tga", null);
                }
                skin.sharedMaterials = materials;
            }

            Animator animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            soldierController = BuildSoldierController(RB + "/Animations/m_idle_neutral_01.fbx", RB + "/Animations/m_run_neutral.fbx");
            animator.runtimeAnimatorController = soldierController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            enemy.animator = animator;

            Transform Bone(string name) => FindChild(model.transform, "Bip01 " + name);

            // Rifle carried across the chest; both hands are placed on it by SoldierRig.
            Transform chest = Bone("Spine2");
            Transform rifle = ViewModel("Rifle", soldier.transform, M4Path, new Vector3(0f, 180f, 0f), 1f, M4Material(), null, out Vector3 rifleExtents);
            rifle.position = new Vector3(0.09f, 1.30f, 0.33f);
            rifle.rotation = Quaternion.Euler(3f, -12f, 0f);
            Transform rightGrip = new GameObject("Right Grip").transform;
            rightGrip.SetParent(rifle, false);
            rightGrip.localPosition = new Vector3(0f, -0.06f, -0.15f);
            Transform leftGrip = new GameObject("Left Grip").transform;
            leftGrip.SetParent(rifle, false);
            leftGrip.localPosition = new Vector3(0f, -0.015f, 0.12f);
            Transform rifleMuzzle = new GameObject("Muzzle").transform;
            rifleMuzzle.SetParent(rifle, false);
            rifleMuzzle.localPosition = new Vector3(0f, rifleExtents.y * 0.45f, rifleExtents.z);
            enemy.muzzle = rifleMuzzle;
            if (chest != null) rifle.SetParent(chest, true);

            SoldierRig rig = soldier.AddComponent<SoldierRig>();
            rig.animator = animator;
            rig.body = skin;
            rig.model = model.transform;
            rig.rootBone = FindChild(model.transform, "Bip01");
            rig.rifle = rifle;
            rig.rightGrip = rightGrip;
            rig.leftGrip = leftGrip;
            rig.rightUpperArm = Bone("R UpperArm"); rig.rightForearm = Bone("R Forearm"); rig.rightHand = Bone("R Hand");
            rig.leftUpperArm = Bone("L UpperArm"); rig.leftForearm = Bone("L Forearm"); rig.leftHand = Bone("L Hand");
            rig.pelvis = Bone("Pelvis"); rig.chest = chest; rig.head = Bone("Head");
            rig.rightThigh = Bone("R Thigh"); rig.rightCalf = Bone("R Calf"); rig.rightFoot = Bone("R Foot");
            rig.leftThigh = Bone("L Thigh"); rig.leftCalf = Bone("L Calf"); rig.leftFoot = Bone("L Foot");
            enemy.rig = rig;

            // Head hitbox follows the head bone.
            Transform headBone = rig.head;
            GameObject headHitbox = new GameObject("Head Hitbox");
            headHitbox.transform.SetParent(headBone != null ? headBone : soldier.transform, false);
            headHitbox.transform.position = (headBone != null ? headBone.position : new Vector3(0f, 1.62f, 0f)) + Vector3.up * 0.09f;
            SphereCollider headCollider = headHitbox.AddComponent<SphereCollider>();
            headCollider.radius = 0.14f / Mathf.Max(0.0001f, headHitbox.transform.lossyScale.x);
            headHitbox.AddComponent<HeadHitbox>();
        }

        if (enemy.muzzle == null)
        {
            Transform fallbackMuzzle = new GameObject("Muzzle").transform;
            fallbackMuzzle.SetParent(soldier.transform, false);
            fallbackMuzzle.localPosition = new Vector3(0.2f, 1.3f, 0.8f);
            enemy.muzzle = fallbackMuzzle;
        }

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(soldier, PrefabFolder + "/Soldier.prefab");
        Object.DestroyImmediate(soldier);
        return prefab.GetComponent<Enemy>();
    }

    /// <summary>The captive pilot rescued in mission 4: Rocketbox "Pilot Male 01".</summary>
    private static GameObject BuildPrisonerPrefab()
    {
        const string RB = "Assets/ThirdParty/Rocketbox";
        string fbxPath = RB + "/Pilot_Male_01/Pilot_Male_01.fbx";
        string textures = RB + "/Pilot_Male_01/Textures/m150_";

        GameObject root = new GameObject("Prisoner");
        CapsuleCollider body = root.AddComponent<CapsuleCollider>();
        body.center = new Vector3(0f, 0.8f, 0f);
        body.height = 1.6f;
        body.radius = 0.3f;
        NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
        agent.height = 1.8f;
        agent.radius = 0.35f;
        agent.speed = 4.4f;
        agent.angularSpeed = 420f;
        agent.acceleration = 20f;
        agent.stoppingDistance = 2.6f;
        Prisoner prisoner = root.AddComponent<Prisoner>();

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (asset == null)
        {
            Debug.LogWarning("[Shooter] Missing prisoner model " + fbxPath);
        }
        else
        {
            foreach (string texture in new[] { "body_color.tga", "head_color.tga" }) LimitTexture(textures + texture, false);
            foreach (string texture in new[] { "body_normal.tga", "head_normal.tga" }) LimitTexture(textures + texture, true);

            GameObject model = Object.Instantiate(asset, root.transform);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = asset.transform.localRotation;

            SkinnedMeshRenderer skin = null;
            foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skin == null) skin = renderer;
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    string slot = materials[i] != null ? materials[i].name : "";
                    if (slot.Contains("head")) materials[i] = SkinMaterial("Pilot_Head", textures + "head_color.tga", textures + "head_normal.tga");
                    else materials[i] = SkinMaterial("Pilot_Body", textures + "body_color.tga", textures + "body_normal.tga");
                }
                renderer.sharedMaterials = materials;
            }

            Animator animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = BuildSoldierController(RB + "/Animations/m_idle_neutral_01.fbx", RB + "/Animations/m_run_neutral.fbx",
                RB + "/Animations/m_crouch_idle.fbx", "Prisoner");
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            prisoner.animator = animator;

            SoldierRig rig = root.AddComponent<SoldierRig>();
            rig.animator = animator;
            rig.body = skin;
            rig.model = model.transform;
            rig.rootBone = FindChild(model.transform, "Bip01");
            prisoner.rig = rig;
        }

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/Prisoner.prefab");
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Caps a character texture at 1024 pixels and sets its type.</summary>
    private static void LimitTexture(string path, bool normalMap)
    {
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;
        TextureImporterType type = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (importer.textureType == type && importer.maxTextureSize == 1024) return;
        importer.textureType = type;
        importer.maxTextureSize = 1024;
        importer.SaveAndReimport();
    }

    private const string M4Path = "Assets/ThirdParty/OpenGameArt/M4A1/M4A1.fbx";

    /// <summary>PBR material for the M4A1: packs its separate metallic and roughness maps into URP's layout.</summary>
    private static Material M4Material()
    {
        const string folder = "Assets/ThirdParty/OpenGameArt/M4A1/M4A1_";
        string mask = folder + "Mask.png";
        if (!File.Exists(mask) && File.Exists(folder + "Metallic.png") && File.Exists(folder + "Roughness.png"))
        {
            Texture2D metallic = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            metallic.LoadImage(File.ReadAllBytes(folder + "Metallic.png"));
            Texture2D roughness = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            roughness.LoadImage(File.ReadAllBytes(folder + "Roughness.png"));
            Color32[] metal = metallic.GetPixels32();
            Color32[] rough = roughness.GetPixels32();
            if (metal.Length == rough.Length)
            {
                for (int i = 0; i < metal.Length; i++)
                    metal[i] = new Color32(metal[i].r, 255, 0, (byte)(255 - rough[i].r));
                Texture2D packed = new Texture2D(metallic.width, metallic.height, TextureFormat.RGBA32, false, true);
                packed.SetPixels32(metal);
                File.WriteAllBytes(mask, packed.EncodeToPNG());
                Object.DestroyImmediate(packed);
            }
            Object.DestroyImmediate(metallic);
            Object.DestroyImmediate(roughness);
            AssetDatabase.ImportAsset(mask);
        }
        ConfigureTexture(folder + "Normal.png", true, true);
        ConfigureTexture(mask, false, true);
        ConfigureTexture(folder + "Base_Color.png", false, false);

        Material material = FlatMaterial("M4A1", Color.white, 1f);
        Texture2D color = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "Base_Color.png");
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "Normal.png");
        Texture2D maskTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(mask);
        if (color != null) material.SetTexture("_BaseMap", color);
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
        }
        if (maskTexture != null)
        {
            material.SetTexture("_MetallicGlossMap", maskTexture);
            material.SetFloat("_Smoothness", 0.9f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material SkinMaterial(string name, string colorPath, string normalPath)
    {
        Material material = FlatMaterial(name, Color.white, 0.2f);
        Texture2D color = AssetDatabase.LoadAssetAtPath<Texture2D>(colorPath);
        if (color != null) material.SetTexture("_BaseMap", color);
        Texture2D normal = normalPath != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath) : null;
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    private static RuntimeAnimatorController BuildSoldierController(string idlePath, string runPath, string crouchPath = null, string controllerName = "Soldier")
    {
        AnimationClip LoopingClip(string path)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer != null)
            {
                ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
                foreach (ModelImporterClipAnimation clip in clips) clip.loopTime = true;
                importer.clipAnimations = clips;
                importer.SaveAndReimport();
            }
            foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(path))
                if (sub is AnimationClip clip && !clip.name.StartsWith("__preview")) return clip;
            Debug.LogWarning("[Shooter] Soldier animation not found: " + path);
            return null;
        }

        AnimationClip idle = LoopingClip(idlePath);
        AnimationClip run = LoopingClip(runPath);

        string controllerPath = AnimationFolder + "/" + controllerName + ".controller";
        // Reuse the existing controller asset. Deleting and recreating it on every build left
        // prefabs that point at it (such as the network player) with a dangling reference.
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState State(string stateName, Motion motion)
        {
            foreach (ChildAnimatorState child in machine.states)
            {
                if (child.state.name != stateName) continue;
                child.state.motion = motion;
                return child.state;
            }
            AnimatorState created = machine.AddState(stateName);
            created.motion = motion;
            return created;
        }

        machine.defaultState = State("Idle", idle);
        State("Run", run);
        if (crouchPath != null) machine.defaultState = State("Crouch", LoopingClip(crouchPath));

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        return controller;
    }

    private static string ShortClipName(string name)
    {
        int bar = name.LastIndexOf('|');
        return bar >= 0 ? name.Substring(bar + 1) : name;
    }

    /// <summary>Finds a part of a model by name, whether or not it is drawn itself.</summary>
    private static Transform FindPart(Transform root, string name)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == name) return child;
        return null;
    }

    private static Transform FindChild(Transform root, string name)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == name && child.GetComponent<Renderer>() == null) return child;
        return null;
    }

    private static Grenade BuildGrenadePrefab()
    {
        GameObject grenade = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        grenade.name = "Grenade";
        grenade.transform.localScale = new Vector3(0.13f, 0.16f, 0.13f);
        grenade.GetComponent<Renderer>().sharedMaterial = grenadeMat;
        Rigidbody body = grenade.AddComponent<Rigidbody>();
        body.mass = 0.4f;
        body.collisionDetectionMode = CollisionDetectionMode.Continuous;
        grenade.AddComponent<Grenade>();
        grenade.layer = 2;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(grenade, PrefabFolder + "/Grenade.prefab");
        Object.DestroyImmediate(grenade);
        return prefab.GetComponent<Grenade>();
    }

    // ---------- Materials ----------

    public static Material TextureMaterial(string id, Color tint, string materialName = null)
    {
        return PbrMaterial(materialName ?? id, PH + "/Textures/" + id, id, tint);
    }

    public static Material ModelMaterial(string id)
    {
        return PbrMaterial("Model_" + id, PH + "/Models/" + id, id, Color.white);
    }

    /// <summary>URP Lit material from a Poly Haven set: diffuse, OpenGL normal, and AO/roughness/metal packed map.</summary>
    public static Material PbrMaterial(string materialName, string folder, string id, Color tint)
    {
        string diffuse = folder + "/" + id + "_diff.jpg";
        string normal = folder + "/" + id + "_nor_gl.jpg";
        string arm = folder + "/" + id + "_arm.jpg";
        string mask = folder + "/" + id + "_mask.png";

        // Repack AO/Roughness/Metal into URP's layout: R = metallic, G = occlusion, A = smoothness.
        if (File.Exists(arm) && !File.Exists(mask))
        {
            Texture2D source = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            source.LoadImage(File.ReadAllBytes(arm));
            Color32[] pixels = source.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                pixels[i] = new Color32(p.b, p.r, 0, (byte)(255 - p.g));
            }
            Texture2D packed = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, true);
            packed.SetPixels32(pixels);
            File.WriteAllBytes(mask, packed.EncodeToPNG());
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(packed);
            AssetDatabase.ImportAsset(mask);
        }

        ConfigureTexture(normal, true, true);
        ConfigureTexture(mask, false, true);
        ConfigureTexture(diffuse, false, false);

        string path = MaterialFolder + "/" + materialName + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }

        Texture2D diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(diffuse);
        Texture2D normalTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(normal);
        Texture2D maskTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(mask);

        material.SetColor("_BaseColor", tint);
        if (diffuseTexture != null) material.SetTexture("_BaseMap", diffuseTexture);
        if (normalTexture != null)
        {
            material.SetTexture("_BumpMap", normalTexture);
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
        }
        if (maskTexture != null)
        {
            material.SetTexture("_MetallicGlossMap", maskTexture);
            material.SetTexture("_OcclusionMap", maskTexture);
            material.SetFloat("_Smoothness", 1f);
            material.SetFloat("_OcclusionStrength", 1f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");
        }
        else
        {
            material.SetFloat("_Smoothness", 0.2f);
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void ConfigureTexture(string path, bool normalMap, bool linear)
    {
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;
        bool changed = false;
        TextureImporterType type = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (importer.textureType != type) { importer.textureType = type; changed = true; }
        if (!normalMap && importer.sRGBTexture == linear) { importer.sRGBTexture = !linear; changed = true; }
        if (importer.anisoLevel != 8) { importer.anisoLevel = 8; changed = true; }
        if (changed) importer.SaveAndReimport();
    }

    /// <summary>Dark, realistic replacements for the flat toon colours on the rifle model.</summary>
    private const string SniperPath = "Assets/ThirdParty/UserModels/SniperRifle/sniper_rifle.fbx";
    private const float SniperScale = 0.85f;
    private static readonly Vector3 SniperEuler = new Vector3(0f, 90f, 0f);

    private static Material GunMaterial(string sourceName)
    {
        // The sniper rifle's own materials.
        if (sourceName.Contains("Stock_Polymer")) return FlatMaterial("Sniper_Stock", new Color(0.33f, 0.37f, 0.25f), 0.35f);
        if (sourceName.Contains("Black_Anodized")) return FlatMaterial("Sniper_Black", new Color(0.055f, 0.055f, 0.06f), 0.5f, 0.6f);
        if (sourceName.Contains("Gunmetal")) return FlatMaterial("Sniper_Gunmetal", new Color(0.13f, 0.13f, 0.14f), 0.62f, 0.85f);
        if (sourceName.Contains("Rubber")) return FlatMaterial("Sniper_Rubber", new Color(0.03f, 0.03f, 0.03f), 0.15f);
        if (sourceName.Contains("Lens")) return FlatMaterial("Sniper_Lens", new Color(0.1f, 0.2f, 0.45f), 0.95f, 0.9f);
        if (sourceName.Contains("Wood")) return FlatMaterial("Gun_Wood", new Color(0.33f, 0.19f, 0.09f), 0.35f);
        if (sourceName.Contains("DarkGrey")) return FlatMaterial("Gun_Black", new Color(0.035f, 0.035f, 0.04f), 0.55f, 0.6f);
        if (sourceName.Contains("Grey2")) return FlatMaterial("Gun_Steel", new Color(0.09f, 0.09f, 0.1f), 0.6f, 0.8f);
        return FlatMaterial("Gun_Metal", new Color(0.14f, 0.14f, 0.15f), 0.6f, 0.8f);
    }

    public static Material FlatMaterial(string name, Color color, float smoothness, float metallic = 0f)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", metallic);
        EditorUtility.SetDirty(material);
        return material;
    }

    // ---------- Geometry helpers ----------

    /// <summary>A solid box whose texture repeats every metersPerTile metres, whatever its size.</summary>
    public static GameObject Box(string name, Transform parent, Vector3 position, Vector3 size, Material material, float metersPerTile)
    {
        GameObject box = new GameObject(name);
        box.transform.SetParent(parent);
        box.transform.position = position;
        box.AddComponent<MeshFilter>().sharedMesh = BoxMesh(size, metersPerTile);
        box.AddComponent<MeshRenderer>().sharedMaterial = material;
        box.AddComponent<BoxCollider>().size = size;
        return box;
    }

    private static Mesh BoxMesh(Vector3 size, float tile)
    {
        string key = size.ToString("F3") + "|" + tile.ToString("F2");
        if (meshCache.TryGetValue(key, out Mesh cached)) return cached;

        Vector3 half = size / 2f;
        List<Vector3> vertices = new List<Vector3>();
        List<Vector3> normals = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> triangles = new List<int>();

        void Face(Vector3 n, Vector3 v)
        {
            Vector3 u = Vector3.Cross(n, v);
            float hu = Mathf.Abs(Vector3.Dot(u, half));
            float hv = Mathf.Abs(Vector3.Dot(v, half));
            Vector3 center = Vector3.Scale(n, half);
            int start = vertices.Count;
            vertices.Add(center - u * hu - v * hv);
            vertices.Add(center - u * hu + v * hv);
            vertices.Add(center + u * hu + v * hv);
            vertices.Add(center + u * hu - v * hv);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(0f, 2f * hv / tile));
            uvs.Add(new Vector2(2f * hu / tile, 2f * hv / tile));
            uvs.Add(new Vector2(2f * hu / tile, 0f));
            for (int i = 0; i < 4; i++) normals.Add(n);
            triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }

        Face(Vector3.forward, Vector3.up);
        Face(Vector3.back, Vector3.up);
        Face(Vector3.right, Vector3.up);
        Face(Vector3.left, Vector3.up);
        Face(Vector3.up, Vector3.forward);
        Face(Vector3.down, Vector3.forward);

        Mesh mesh = new Mesh { name = "Box " + key };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        meshCache[key] = mesh;
        return mesh;
    }

    /// <summary>Places a model so it rests on groundPosition, with one material and mesh colliders.</summary>
    /// <summary>Which level of detail Prop keeps from models that carry several ("_LOD0" is the finest).</summary>
    public static string PropDetail = "_LOD0";

    public static GameObject Prop(string modelPath, Material material, Transform parent, Vector3 groundPosition, float yaw, float scale,
        bool withColliders = true, Vector3? extraEuler = null)
    {
        // Meshes must be readable so the navigation mesh can also be built in a standalone player.
        ModelImporter modelImporter = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (modelImporter != null && withColliders && !modelImporter.isReadable)
        {
            modelImporter.isReadable = true;
            modelImporter.SaveAndReimport();
        }

        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        if (asset == null)
        {
            Debug.LogWarning("[Shooter] Missing model " + modelPath);
            return null;
        }

        GameObject prop = Object.Instantiate(asset, parent);
        prop.name = asset.name;
        prop.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(extraEuler ?? Vector3.zero) * asset.transform.rotation;
        prop.transform.localScale = asset.transform.localScale * scale;

        // Keep only the most detailed level of detail.
        foreach (Transform child in prop.GetComponentsInChildren<Transform>(true))
        {
            if (child == null || child == prop.transform) continue;
            if (child.name.Contains("_LOD") && !child.name.EndsWith(PropDetail)) Object.DestroyImmediate(child.gameObject);
            // Rigging helpers that some model files carry along are not part of the object.
            else if (child.name.StartsWith("wdg_")) Object.DestroyImmediate(child.gameObject);
        }

        foreach (Renderer renderer in prop.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = material;
            renderer.sharedMaterials = materials;
        }

        Bounds bounds = WorldBounds(prop);
        Vector3 offset = new Vector3(groundPosition.x - bounds.center.x, groundPosition.y - bounds.min.y, groundPosition.z - bounds.center.z);
        prop.transform.position += offset;

        if (withColliders)
        {
            foreach (MeshFilter filter in prop.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh != null) filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
        }
        return prop;
    }

    public static Bounds WorldBounds(GameObject root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(root.transform.position, Vector3.zero);
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
        return bounds;
    }
}
