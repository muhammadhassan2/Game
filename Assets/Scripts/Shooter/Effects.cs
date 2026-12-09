using System.Collections.Generic;
using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Combat effects: muzzle flashes, moving tracers, shell casings, impact dust, sparks,
    /// blood, bullet holes, explosions, and sound playback. Recorded sounds from
    /// <see cref="GameAudio"/> are used when present; otherwise sounds are generated.
    /// </summary>
    public static class Effects
    {
        private const int SampleRate = 44100;
        private const int MaxBulletHoles = 60;

        private static Material lineMaterial, flashMaterial, holeMaterial, softMaterial, fireMaterial, brassMaterial;
        private static Texture2D flashTexture, holeTexture, softTexture;
        private static ParticleSystem dustSystem, sparkSystem, bloodSystem, smokeSystem;
        private static readonly Queue<GameObject> bulletHoles = new Queue<GameObject>();
        private static AudioSource source2D;
        private static AudioClip shotClip, enemyShotClip, hitClip, killClip, explosionClip, reloadClip, clickClip, hurtClip;

        /// <summary>Recorded sounds, set by GameAudio. When empty, the generated sound is used.</summary>
        public static AudioClip RealShot, RealPistolShot, RealEnemyShot, RealReload, RealExplosion, RealClick;
        public static AudioClip[] RealFootsteps, RealRicochets;
        public static AudioClip RealImpact, RealBodyFall;
        public static AudioClip RealAkShot, RealHeavyShot, RealRocketLaunch, RealRotor;
        public static AudioClip[] RealExplosions;

        /// <summary>True when the rocket launch recording is there (the stand-in is the explosion played fast).</summary>
        public static bool HasRocketLaunch => RealRocketLaunch != null;
        public static AudioClip AkShotClip => RealAkShot != null ? RealAkShot : ShotClip;
        /// <summary>A full-power rifle round: the marksman rifle and the guns mounted on vehicles and helicopters.</summary>
        public static AudioClip HeavyShotClip => RealHeavyShot != null ? RealHeavyShot : ShotClip;
        public static AudioClip RocketLaunchClip => RealRocketLaunch != null ? RealRocketLaunch : ExplosionClip;
        /// <summary>Pitch to play <see cref="RocketLaunchClip"/> at.</summary>
        public static float RocketLaunchPitch => RealRocketLaunch != null ? Random.Range(0.95f, 1.08f) : 1.7f;

        public static AudioClip PistolShotClip => RealPistolShot != null ? RealPistolShot : ShotClip;
        public static AudioClip ShotClip => RealShot != null ? RealShot : shotClip != null ? shotClip : shotClip = MakeShot("Shot", 0.22f, 0.55f);
        public static AudioClip EnemyShotClip => RealEnemyShot != null ? RealEnemyShot : enemyShotClip != null ? enemyShotClip : enemyShotClip = MakeShot("EnemyShot", 0.3f, 0.25f);
        public static AudioClip HitClip => hitClip != null ? hitClip : hitClip = MakeTone("Hit", 1500f, 0.045f);
        public static AudioClip KillClip => killClip != null ? killClip : killClip = MakeTone("Kill", 2100f, 0.09f);
        public static AudioClip ExplosionClip => RealExplosions != null && RealExplosions.Length > 0 ? RealExplosions[Random.Range(0, RealExplosions.Length)]
            : RealExplosion != null ? RealExplosion : explosionClip != null ? explosionClip : explosionClip = MakeExplosion();
        public static AudioClip ReloadClip => RealReload != null ? RealReload : reloadClip != null ? reloadClip : reloadClip = MakeReload();
        public static AudioClip ClickClip => RealClick != null ? RealClick : clickClip != null ? clickClip : clickClip = MakeClick("Click", 0.03f);
        public static AudioClip HurtClip => hurtClip != null ? hurtClip : hurtClip = MakeTone("Hurt", 160f, 0.12f);

        // ---------- Textures and materials ----------

        private static Texture2D MakeTexture(int size, System.Func<float, float, Color> pixel)
        {
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.wrapMode = TextureWrapMode.Clamp;
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = pixel((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }

        private static Material SpriteMaterial(Texture2D texture)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            Material material = new Material(shader);
            material.mainTexture = texture;
            return material;
        }

        private static void EnsureMaterials()
        {
            if (softMaterial != null) return;

            // Soft round blob for dust, smoke, blood and sparks.
            softTexture = MakeTexture(64, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float a = Mathf.Clamp01(1f - d);
                return new Color(1f, 1f, 1f, a * a);
            });
            softMaterial = SpriteMaterial(softTexture);

            // Star-shaped muzzle flash: hot core with uneven spikes.
            flashTexture = MakeTexture(128, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float angle = Mathf.Atan2(y, x);
                float spikes = Mathf.Pow(Mathf.Abs(Mathf.Cos(angle * 2.5f)), 6f) * 0.75f + Mathf.Pow(Mathf.Abs(Mathf.Sin(angle * 1.5f + 0.6f)), 10f) * 0.5f;
                float reach = 0.28f + spikes * 0.72f;
                float core = Mathf.Clamp01(1f - d / 0.3f);
                float flame = Mathf.Clamp01(1f - d / reach);
                float a = Mathf.Clamp01(core + flame * flame);
                return new Color(1f, Mathf.Lerp(0.55f, 1f, core + flame * 0.5f), Mathf.Lerp(0.15f, 0.9f, core), a);
            });
            flashMaterial = SpriteMaterial(flashTexture);

            // Bullet hole: dark centre with a scorched, ragged rim.
            holeTexture = MakeTexture(64, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float ragged = 0.08f * Mathf.Sin(Mathf.Atan2(y, x) * 7f) + 0.05f * Mathf.Sin(Mathf.Atan2(y, x) * 13f + 1f);
                float hole = Mathf.Clamp01((0.38f + ragged - d) * 12f);
                float scorch = Mathf.Clamp01(1f - d) * 0.55f;
                float a = Mathf.Clamp01(hole + scorch * scorch);
                float shade = Mathf.Lerp(0.16f, 0.02f, hole);
                return new Color(shade, shade, shade, a);
            });
            holeMaterial = SpriteMaterial(holeTexture);

            Shader lineShader = Shader.Find("Sprites/Default");
            lineMaterial = lineShader != null ? new Material(lineShader) : SpriteMaterial(softTexture);

            fireMaterial = UnlitMaterial(new Color(1f, 0.55f, 0.1f));
            brassMaterial = LitMaterial(new Color(0.78f, 0.6f, 0.25f), 0.9f, 0.7f);
        }

        private static Material UnlitMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            Material material = new Material(shader);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            material.color = color;
            return material;
        }

        private static Material LitMaterial(Color color, float metallic, float smoothness)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return UnlitMaterial(color);
            Material material = new Material(shader);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            return material;
        }

        private static ParticleSystem MakeParticles(string name, float gravity, float lifetime)
        {
            GameObject host = new GameObject(name);
            ParticleSystem system = host.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = system.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            main.startLifetime = lifetime;
            main.startSpeed = 0f;
            main.gravityModifier = gravity;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;

            // Fade each particle out over its life.
            ParticleSystem.ColorOverLifetimeModule fade = system.colorOverLifetime;
            fade.enabled = true;
            Gradient gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;

            ParticleSystemRenderer renderer = host.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = softMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            system.Play();
            return system;
        }

        private static void EnsureParticles()
        {
            EnsureMaterials();
            if (dustSystem == null) dustSystem = MakeParticles("Impact Dust", 0.25f, 0.6f);
            if (sparkSystem == null) sparkSystem = MakeParticles("Impact Sparks", 1.2f, 0.22f);
            if (bloodSystem == null) bloodSystem = MakeParticles("Blood", 1.4f, 0.45f);
            if (smokeSystem == null) smokeSystem = MakeParticles("Gun Smoke", -0.05f, 0.9f);
        }

        private static void Burst(ParticleSystem system, Vector3 position, Vector3 direction, int count, float speed, float spread, float minSize, float maxSize, Color color)
        {
            for (int i = 0; i < count; i++)
            {
                ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams
                {
                    position = position,
                    velocity = direction * speed * Random.Range(0.5f, 1f) + Random.insideUnitSphere * spread,
                    startSize = Random.Range(minSize, maxSize),
                    startColor = color,
                };
                system.Emit(emit, 1);
            }
        }

        // ---------- Visuals ----------

        private static GameObject Quad(string name, Material material)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(quad.GetComponent<Collider>());
            quad.name = name;
            Renderer renderer = quad.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return quad;
        }

        /// <summary>Flash at a gun muzzle: crossed flame sprites, a burst of light and a wisp of smoke.</summary>
        public static void MuzzleFlash(Vector3 position, Vector3 forward, Transform parent, float size)
        {
            EnsureParticles();
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;

            GameObject root = new GameObject("Muzzle Flash");
            root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
            if (parent != null) root.transform.SetParent(parent, true);

            // Face-on star plus two side flames, so it reads from any angle.
            GameObject front = Quad("Front", flashMaterial);
            front.transform.SetParent(root.transform, false);
            front.transform.localScale = Vector3.one * size * Random.Range(0.8f, 1.2f);
            for (int i = 0; i < 2; i++)
            {
                GameObject side = Quad("Side", flashMaterial);
                side.transform.SetParent(root.transform, false);
                side.transform.localRotation = Quaternion.Euler(i * 90f, 90f, 0f);
                side.transform.localPosition = new Vector3(0f, 0f, size * 0.45f);
                side.transform.localScale = new Vector3(size * 1.5f, size * 0.55f, 1f);
            }

            Light light = root.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.75f, 0.35f);
            light.range = 8f;
            light.intensity = 5f;
            light.shadows = LightShadows.None;
            Object.Destroy(root, 0.045f);

            Burst(smokeSystem, position + forward * 0.1f, forward, 1, 1.2f, 0.25f, 0.12f, 0.22f, new Color(0.75f, 0.75f, 0.75f, 0.22f));
        }

        /// <summary>A short bright streak that flies from the muzzle to the point of impact.</summary>
        public static void Tracer(Vector3 from, Vector3 to, Color color)
        {
            EnsureMaterials();
            GameObject tracerObject = new GameObject("Tracer");
            LineRenderer line = tracerObject.AddComponent<LineRenderer>();
            line.sharedMaterial = lineMaterial;
            line.positionCount = 2;
            line.startWidth = 0.012f;
            line.endWidth = 0.03f;
            line.startColor = new Color(color.r, color.g, color.b, 0f);
            line.endColor = color;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            tracerObject.AddComponent<TracerStreak>().Launch(line, from, to);
        }

        /// <summary>Ejects a spent brass casing that tumbles to the ground.</summary>
        public static void ShellCasing(Vector3 position, Vector3 velocity, Quaternion rotation)
        {
            EnsureMaterials();
            GameObject shell = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shell.name = "Shell";
            shell.layer = 2;
            shell.transform.SetPositionAndRotation(position, rotation * Quaternion.Euler(90f, 0f, 0f));
            shell.transform.localScale = new Vector3(0.012f, 0.02f, 0.012f);
            Renderer renderer = shell.GetComponent<Renderer>();
            renderer.sharedMaterial = brassMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Rigidbody body = shell.AddComponent<Rigidbody>();
            body.mass = 0.02f;
            body.AddForce(velocity, ForceMode.VelocityChange);
            body.AddTorque(Random.insideUnitSphere * 30f, ForceMode.VelocityChange);
            Object.Destroy(shell, 2.5f);
        }

        public static void Impact(Vector3 point, Vector3 normal, bool flesh)
        {
            EnsureParticles();
            if (flesh)
            {
                PlayAt(RealImpact, point, 0.6f, Random.Range(0.65f, 0.8f));
                Burst(bloodSystem, point, normal, 7, 2.2f, 1.1f, 0.05f, 0.13f, new Color(0.45f, 0.02f, 0.02f, 0.9f));
                return;
            }

            Burst(dustSystem, point + normal * 0.03f, normal, 6, 1.6f, 0.7f, 0.1f, 0.26f, new Color(0.5f, 0.45f, 0.37f, 0.55f));
            Burst(sparkSystem, point + normal * 0.02f, normal, 4, 4.5f, 2f, 0.02f, 0.045f, new Color(1f, 0.85f, 0.45f, 1f));

            // Most rounds thud into the surface; some whine off it.
            if (RealRicochets != null && RealRicochets.Length > 0 && Random.value < 0.3f)
                PlayAt(RealRicochets[Random.Range(0, RealRicochets.Length)], point, 0.5f, Random.Range(0.9f, 1.1f));
            else PlayAt(RealImpact, point, 0.5f, Random.Range(0.9f, 1.2f));

            GameObject hole = Quad("Bullet Hole", holeMaterial);
            hole.transform.position = point + normal * 0.012f;
            hole.transform.rotation = Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            hole.transform.localScale = Vector3.one * Random.Range(0.09f, 0.13f);
            bulletHoles.Enqueue(hole);
            Object.Destroy(hole, 20f);
            while (bulletHoles.Count > MaxBulletHoles)
            {
                GameObject old = bulletHoles.Dequeue();
                if (old != null) Object.Destroy(old);
            }
        }

        public static void Explosion(Vector3 point, float radius)
        {
            Blast.Spawn(point, radius);
            // A blast carries much further than a rifle shot.
            PlayAt(ExplosionClip, point, 1f, Random.Range(0.92f, 1.08f), 260f);
        }

        // ---------- Audio ----------

        /// <summary>One footstep. The local player's own steps are not positioned in 3D.</summary>
        public static void Footstep(Vector3 position, bool local, float volume)
        {
            if (RealFootsteps == null || RealFootsteps.Length == 0) return;
            AudioClip clip = RealFootsteps[Random.Range(0, RealFootsteps.Length)];
            float pitch = Random.Range(0.92f, 1.08f);
            if (local) Play2D(clip, volume * 0.7f, pitch);
            else PlayAt(clip, position, volume, pitch);
        }

        public static void BodyFall(Vector3 position)
        {
            PlayAt(RealBodyFall, position, 0.7f, Random.Range(0.9f, 1.05f));
        }

        public static void Play2D(AudioClip clip, float volume, float pitch = 1f)
        {
            if (clip == null) return;
            if (source2D == null)
            {
                GameObject audioObject = new GameObject("Audio 2D");
                source2D = audioObject.AddComponent<AudioSource>();
                source2D.spatialBlend = 0f;
                source2D.playOnAwake = false;
                source2D.ignoreListenerPause = true;
            }
            source2D.pitch = pitch;
            source2D.PlayOneShot(clip, volume);
        }

        public static void PlayAt(AudioClip clip, Vector3 position, float volume, float pitch = 1f, float range = 90f)
        {
            if (clip == null) return;
            GameObject audioObject = new GameObject("Audio 3D");
            audioObject.transform.position = position;
            AudioSource source = audioObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.volume = volume;
            source.pitch = pitch;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = range > 90f ? 12f : 4f;
            source.maxDistance = range;
            source.Play();
            Object.Destroy(audioObject, clip.length / Mathf.Max(0.1f, pitch) + 0.1f);
        }

        private static AudioClip Build(string name, float[] samples)
        {
            AudioClip clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip MakeShot(string name, float duration, float brightness)
        {
            int count = (int)(duration * SampleRate);
            float[] samples = new float[count];
            System.Random random = new System.Random(7);
            float low = 0f;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                low += brightness * (noise - low);
                float crack = low * Mathf.Exp(-t * 32f);
                float thump = Mathf.Sin(2f * Mathf.PI * 95f * t) * Mathf.Exp(-t * 22f);
                samples[i] = Mathf.Clamp(crack * 0.9f + thump * 0.7f, -1f, 1f);
            }
            return Build(name, samples);
        }

        private static AudioClip MakeExplosion()
        {
            int count = (int)(1.1f * SampleRate);
            float[] samples = new float[count];
            System.Random random = new System.Random(11);
            float low = 0f;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                low += 0.08f * (noise - low);
                float rumble = Mathf.Sin(2f * Mathf.PI * 55f * t) * Mathf.Exp(-t * 6f);
                samples[i] = Mathf.Clamp(low * 3.2f * Mathf.Exp(-t * 4.5f) + rumble * 0.8f, -1f, 1f);
            }
            return Build("Explosion", samples);
        }

        private static AudioClip MakeTone(string name, float frequency, float duration)
        {
            int count = (int)(duration * SampleRate);
            float[] samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                samples[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * Mathf.Exp(-t * (3f / duration)) * 0.6f;
            }
            return Build(name, samples);
        }

        private static AudioClip MakeClick(string name, float duration)
        {
            int count = (int)(duration * SampleRate);
            float[] samples = new float[count];
            System.Random random = new System.Random(3);
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                samples[i] = (float)(random.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 180f) * 0.7f;
            }
            return Build(name, samples);
        }

        private static AudioClip MakeReload()
        {
            int count = (int)(0.9f * SampleRate);
            float[] samples = new float[count];
            System.Random random = new System.Random(5);
            float[] clicks = { 0.05f, 0.45f, 0.75f };
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float value = 0f;
                foreach (float start in clicks)
                {
                    float local = t - start;
                    if (local >= 0f) value += (float)(random.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-local * 120f) * 0.6f;
                }
                samples[i] = Mathf.Clamp(value, -1f, 1f);
            }
            return Build("Reload", samples);
        }
    }
}
