using System.Collections.Generic;
using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// The shape of the maze map. The scene builder uses it to place the walls and the mission
    /// uses it to place objectives, so both always agree. The layout is the same every time.
    /// </summary>
    public static class MazeLayout
    {
        public const int Size = 13;
        public const float Cell = 6.4f;
        /// <summary>The open room in the middle where the player starts (cells RoomMin..RoomMax on both axes).</summary>
        public const int RoomMin = 5, RoomMax = 7;
        private const int Seed = 41;

        /// <summary>Map position (x, z) of the middle of the maze. Slightly south so the jeep fits in the start room.</summary>
        public static readonly Vector2 Centre = new Vector2(0f, -1.2f);

        public static float Half => Size * Cell / 2f;

        /// <summary>Cells that hold the supply caches, and the cell with the way out.</summary>
        public static readonly Vector2Int[] CacheCells = { new Vector2Int(1, 11), new Vector2Int(11, 2), new Vector2Int(2, 1) };
        public static readonly Vector2Int ExitCell = new Vector2Int(12, 12);

        public static Vector2 CellCentre(int x, int y)
        {
            float middle = (Size - 1) / 2f;
            return new Vector2(Centre.x + (x - middle) * Cell, Centre.y + (y - middle) * Cell);
        }

        public static Vector2 CellCentre(Vector2Int cell)
        {
            return CellCentre(cell.x, cell.y);
        }

        /// <summary>
        /// Works out where the walls stand. south[x, y] is the wall on the south edge of cell (x, y)
        /// (y = Size is the north edge of the top row); west[x, y] is the wall on its west edge.
        /// </summary>
        public static void Generate(out bool[,] south, out bool[,] west)
        {
            south = new bool[Size, Size + 1];
            west = new bool[Size + 1, Size];
            for (int x = 0; x < Size; x++)
                for (int y = 0; y <= Size; y++) south[x, y] = true;
            for (int x = 0; x <= Size; x++)
                for (int y = 0; y < Size; y++) west[x, y] = true;

            // Carve passages so every cell can be reached.
            System.Random random = new System.Random(Seed);
            bool[,] visited = new bool[Size, Size];
            Stack<Vector2Int> stack = new Stack<Vector2Int>();
            Vector2Int start = new Vector2Int(Size / 2, Size / 2);
            visited[start.x, start.y] = true;
            stack.Push(start);
            Vector2Int[] steps = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
            List<Vector2Int> options = new List<Vector2Int>();
            while (stack.Count > 0)
            {
                Vector2Int cell = stack.Peek();
                options.Clear();
                foreach (Vector2Int step in steps)
                {
                    Vector2Int next = cell + step;
                    if (next.x < 0 || next.y < 0 || next.x >= Size || next.y >= Size || visited[next.x, next.y]) continue;
                    options.Add(next);
                }
                if (options.Count == 0) { stack.Pop(); continue; }
                Vector2Int chosen = options[random.Next(options.Count)];
                if (chosen.y > cell.y) south[cell.x, chosen.y] = false;
                else if (chosen.y < cell.y) south[cell.x, cell.y] = false;
                else if (chosen.x > cell.x) west[chosen.x, cell.y] = false;
                else west[cell.x, cell.y] = false;
                visited[chosen.x, chosen.y] = true;
                stack.Push(chosen);
            }

            // The start room: no walls between its cells.
            for (int x = RoomMin; x <= RoomMax; x++)
                for (int y = RoomMin; y <= RoomMax; y++)
                {
                    if (y > RoomMin) south[x, y] = false;
                    if (x > RoomMin) west[x, y] = false;
                }

            // Knock out some extra walls so there are loops and more than one route.
            for (int x = 0; x < Size; x++)
                for (int y = 1; y < Size; y++)
                    if (random.NextDouble() < 0.04) south[x, y] = false;
            for (int x = 1; x < Size; x++)
                for (int y = 0; y < Size; y++)
                    if (random.NextDouble() < 0.04) west[x, y] = false;
        }
    }
}
