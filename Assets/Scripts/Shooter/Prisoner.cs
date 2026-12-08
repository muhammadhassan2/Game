using UnityEngine;
using UnityEngine.AI;

namespace Shooter
{
    /// <summary>
    /// A captive the player can rescue. Crouches under guard until freed,
    /// then follows the player across the map.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Prisoner : MonoBehaviour
    {
        public Animator animator;
        public SoldierRig rig;
        public float followDistance = 2.6f;
        public float runSpeed = 4.4f;

        public bool IsFree { get; private set; }

        private NavMeshAgent agent;
        private string currentAnimation = "";
        private float nextPathTime;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.speed = runSpeed;
            agent.stoppingDistance = followDistance;
        }

        public void Free()
        {
            IsFree = true;
        }

        private void Update()
        {
            GameManager game = GameManager.Instance;
            PlayerController player = PlayerController.Instance;
            bool halted = game == null || game.IsHalted || player == null || !agent.isOnNavMesh;

            if (!IsFree)
            {
                if (agent.isOnNavMesh) agent.isStopped = true;
                Play("Crouch");
                if (rig != null) rig.SetMoveSpeed(0f, false);
                return;
            }

            if (halted)
            {
                if (agent.isOnNavMesh) agent.isStopped = true;
                Play("Idle");
                if (rig != null) rig.SetMoveSpeed(0f, false);
                return;
            }

            agent.isStopped = false;
            if (Time.time >= nextPathTime)
            {
                nextPathTime = Time.time + 0.3f;
                agent.SetDestination(player.transform.position);
            }

            // Sprint to catch up when left behind.
            float distance = Vector3.Distance(transform.position, player.transform.position);
            agent.speed = distance > 9f ? runSpeed * 1.35f : runSpeed;

            float speed = agent.velocity.magnitude;
            bool running = speed > 0.5f;
            Play(running ? "Run" : "Idle");
            if (rig != null) rig.SetMoveSpeed(speed, running);
        }

        private void Play(string state)
        {
            if (animator == null || currentAnimation == state) return;
            currentAnimation = state;
            animator.CrossFadeInFixedTime(state, 0.2f);
        }
    }
}
