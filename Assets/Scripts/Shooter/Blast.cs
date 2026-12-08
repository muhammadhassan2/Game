using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// One explosion: a white flash, a rolling fireball that cools from yellow to dark red,
    /// a column of smoke, flying sparks and clods of earth, a shock ring across the ground
    /// and a scorch mark left behind. Everything is made in code and removes itself.
    /// </summary>
    public class Blast : MonoBehaviour
    {
        private static Texture2D fireTexture, smokeTexture, ringTexture, softTexture, scorchTexture;
        private static Material fireMaterial, smokeMaterial, ringMaterial, softMaterial, scorchMaterial;

        private Light flash;
        private float flashStart;
        private Transform ring;
        private Renderer ringRenderer;
        private float ringSize;
        private Transform core;
        private Renderer coreRenderer;
        private float age;
        private MaterialPropertyBlock block;

        public static void Spawn(Vector3 point, float radius)
        {
            EnsureMaterials();
            GameObject host = new GameObject("Blast");
            host.transform.position = point;
            Blast blast = host.AddComponent<Blast>();
            blast.Build(point, Mathf.Clamp(radius, 2f, 16f));
        }

        // ---------- Textures ----------

        private static float Hash(int x, int y)
        {
            int n = x * 374761393 + y * 668265263;
            n = (n ^ (n >> 13)) * 1274126177;
            return ((n ^ (n >> 16)) & 0xffff) / 65535f;
        }

        private static float Noise(float x, float y)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Mathf.Lerp(Hash(xi, yi), Hash(xi + 1, yi), fx);
            float b = Mathf.Lerp(Hash(xi, yi + 1), Hash(xi + 1, yi + 1), fx);
            return Mathf.Lerp(a, b, fy);
        }

        /// <summary>Layered noise: the billowing, uneven look of fire and smoke.</summary>
        private static float Billow(float x, float y)
        {
            float total = 0f, amplitude = 0.5f, frequency = 1f;
            for (int i = 0; i < 4; i++)
            {
                total += Noise(x * frequency, y * frequency) * amplitude;
                amplitude *= 0.5f;
                frequency *= 2.1f;
            }
            return total / 0.9375f;
        }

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

        private static Material Sprite(Texture2D texture)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            Material material = new Material(shader);
            material.mainTexture = texture;
            return material;
        }

        private static void EnsureMaterials()
        {
            if (fireMaterial != null) return;

            // Fire: a ragged, lumpy ball with a solid heart.
            fireTexture = MakeTexture(128, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float lumps = Billow(x * 3.2f + 11f, y * 3.2f + 5f);
                float edge = 0.62f + lumps * 0.38f;
                float body = Mathf.Clamp01((edge - d) * 3.2f);
                float heart = Mathf.Clamp01(1f - d * 1.6f);
                float a = Mathf.Clamp01(body * (0.55f + lumps * 0.6f) + heart * 0.4f);
                return new Color(1f, 1f, 1f, a);
            });
            fireMaterial = Sprite(fireTexture);

            // Smoke: softer and more broken up.
            smokeTexture = MakeTexture(128, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float lumps = Billow(x * 2.6f + 3f, y * 2.6f + 17f);
                float edge = 0.55f + lumps * 0.45f;
                float a = Mathf.Clamp01((edge - d) * 2.2f) * (0.5f + lumps * 0.5f);
                return new Color(1f, 1f, 1f, a * a * 1.3f);
            });
            smokeMaterial = Sprite(smokeTexture);

            // Shock ring: a thin bright band.
            ringTexture = MakeTexture(128, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float band = Mathf.Clamp01(1f - Mathf.Abs(d - 0.86f) / 0.12f);
                return new Color(1f, 1f, 1f, band * band);
            });
            ringMaterial = Sprite(ringTexture);

            softTexture = MakeTexture(64, (x, y) =>
            {
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y));
                return new Color(1f, 1f, 1f, a * a);
            });
            softMaterial = Sprite(softTexture);

            // Scorch: black in the middle, with streaks thrown outward.
            scorchTexture = MakeTexture(128, (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float angle = Mathf.Atan2(y, x);
                float streaks = 0.75f + 0.25f * Mathf.Sin(angle * 9f) * Mathf.Sin(angle * 4f + 1f);
                float a = Mathf.Clamp01((streaks * 0.95f - d) * 1.8f) * (0.6f + 0.4f * Billow(x * 4f, y * 4f));
                return new Color(0.03f, 0.03f, 0.03f, Mathf.Clamp01(a) * 0.85f);
            });
            scorchMaterial = Sprite(scorchTexture);
        }

        // ---------- Particles ----------

        private ParticleSystem Particles(string name, Material material, float gravity, float drag, Gradient colour, AnimationCurve size, bool stretched)
        {
            GameObject host = new GameObject(name);
            host.transform.SetParent(transform, false);
            ParticleSystem system = host.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = system.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 120;
            main.startSpeed = 0f;
            main.gravityModifier = gravity;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;

            ParticleSystem.ColorOverLifetimeModule colourModule = system.colorOverLifetime;
            colourModule.enabled = true;
            colourModule.color = colour;

            if (size != null)
            {
                ParticleSystem.SizeOverLifetimeModule sizeModule = system.sizeOverLifetime;
                sizeModule.enabled = true;
                sizeModule.size = new ParticleSystem.MinMaxCurve(1f, size);
            }
            if (drag > 0f)
            {
                ParticleSystem.LimitVelocityOverLifetimeModule limit = system.limitVelocityOverLifetime;
                limit.enabled = true;
                limit.drag = drag;
                limit.multiplyDragByParticleSize = false;
                limit.multiplyDragByParticleVelocity = true;
            }

            ParticleSystemRenderer renderer = host.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (stretched)
            {
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.06f;
                renderer.lengthScale = 1.5f;
            }
            system.Play();
            return system;
        }

        private static Gradient Colours(params (Color colour, float time)[] keys)
        {
            GradientColorKey[] colours = new GradientColorKey[keys.Length];
            GradientAlphaKey[] alphas = new GradientAlphaKey[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                colours[i] = new GradientColorKey(keys[i].colour, keys[i].time);
                alphas[i] = new GradientAlphaKey(keys[i].colour.a, keys[i].time);
            }
            Gradient gradient = new Gradient();
            gradient.SetKeys(colours, alphas);
            return gradient;
        }

        private static void Emit(ParticleSystem system, Vector3 position, Vector3 velocity, float size, float lifetime, float spin = 0f)
        {
            ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                startSize = size,
                startLifetime = lifetime,
                startColor = Color.white,
                rotation = Random.Range(0f, 360f),
                angularVelocity = spin,
            };
            system.Emit(emit, 1);
        }

        // ---------- The explosion ----------

        private void Build(Vector3 point, float radius)
        {
            block = new MaterialPropertyBlock();
            float scale = radius / 7f; // A hand grenade is about 1.

            // How far above the ground is it? Air bursts throw no earth and leave no mark.
            float ground = MissionManager.GroundHeight(point.x, point.z);
            bool onGround = point.y - ground < 2.2f;
            if (Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out RaycastHit floor, 3f, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                onGround = true;
                ground = floor.point.y;
            }
            Vector3 up = Vector3.up;

            // Fireball: lumps of flame thrown out, slowing fast, cooling as they go.
            Gradient fireColours = Colours(
                (new Color(1f, 0.97f, 0.8f, 1f), 0f), (new Color(1f, 0.72f, 0.22f, 1f), 0.18f),
                (new Color(0.95f, 0.36f, 0.08f, 0.9f), 0.45f), (new Color(0.35f, 0.1f, 0.05f, 0.55f), 0.75f), (new Color(0.1f, 0.08f, 0.07f, 0f), 1f));
            AnimationCurve swell = new AnimationCurve(new Keyframe(0f, 0.25f), new Keyframe(0.25f, 0.85f), new Keyframe(1f, 1.15f));
            ParticleSystem fire = Particles("Fire", fireMaterial, -0.2f, 1.5f, fireColours, swell, false);
            int flames = Mathf.RoundToInt(Mathf.Lerp(16f, 28f, Mathf.InverseLerp(0.5f, 2f, scale)));
            for (int i = 0; i < flames; i++)
            {
                Vector3 direction = Random.onUnitSphere;
                if (onGround) direction.y = Mathf.Abs(direction.y) * 0.9f + 0.1f;
                Emit(fire, point + direction * 0.5f * scale, direction * Random.Range(6f, 15f) * scale + up * 2.5f,
                    Random.Range(3.4f, 5.8f) * scale, Random.Range(0.5f, 0.95f), Random.Range(-90f, 90f));
            }

            // Smoke: slower, darker, rising for several seconds.
            Gradient smokeColours = Colours(
                (new Color(0.32f, 0.26f, 0.2f, 0f), 0f), (new Color(0.2f, 0.18f, 0.16f, 0.6f), 0.12f),
                (new Color(0.18f, 0.18f, 0.18f, 0.38f), 0.55f), (new Color(0.22f, 0.22f, 0.22f, 0f), 1f));
            AnimationCurve spread = new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.3f, 0.8f), new Keyframe(1f, 1.5f));
            ParticleSystem smoke = Particles("Smoke", smokeMaterial, -0.08f, 0.8f, smokeColours, spread, false);
            int puffs = Mathf.RoundToInt(Mathf.Lerp(14f, 24f, Mathf.InverseLerp(0.5f, 2f, scale)));
            for (int i = 0; i < puffs; i++)
            {
                Vector3 direction = Random.insideUnitSphere;
                direction.y = Mathf.Abs(direction.y);
                Emit(smoke, point + direction * 1.2f * scale, direction * Random.Range(2.5f, 6.5f) * scale + up * Random.Range(2f, 4.5f),
                    Random.Range(4.5f, 8f) * scale, Random.Range(2.6f, 4.6f), Random.Range(-35f, 35f));
            }

            // Sparks: fast, bright streaks that arc and fall.
            Gradient sparkColours = Colours(
                (new Color(1f, 0.95f, 0.7f, 1f), 0f), (new Color(1f, 0.6f, 0.2f, 1f), 0.5f), (new Color(0.8f, 0.2f, 0.05f, 0f), 1f));
            ParticleSystem sparks = Particles("Sparks", softMaterial, 1.1f, 0.4f, sparkColours, null, true);
            for (int i = 0; i < 60; i++)
            {
                Vector3 direction = Random.onUnitSphere;
                if (onGround) direction.y = Mathf.Abs(direction.y) + 0.15f;
                Emit(sparks, point, direction.normalized * Random.Range(9f, 26f) * Mathf.Sqrt(scale), Random.Range(0.16f, 0.36f) * Mathf.Sqrt(scale), Random.Range(0.6f, 1.5f));
            }

            if (onGround)
            {
                // Earth and stones thrown up, falling back.
                Gradient dirtColours = Colours(
                    (new Color(0.2f, 0.16f, 0.11f, 1f), 0f), (new Color(0.17f, 0.14f, 0.1f, 1f), 0.8f), (new Color(0.17f, 0.14f, 0.1f, 0f), 1f));
                ParticleSystem dirt = Particles("Debris", softMaterial, 1.6f, 0f, dirtColours, null, false);
                for (int i = 0; i < 26; i++)
                {
                    Vector3 direction = Random.insideUnitSphere;
                    direction.y = Mathf.Abs(direction.y) * 1.6f + 0.6f;
                    Emit(dirt, point, direction.normalized * Random.Range(6f, 15f) * Mathf.Sqrt(scale), Random.Range(0.22f, 0.6f) * scale, Random.Range(1.1f, 2.1f));
                }

                // Low dust rolling out along the ground.
                Gradient dustColours = Colours(
                    (new Color(0.45f, 0.4f, 0.32f, 0f), 0f), (new Color(0.42f, 0.38f, 0.3f, 0.45f), 0.15f), (new Color(0.4f, 0.37f, 0.3f, 0f), 1f));
                ParticleSystem dust = Particles("Dust", smokeMaterial, 0f, 2.4f, dustColours, spread, false);
                for (int i = 0; i < 12; i++)
                {
                    float angle = i / 12f * Mathf.PI * 2f + Random.Range(-0.2f, 0.2f);
                    Vector3 direction = new Vector3(Mathf.Cos(angle), 0.08f, Mathf.Sin(angle));
                    Emit(dust, new Vector3(point.x, ground + 0.4f, point.z), direction * Random.Range(10f, 17f) * scale, Random.Range(3f, 4.8f) * scale, Random.Range(1.4f, 2.4f));
                }

                // Shock ring racing out across the ground.
                GameObject ringObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(ringObject.GetComponent<Collider>());
                ringObject.name = "Shock Ring";
                ring = ringObject.transform;
                ring.SetParent(transform, false);
                ring.position = new Vector3(point.x, ground + 0.12f, point.z);
                ring.rotation = Quaternion.Euler(90f, 0f, 0f);
                ringRenderer = ringObject.GetComponent<Renderer>();
                ringRenderer.sharedMaterial = ringMaterial;
                ringRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                ringSize = radius * 2.6f;

                // Scorch mark, left behind after the blast object has gone.
                GameObject scorch = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(scorch.GetComponent<Collider>());
                scorch.name = "Scorch";
                scorch.transform.position = new Vector3(point.x, ground + 0.09f, point.z);
                scorch.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f);
                scorch.transform.localScale = Vector3.one * radius * 1.1f;
                Renderer scorchRenderer = scorch.GetComponent<Renderer>();
                scorchRenderer.sharedMaterial = scorchMaterial;
                scorchRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Destroy(scorch, 45f);
            }

            // The first instant: a white-hot core and a burst of light.
            GameObject coreObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(coreObject.GetComponent<Collider>());
            coreObject.name = "Core";
            core = coreObject.transform;
            core.SetParent(transform, false);
            core.position = point;
            core.localScale = Vector3.one * radius * 1.5f;
            coreRenderer = coreObject.GetComponent<Renderer>();
            coreRenderer.sharedMaterial = softMaterial;
            coreRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            flash = gameObject.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.color = new Color(1f, 0.68f, 0.3f);
            flash.range = radius * 4f;
            flashStart = 9f + radius * 1.2f;
            flash.intensity = flashStart;

            Destroy(gameObject, 5f);
        }

        private void Update()
        {
            age += Time.deltaTime;

            if (flash != null) flash.intensity = Mathf.Lerp(flashStart, 0f, Mathf.Clamp01(age / 0.35f));

            if (core != null)
            {
                float t = Mathf.Clamp01(age / 0.12f);
                Camera view = Camera.main;
                if (view != null) core.rotation = view.transform.rotation;
                block.SetColor("_Color", new Color(1f, 0.95f, 0.8f, 1f - t));
                coreRenderer.SetPropertyBlock(block);
                if (t >= 1f) { Destroy(core.gameObject); core = null; }
            }

            if (ring != null)
            {
                float t = Mathf.Clamp01(age / 0.4f);
                ring.localScale = Vector3.one * Mathf.Lerp(ringSize * 0.15f, ringSize, Mathf.Sqrt(t));
                block.SetColor("_Color", new Color(1f, 0.9f, 0.75f, (1f - t) * 0.6f));
                ringRenderer.SetPropertyBlock(block);
                if (t >= 1f) { Destroy(ring.gameObject); ring = null; }
            }
        }
    }
}
