using UnityEngine;

namespace Shooter
{
    /// <summary>Plays a footstep each time this character has travelled one stride along the ground.</summary>
    public class Footsteps : MonoBehaviour
    {
        /// <summary>True for the local player: played without 3D positioning and only while on the ground.</summary>
        public bool local;
        public float stride = 1.9f;
        public float volume = 0.45f;

        private Vector3 lastPosition;
        private float travelled;
        private CharacterController controller;

        private void Start()
        {
            lastPosition = transform.position;
            controller = GetComponent<CharacterController>();
        }

        private void Update()
        {
            Vector3 delta = transform.position - lastPosition;
            lastPosition = transform.position;
            delta.y = 0f;
            float distance = delta.magnitude;

            // Ignore teleports and anything in the air.
            if (distance > 1.5f || (controller != null && !controller.isGrounded))
            {
                travelled = 0f;
                return;
            }
            if (distance < 0.0005f) return;

            travelled += distance;
            if (travelled < stride) return;
            travelled = 0f;
            Effects.Footstep(transform.position, local, volume);
        }
    }
}
