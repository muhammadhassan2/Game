using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Shooter
{
    /// <summary>Builds the navigation mesh for the map at startup so soldiers can path around cover.</summary>
    [DefaultExecutionOrder(-100)]
    public class NavMeshBaker : MonoBehaviour
    {
        public Transform mapRoot;
        public Vector3 boundsSize = new Vector3(120f, 20f, 120f);
        public Vector3 boundsCentre = Vector3.zero;
        /// <summary>Coarser detail for very large maps, so the build stays quick. Zero uses the default.</summary>
        public float voxelSize;

        private NavMeshDataInstance instance;

        private void Awake()
        {
            Bake(mapRoot);
        }

        /// <summary>Builds the navigation mesh from one map's colliders, replacing the previous one.</summary>
        public void Bake(Transform root)
        {
            if (root == null) return;
            mapRoot = root;
            if (instance.valid) instance.Remove();

            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(mapRoot, ~0, NavMeshCollectGeometry.PhysicsColliders, 0,
                new List<NavMeshBuildMarkup>(), sources);

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            if (voxelSize > 0f)
            {
                settings.overrideVoxelSize = true;
                settings.voxelSize = voxelSize;
            }
            Bounds bounds = new Bounds(boundsCentre, boundsSize);
            NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data != null) instance = NavMesh.AddNavMeshData(data);
            else Debug.LogWarning("[Shooter] Navigation mesh could not be built.");
        }

        private void OnDestroy()
        {
            if (instance.valid) instance.Remove();
        }
    }
}
