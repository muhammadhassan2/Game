using UnityEngine;

namespace Shooter
{
    /// <summary>Where the sea is on the current map, if it has one. Set by the map manager when a map is chosen.</summary>
    public static class Water
    {
        public static bool Active;
        /// <summary>Height of the water surface.</summary>
        public static float Level;
        /// <summary>The sea lies east of this line; low ground west of it is dry.</summary>
        public static float MinX;

        /// <summary>How far under the surface a point is. Zero or less means it is dry.</summary>
        public static float Depth(Vector3 point)
        {
            if (!Active || point.x < MinX) return 0f;
            return Level - point.y;
        }
    }
}
