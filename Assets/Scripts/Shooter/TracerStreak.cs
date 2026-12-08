using UnityEngine;

namespace Shooter
{
    /// <summary>Animates a tracer round: a short streak travelling from the muzzle to the impact point.</summary>
    public class TracerStreak : MonoBehaviour
    {
        private const float Speed = 260f;
        private const float Length = 9f;

        private LineRenderer line;
        private Vector3 from;
        private Vector3 direction;
        private float distance;
        private float travelled;

        public void Launch(LineRenderer renderer, Vector3 start, Vector3 end)
        {
            line = renderer;
            from = start;
            distance = Vector3.Distance(start, end);
            direction = distance > 0.001f ? (end - start) / distance : Vector3.forward;
            // Start part-way along so close shots still show a streak.
            travelled = Mathf.Min(distance, Length * 0.5f);
            Apply();
        }

        private void Update()
        {
            travelled += Speed * Time.deltaTime;
            if (travelled - Length >= distance)
            {
                Destroy(gameObject);
                return;
            }
            Apply();
        }

        private void Apply()
        {
            if (line == null) return;
            float head = Mathf.Min(travelled, distance);
            float tail = Mathf.Clamp(travelled - Length, 0f, distance);
            line.SetPosition(0, from + direction * tail);
            line.SetPosition(1, from + direction * head);
        }
    }
}
