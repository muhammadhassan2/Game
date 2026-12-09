using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Shooter
{
    /// <summary>
    /// Time of day and weather. Moves the sun, dims the sky and the ambient light at night, thickens the haze
    /// in fog and rain, and makes it harder for soldiers to see in the dark. Also the player's flashlight (L)
    /// and night vision (N). Creates itself when the game scene starts.
    /// </summary>
    public class Atmosphere : MonoBehaviour
    {
        public enum Weather { Clear, Overcast, Fog, Rain, Storm }

        public static Atmosphere Instance { get; private set; }
        /// <summary>0 in full daylight, 1 in the middle of the night.</summary>
        public static float Darkness => Instance != null ? Instance.darkness : 0f;
        /// <summary>How far soldiers can see compared with a clear day (1 = normal).</summary>
        public static float VisionScale => Instance != null ? Instance.vision : 1f;

        /// <summary>Hour of the day, 0 to 24.</summary>
        public float hour = 10f;
        public Weather weather = Weather.Clear;
        /// <summary>Game hours that pass in one real minute while a mission runs.</summary>
        public float hoursPerMinute = 1f;
        /// <summary>The weather changes by itself every few minutes (long modes).</summary>
        public bool changingWeather;

        [Header("How bright the night is")]
        public Color nightSky = new Color(0.3f, 0.38f, 0.6f);
        public Color nightEquator = new Color(0.2f, 0.25f, 0.4f);
        public Color nightGround = new Color(0.09f, 0.1f, 0.15f);
        public float moonIntensity = 0.9f;
        public float nightSkyExposure = 0.16f;
        public float flashlightIntensity = 160f;
        public float nightVisionExposure = 3f;

        public bool FlashlightOn { get; private set; }
        public bool NightVisionOn { get; private set; }

        private Light sun;
        private Material sky;
        private float baseYaw, defaultHour = 10f;
        private Color baseSunColour = Color.white;
        private float baseSunIntensity = 1.6f;
        private Color baseAmbientSky, baseAmbientEquator, baseAmbientGround;
        private float baseExposure = 1f;
        private Color baseFogColour;
        private float baseFogDensity;

        private float darkness, vision = 1f;
        // Weather, eased towards the values for the current kind.
        private float cloud, rain, fogScale = 1f;
        private float nextWeatherChange;
        private float flash, nextThunder, thunderSoundAt = -1f;

        private Light flashlight;
        private Volume nightVision;
        private ParticleSystem rainParticles;
        private Material rainMaterial;
        private AudioSource rainAudio;
        private GUIStyle hudStyle;
        private bool wasInMenu = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Instance != null || FindAnyObjectByType<GameManager>() == null) return;
            new GameObject("Atmosphere").AddComponent<Atmosphere>();
        }

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            sun = RenderSettings.sun;
            if (sun == null)
                foreach (Light light in FindObjectsByType<Light>())
                    if (light.type == LightType.Directional) { sun = light; break; }

            if (sun != null)
            {
                baseSunColour = sun.color;
                baseSunIntensity = sun.intensity;
                Vector3 forward = sun.transform.forward;
                baseYaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                float elevation = Mathf.Asin(Mathf.Clamp(-forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                // The hour at which the moving sun stands exactly where the scene's own sun was placed.
                defaultHour = 6f + Mathf.Clamp(elevation, 5f, 90f) / 15f;
            }
            hour = defaultHour;

            baseAmbientSky = RenderSettings.ambientSkyColor;
            baseAmbientEquator = RenderSettings.ambientEquatorColor;
            baseAmbientGround = RenderSettings.ambientGroundColor;
            baseFogColour = RenderSettings.fogColor;
            baseFogDensity = RenderSettings.fogDensity;

            if (RenderSettings.skybox != null)
            {
                // A private copy, so the sky asset itself is never changed.
                sky = new Material(RenderSettings.skybox);
                RenderSettings.skybox = sky;
                if (sky.HasProperty("_Exposure")) baseExposure = sky.GetFloat("_Exposure");
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Sets the scene for a mission. The change is immediate, not eased in.</summary>
        public void Begin(float startHour, Weather startWeather, float speed, bool weatherChanges)
        {
            hour = Mathf.Repeat(startHour, 24f);
            weather = startWeather;
            hoursPerMinute = speed;
            changingWeather = weatherChanges;
            nextWeatherChange = Time.time + Random.Range(150f, 260f);
            WeatherTargets(weather, out cloud, out rain, out fogScale);
            flash = 0f;
            nextThunder = Time.time + Random.Range(6f, 14f);
            SetFlashlight(false);
            SetNightVision(false);
        }

        /// <summary>Back to the plain day the scene was built with (menus, multiplayer).</summary>
        public void ResetToDefault()
        {
            Begin(defaultHour, Weather.Clear, 0f, false);
        }

        private static void WeatherTargets(Weather kind, out float cloudTarget, out float rainTarget, out float fogTarget)
        {
            switch (kind)
            {
                case Weather.Overcast: cloudTarget = 0.7f; rainTarget = 0f; fogTarget = 1.4f; break;
                case Weather.Fog: cloudTarget = 0.5f; rainTarget = 0f; fogTarget = 3.6f; break;
                case Weather.Rain: cloudTarget = 0.85f; rainTarget = 0.6f; fogTarget = 1.8f; break;
                case Weather.Storm: cloudTarget = 1f; rainTarget = 1f; fogTarget = 2.3f; break;
                default: cloudTarget = 0f; rainTarget = 0f; fogTarget = 1f; break;
            }
        }

        private void Update()
        {
            MissionManager missions = MissionManager.Instance;
            GameManager game = GameManager.Instance;
            bool campaignPlaying = missions != null && missions.CurrentView == MissionManager.View.Playing;
            bool inMenu = missions != null && missions.CurrentView != MissionManager.View.Playing
                && missions.CurrentView != MissionManager.View.Paused && missions.CurrentView != MissionManager.View.Complete
                && missions.CurrentView != MissionManager.View.Failed;
            if (inMenu && !wasInMenu) ResetToDefault();
            wasInMenu = inMenu;

            float dt = Time.deltaTime;
            if (campaignPlaying && (game == null || !game.IsHalted))
            {
                hour = Mathf.Repeat(hour + hoursPerMinute * dt / 60f, 24f);
                if (changingWeather && Time.time >= nextWeatherChange)
                {
                    nextWeatherChange = Time.time + Random.Range(150f, 260f);
                    Weather next = (Weather)Random.Range(0, 5);
                    if (next != weather)
                    {
                        weather = next;
                        if (game != null) game.Notify("WEATHER: " + WeatherName(weather));
                    }
                }
                UpdateGearKeys();
            }

            WeatherTargets(weather, out float cloudTarget, out float rainTarget, out float fogTarget);
            cloud = Mathf.MoveTowards(cloud, cloudTarget, dt * 0.08f);
            rain = Mathf.MoveTowards(rain, rainTarget, dt * 0.08f);
            fogScale = Mathf.MoveTowards(fogScale, fogTarget, dt * 0.25f);

            UpdateThunder(campaignPlaying);
            ApplyLight();
            UpdateRain();
        }

        // ---------- Light, sky and haze ----------

        private void ApplyLight()
        {
            // 06:00 sunrise, 12:00 overhead, 18:00 sunset.
            float angle = (hour - 6f) * 15f;
            float sunHeight = Mathf.Sin(angle * Mathf.Deg2Rad);
            float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0.28f, sunHeight));
            float twilight = Mathf.Clamp01(1f - Mathf.Abs(sunHeight) / 0.32f);
            darkness = 1f - day;
            float overcast = 1f - 0.7f * cloud;

            if (sun != null)
            {
                bool sunUp = sunHeight >= 0f;
                // After sunset the same light becomes the moon, on the opposite arc.
                sun.transform.rotation = Quaternion.Euler(Mathf.Clamp(sunUp ? angle : angle - 180f, 4f, 176f), baseYaw, 0f);
                if (sunUp)
                {
                    sun.color = Color.Lerp(baseSunColour, new Color(1f, 0.55f, 0.32f), twilight * 0.8f);
                    sun.intensity = baseSunIntensity * Mathf.SmoothStep(0f, 1f, sunHeight / 0.3f) * overcast + flash * 2.5f;
                }
                else
                {
                    sun.color = new Color(0.55f, 0.66f, 1f);
                    sun.intensity = moonIntensity * Mathf.SmoothStep(0f, 1f, -sunHeight / 0.3f) * (1f - 0.4f * cloud) + flash * 2.5f;
                }
            }

            // Ambient light: blue and faint at night, and a little extra through night-vision goggles.
            float dim = 1f - 0.35f * cloud * day - 0.15f * cloud;
            float boost = flash * 0.5f + (NightVisionOn ? 0.05f * darkness : 0f);
            Color lift = new Color(boost, boost, boost, 0f);
            RenderSettings.ambientSkyColor = Color.Lerp(nightSky, baseAmbientSky, day) * dim + lift;
            RenderSettings.ambientEquatorColor = Color.Lerp(nightEquator, baseAmbientEquator, day) * dim + lift;
            RenderSettings.ambientGroundColor = Color.Lerp(nightGround, baseAmbientGround, day) * dim + lift;
            RenderSettings.reflectionIntensity = Mathf.Lerp(0.2f, 1f, day) * (1f - 0.4f * cloud);

            if (sky != null)
            {
                if (sky.HasProperty("_Exposure"))
                    sky.SetFloat("_Exposure", baseExposure * Mathf.Lerp(nightSkyExposure, 1f, day) * (1f - 0.5f * cloud) + flash * 0.4f);
                if (sky.HasProperty("_Tint"))
                {
                    Color tint = Color.Lerp(new Color(0.26f, 0.33f, 0.52f), new Color(0.5f, 0.5f, 0.5f), day);
                    tint = Color.Lerp(tint, new Color(0.62f, 0.42f, 0.33f), twilight * 0.55f * (1f - cloud));
                    sky.SetColor("_Tint", tint);
                }
            }

            // Haze. Under water the player's own murk is left alone.
            PlayerController player = PlayerController.Instance;
            if (player == null || !player.Underwater)
            {
                MapManager maps = MapManager.Instance;
                float density = maps != null && maps.Current < maps.fogDensity.Length ? maps.fogDensity[maps.Current] : baseFogDensity;
                Color colour = maps != null && maps.Current < maps.fogColour.Length ? maps.fogColour[maps.Current] : baseFogColour;
                Color night = new Color(colour.r * 0.14f, colour.g * 0.17f, colour.b * 0.27f);
                RenderSettings.fogDensity = density * fogScale;
                RenderSettings.fogColor = Color.Lerp(night, colour, day) * (1f - 0.3f * cloud) + new Color(flash, flash, flash, 0f) * 0.3f;
            }

            // What soldiers can make out: little at night, less in fog and rain; a lit flashlight gives the player away.
            float nightSight = Mathf.Lerp(0.38f, 1f, day);
            if (FlashlightOn) nightSight = Mathf.Max(nightSight, 0.9f);
            vision = nightSight * Mathf.Clamp(1f / Mathf.Sqrt(fogScale), 0.5f, 1f) * (1f - 0.15f * rain);
        }

        private void UpdateThunder(bool playing)
        {
            flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 5f);
            if (weather != Weather.Storm || rain < 0.8f || !playing) return;
            if (Time.time >= nextThunder)
            {
                nextThunder = Time.time + Random.Range(9f, 24f);
                flash = 1f;
                thunderSoundAt = Time.time + Random.Range(0.4f, 2.2f);
            }
            if (thunderSoundAt > 0f && Time.time >= thunderSoundAt)
            {
                thunderSoundAt = -1f;
                Effects.Play2D(Effects.ExplosionClip, 0.45f, Random.Range(0.3f, 0.42f));
            }
        }

        // ---------- Rain ----------

        private void UpdateRain()
        {
            if (rain <= 0.01f)
            {
                if (rainParticles != null && rainParticles.isPlaying) rainParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                if (rainAudio != null) rainAudio.volume = 0f;
                return;
            }
            if (rainParticles == null) CreateRain();
            if (rainParticles == null) return;

            PlayerController player = PlayerController.Instance;
            MissionManager missions = MissionManager.Instance;
            Transform view = player != null && player.cameraPivot != null && (missions == null || missions.IsPlaying) ? player.cameraPivot
                : Camera.main != null ? Camera.main.transform : null;
            if (view == null) return;

            // A sheet of rain that travels with the camera, a little ahead of where it looks.
            Vector3 ahead = view.forward;
            ahead.y = 0f;
            rainParticles.transform.position = view.position + Vector3.up * 13f + ahead.normalized * 7f;
            ParticleSystem.EmissionModule emission = rainParticles.emission;
            emission.rateOverTime = 2600f * rain;
            // Rain catches less light at night.
            if (rainMaterial != null)
            {
                Color drop = new Color(0.78f, 0.84f, 0.92f, 0.2f) * Mathf.Lerp(0.3f, 1f, 1f - darkness);
                if (rainMaterial.HasProperty("_BaseColor")) rainMaterial.SetColor("_BaseColor", drop);
                if (rainMaterial.HasProperty("_Color")) rainMaterial.SetColor("_Color", drop);
            }
            if (!rainParticles.isPlaying) rainParticles.Play();
            if (rainAudio != null) rainAudio.volume = Mathf.MoveTowards(rainAudio.volume, 0.32f * rain, Time.deltaTime * 0.5f);
        }

        private void CreateRain()
        {
            Material material = null;
            WeaponController weapons = WeaponController.Instance;
            if (weapons != null && weapons.arcMaterial != null) material = new Material(weapons.arcMaterial);
            else
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (shader != null) material = new Material(shader);
            }
            if (material == null) return;
            rainMaterial = material;

            GameObject rainObject = new GameObject("Rain");
            rainObject.transform.SetParent(transform, false);
            rainObject.transform.rotation = Quaternion.LookRotation(new Vector3(0.12f, -1f, 0.05f));
            rainParticles = rainObject.AddComponent<ParticleSystem>();
            rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = rainParticles.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = 0.8f;
            main.startSpeed = 24f;
            main.startSize = 0.014f;
            main.startColor = Color.white;
            main.maxParticles = 3200;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.ShapeModule shape = rainParticles.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(38f, 38f, 0.5f);

            ParticleSystemRenderer renderer = rainObject.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 0f;
            renderer.velocityScale = 0.03f;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            rainAudio = rainObject.AddComponent<AudioSource>();
            rainAudio.clip = RainClip();
            rainAudio.loop = true;
            rainAudio.spatialBlend = 0f;
            rainAudio.volume = 0f;
            rainAudio.Play();
        }

        /// <summary>A two-second loop of soft hiss, made in code: filtered noise that fades into itself at the join.</summary>
        private static AudioClip RainClip()
        {
            const int rate = 22050;
            int length = rate * 2;
            float[] raw = new float[length];
            System.Random random = new System.Random(11);
            float low = 0f, slow = 0f;
            for (int i = 0; i < length; i++)
            {
                float white = (float)random.NextDouble() * 2f - 1f;
                low += (white - low) * 0.35f;
                slow += (white - slow) * 0.02f;
                raw[i] = (low - slow) * 0.5f;
            }
            // Blend the start into the end so the loop has no click.
            int blend = rate / 5;
            float[] samples = new float[length - blend];
            for (int i = 0; i < samples.Length; i++)
            {
                float mix = i < blend ? i / (float)blend : 1f;
                samples[i] = raw[i] * mix + (i < blend ? raw[samples.Length + i] * (1f - mix) : 0f);
            }
            AudioClip clip = AudioClip.Create("Rain", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        // ---------- Flashlight and night vision ----------

        private void UpdateGearKeys()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.lKey.wasPressedThisFrame)
            {
                SetFlashlight(!FlashlightOn);
                Effects.Play2D(Effects.ClickClip, 0.6f, FlashlightOn ? 1.4f : 1.1f);
            }
            if (keyboard.nKey.wasPressedThisFrame)
            {
                SetNightVision(!NightVisionOn);
                Effects.Play2D(Effects.ClickClip, 0.6f, NightVisionOn ? 1.8f : 0.8f);
            }
        }

        private void SetFlashlight(bool on)
        {
            FlashlightOn = on;
            if (on && flashlight == null)
            {
                PlayerController player = PlayerController.Instance;
                if (player == null || player.cameraPivot == null) { FlashlightOn = false; return; }
                GameObject lightObject = new GameObject("Flashlight");
                lightObject.transform.SetParent(player.cameraPivot, false);
                // Out past the muzzle, so the beam does not light up the player's own weapon.
                lightObject.transform.localPosition = new Vector3(0f, -0.05f, 1.05f);
                flashlight = lightObject.AddComponent<Light>();
                flashlight.type = LightType.Spot;
                flashlight.color = new Color(1f, 0.96f, 0.86f);
                flashlight.range = 48f;
                flashlight.spotAngle = 58f;
                flashlight.innerSpotAngle = 30f;
                flashlight.shadows = LightShadows.None;
            }
            if (flashlight != null)
            {
                flashlight.enabled = FlashlightOn;
                flashlight.intensity = flashlightIntensity;
            }
        }

        private void SetNightVision(bool on)
        {
            NightVisionOn = on;
            if (on && nightVision == null)
            {
                GameObject volumeObject = new GameObject("Night Vision");
                volumeObject.transform.SetParent(transform, false);
                nightVision = volumeObject.AddComponent<Volume>();
                nightVision.isGlobal = true;
                nightVision.priority = 50f;
                VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
                ColorAdjustments colour = profile.Add<ColorAdjustments>(true);
                colour.postExposure.Override(nightVisionExposure);
                colour.colorFilter.Override(new Color(0.12f, 1f, 0.18f));
                colour.contrast.Override(12f);
                Vignette vignette = profile.Add<Vignette>(true);
                vignette.intensity.Override(0.5f);
                vignette.smoothness.Override(0.4f);
                FilmGrain grain = profile.Add<FilmGrain>(true);
                grain.type.Override(FilmGrainLookup.Medium3);
                grain.intensity.Override(0.7f);
                grain.response.Override(0.2f);
                nightVision.profile = profile;
            }
            if (nightVision != null) nightVision.weight = on ? 1f : 0f;
        }

        // ---------- HUD ----------

        private static string WeatherName(Weather kind)
        {
            switch (kind)
            {
                case Weather.Overcast: return "OVERCAST";
                case Weather.Fog: return "FOG";
                case Weather.Rain: return "RAIN";
                case Weather.Storm: return "STORM";
                default: return "CLEAR";
            }
        }

        private void OnGUI()
        {
            MissionManager missions = MissionManager.Instance;
            if (missions == null || missions.CurrentView != MissionManager.View.Playing) return;
            if (hudStyle == null)
            {
                hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, font = missions.bodyFont };
                hudStyle.normal.textColor = Color.white;
            }

            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            int minutes = Mathf.FloorToInt(hour * 60f);
            string line = (minutes / 60 % 24).ToString("00") + ":" + (minutes % 60).ToString("00") + "   " + WeatherName(weather);
            // The gear is only worth mentioning once it is getting dark.
            if (darkness > 0.3f || FlashlightOn || NightVisionOn)
                line += "      [L] LIGHT " + (FlashlightOn ? "ON" : "OFF") + "    [N] NIGHT VISION " + (NightVisionOn ? "ON" : "OFF");
            GUI.color = new Color(0f, 0f, 0f, 0.35f);
            GUI.DrawTexture(new Rect(20, 186, darkness > 0.3f || FlashlightOn || NightVisionOn ? 560 : 190, 30), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.85f);
            GUI.Label(new Rect(30, 187, 540, 28), line, hudStyle);
            GUI.color = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }
    }
}
