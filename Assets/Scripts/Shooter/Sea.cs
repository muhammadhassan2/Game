using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Moves the ripples on the sea: two layers of the water texture drift in different directions,
    /// so the surface never looks like one picture sliding along.
    /// </summary>
    public class Sea : MonoBehaviour
    {
        public Vector2 drift = new Vector2(0.021f, 0.013f);
        public Vector2 detailDrift = new Vector2(-0.009f, 0.012f);

        private Material material;

        private void Start()
        {
            Renderer target = GetComponent<Renderer>();
            if (target != null) material = target.material; // A private copy, so the saved material is not changed.
        }

        private void Update()
        {
            if (material == null) return;
            float time = Time.time;
            material.SetTextureOffset("_BaseMap", new Vector2(Mathf.Repeat(time * drift.x, 1f), Mathf.Repeat(time * drift.y, 1f)));
            material.SetTextureOffset("_DetailAlbedoMap", new Vector2(Mathf.Repeat(time * detailDrift.x, 1f), Mathf.Repeat(time * detailDrift.y, 1f)));
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
