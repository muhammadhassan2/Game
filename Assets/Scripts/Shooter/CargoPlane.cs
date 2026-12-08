using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// The friendly cargo aircraft. It flies a straight pass over a point: to drop a supply
    /// container by parachute, or simply to be seen overhead as an airstrike goes in.
    /// </summary>
    public class CargoPlane : MonoBehaviour
    {
        public Transform[] rotors = new Transform[0];
        public SupplyDrop containerPrefab;
        public float speed = 58f;

        private Vector3 heading;
        private Vector3 dropPoint;
        private bool willDrop;
        private float distanceToPoint;
        private float distanceLeft;
        private static AudioClip droneClip;

        /// <summary>
        /// Sends an aircraft over a point. It arrives overhead after leadSeconds, then flies on out of sight.
        /// With drop it releases a supply container that lands on the point.
        /// </summary>
        public static CargoPlane Flyover(CargoPlane prefab, Vector3 over, Vector3 along, float altitude, bool drop, float leadSeconds)
        {
            if (prefab == null) return null;
            along.y = 0f;
            if (along.sqrMagnitude < 0.01f) along = Vector3.forward;
            along.Normalize();
            float lead = prefab.speed * Mathf.Max(0.5f, leadSeconds);
            Vector3 overhead = new Vector3(over.x, over.y + altitude, over.z);
            CargoPlane plane = Instantiate(prefab, overhead - along * lead, Quaternion.LookRotation(along));
            plane.heading = along;
            plane.dropPoint = over;
            plane.willDrop = drop && prefab.containerPrefab != null;
            plane.distanceToPoint = lead;
            plane.distanceLeft = lead + 420f;
            return plane;
        }

        private void Start()
        {
            AudioSource engines = gameObject.AddComponent<AudioSource>();
            engines.clip = EngineClip();
            engines.loop = true;
            engines.spatialBlend = 1f;
            engines.rolloffMode = AudioRolloffMode.Linear;
            engines.minDistance = 40f;
            engines.maxDistance = 420f;
            engines.dopplerLevel = 1.5f;
            engines.volume = 0.9f;
            engines.Play();
        }

        /// <summary>A deep, rough drone of big propellers.</summary>
        private static AudioClip EngineClip()
        {
            if (droneClip != null) return droneClip;
            const int rate = 22050;
            int length = rate;
            float[] samples = new float[length];
            System.Random random = new System.Random(3);
            float low = 0f;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                low = Mathf.Lerp(low, (float)random.NextDouble() * 2f - 1f, 0.05f);
                float beat = 0.75f + 0.25f * Mathf.Sin(t * Mathf.PI * 2f * 13f);
                samples[i] = (Mathf.Sin(t * Mathf.PI * 2f * 82f) * 0.5f + Mathf.Sin(t * Mathf.PI * 2f * 123f) * 0.25f + low * 0.9f) * beat * 0.7f;
            }
            droneClip = AudioClip.Create("CargoEngines", length, 1, rate, false);
            droneClip.SetData(samples, 0);
            return droneClip;
        }

        private void Update()
        {
            float step = speed * Time.deltaTime;
            transform.position += heading * step;
            foreach (Transform rotor in rotors)
                if (rotor != null) rotor.Rotate(0f, 1500f * Time.deltaTime, 0f, Space.World);

            distanceToPoint -= step;
            distanceLeft -= step;
            if (willDrop && distanceToPoint <= 0f)
            {
                willDrop = false;
                SupplyDrop container = Instantiate(containerPrefab, transform.position + Vector3.down * 5f, Quaternion.LookRotation(heading));
                container.landing = dropPoint;
                container.drift = heading * (speed * 0.12f);
            }
            if (distanceLeft <= 0f) Destroy(gameObject);
        }
    }
}
