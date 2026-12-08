using System.Collections.Generic;
using UnityEngine;

namespace Shooter
{
    /// <summary>One wall, floor or ramp placed by a player. It can be shot or blown apart.</summary>
    public class BuildPiece : MonoBehaviour
    {
        public static readonly List<BuildPiece> All = new List<BuildPiece>();

        public ulong Id;
        public int Type;
        /// <summary>Height the vertical building grid of this structure starts from.</summary>
        public float GridOrigin;
        public float MaxHealth = 150f;
        public float Health = 150f;
        public Transform visual;
        public Renderer[] renderers;

        private float bornAt;
        private float shakeUntil;
        private MaterialPropertyBlock block;
        private Color[] baseTints;

        private void OnEnable() { All.Add(this); bornAt = Time.time; }
        private void OnDisable() { All.Remove(this); }

        public static BuildPiece Find(ulong id)
        {
            foreach (BuildPiece piece in All)
                if (piece != null && piece.Id == id) return piece;
            return null;
        }

        public void SetTints(Color[] tints)
        {
            baseTints = tints;
            ApplyTint();
        }

        private void ApplyTint()
        {
            if (renderers == null || baseTints == null) return;
            if (block == null) block = new MaterialPropertyBlock();
            // Damaged pieces darken.
            float wear = Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(Health / MaxHealth));
            for (int i = 0; i < renderers.Length; i++)
            {
                Color tint = baseTints[i] * wear;
                tint.a = 1f;
                block.SetColor("_BaseColor", tint);
                renderers[i].SetPropertyBlock(block);
            }
        }

        private void Update()
        {
            if (visual == null) return;
            // Pieces rise out of the ground when placed, and shudder when hit.
            float grow = Mathf.Clamp01((Time.time - bornAt) / 0.18f);
            visual.localScale = new Vector3(1f, Mathf.SmoothStep(0.05f, 1f, grow), 1f);
            visual.localPosition = Time.time < shakeUntil ? Random.insideUnitSphere * 0.02f : Vector3.zero;
        }

        /// <summary>Applies damage on this machine. Use BuildController.Damage so every player sees it.</summary>
        public void ApplyDamage(float amount, Vector3 point)
        {
            if (Health <= 0f) return;
            Health -= amount;
            shakeUntil = Time.time + 0.12f;
            ApplyTint();
            if (Health > 0f) return;

            // Break apart into a few planks.
            Effects.PlayAt(Effects.RealImpact, transform.position + Vector3.up, 1f, 0.55f);
            Material material = renderers != null && renderers.Length > 0 ? renderers[0].sharedMaterial : null;
            Bounds bounds = new Bounds(transform.position + Vector3.up, Vector3.one);
            Collider body = GetComponentInChildren<Collider>();
            if (body != null) bounds = body.bounds;
            for (int i = 0; i < 6; i++)
            {
                GameObject plank = GameObject.CreatePrimitive(PrimitiveType.Cube);
                plank.name = "Plank";
                plank.layer = 2;
                plank.transform.position = new Vector3(
                    Random.Range(bounds.min.x, bounds.max.x), Random.Range(bounds.min.y, bounds.max.y), Random.Range(bounds.min.z, bounds.max.z));
                plank.transform.rotation = Random.rotation;
                plank.transform.localScale = new Vector3(Random.Range(0.5f, 1.1f), 0.05f, 0.16f);
                if (material != null) plank.GetComponent<Renderer>().sharedMaterial = material;
                Rigidbody rigidbody = plank.AddComponent<Rigidbody>();
                rigidbody.AddForce((plank.transform.position - point).normalized * 2.5f + Vector3.up * 1.5f, ForceMode.VelocityChange);
                rigidbody.AddTorque(Random.insideUnitSphere * 5f, ForceMode.VelocityChange);
                Destroy(plank, 2.5f);
            }
            Destroy(gameObject);
        }
    }
}
