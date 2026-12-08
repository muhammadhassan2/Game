using UnityEngine;

namespace Shooter
{
    /// <summary>Expanding fireball that fades its light and removes itself.</summary>
    public class ExplosionVisual : MonoBehaviour
    {
        public float maxSize = 7f;
        public float duration = 0.28f;

        private float age;
        private Light flash;

        private void Start()
        {
            flash = GetComponent<Light>();
            transform.localScale = Vector3.one * 0.3f;
        }

        private void Update()
        {
            age += Time.deltaTime;
            float t = Mathf.Clamp01(age / duration);
            transform.localScale = Vector3.one * Mathf.Lerp(0.3f, maxSize, Mathf.Sqrt(t));
            if (flash != null) flash.intensity = Mathf.Lerp(12f, 0f, t);
            if (t >= 1f) Destroy(gameObject);
        }
    }
}
