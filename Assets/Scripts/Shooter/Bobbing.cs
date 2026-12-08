using UnityEngine;

namespace Shooter
{
    /// <summary>Makes a floating object rise, fall and roll gently, as a ship does at anchor.</summary>
    public class Bobbing : MonoBehaviour
    {
        public float height = 0.25f;
        public float roll = 1.2f;
        public float pitch = 0.5f;
        public float period = 6f;

        private Vector3 basePosition;
        private Quaternion baseRotation;
        private float offset;

        private void Start()
        {
            basePosition = transform.localPosition;
            baseRotation = transform.localRotation;
            // Each ship moves out of step with the others.
            offset = (basePosition.x * 0.37f + basePosition.z * 0.61f) % 10f;
        }

        private void Update()
        {
            float t = (Time.time + offset) * Mathf.PI * 2f / Mathf.Max(0.5f, period);
            transform.localPosition = basePosition + Vector3.up * (Mathf.Sin(t) * height);
            transform.localRotation = baseRotation * Quaternion.Euler(Mathf.Sin(t * 0.7f + 1f) * pitch, 0f, Mathf.Sin(t * 0.5f) * roll);
        }
    }
}
