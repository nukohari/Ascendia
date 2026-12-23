using System.Text.Json;

namespace Ascendia.Smoke;

/// <summary>The 14-wide staggered map: neighbours, distance, a path, and a path as the client writes it.</summary>
internal static class Board
{
    // A cell on the diamond's own two axes, where a step is one on either of them.
    private static (int X, int Y) At(int cell)
    {
        int row = cell / 14, col = cell % 14;
        return (col + (row + 1) / 2, row / 2 - col);
    }

    public static int Distance(int a, int b)
    {
        var (ax, ay) = At(a);
        var (bx, by) = At(b);
        return Math.Abs(ax - bx) + Math.Abs(ay - by);
    }

    public static List<int> Path(int from, int to, ISet<int> floor)
    {
        var came = new Dictionary<int, int> { [from] = from };
        var queue = new Queue<int>([from]);
        while (queue.TryDequeue(out int cell) && cell != to)
        {
            foreach (int next in Enumerable.Range(Math.Max(0, cell - 15), 31))
                if (next < 560 && Distance(cell, next) == 1 && (next == to || floor.Contains(next)) && came.TryAdd(next, cell)) queue.Enqueue(next);
        }
        var path = new List<int>();
        if (!came.ContainsKey(to)) return path;
        for (int cell = to; ; cell = came[cell]) { path.Insert(0, cell); if (cell == from) return path; }
    }

    public static List<int> Corners(IReadOnlyList<int> path)
    {
        var keys = new List<int>();
        for (int i = 0; i < path.Count; i++)
        {
            int came = i == 0 ? Facing(path[0], path[1]) : Facing(path[i - 1], path[i]);
            int goes = i == path.Count - 1 ? came : Facing(path[i], path[i + 1]);
            if (i == 0 || i == path.Count - 1 || came != goes) keys.Add(path[i] | goes << 12);
        }
        return keys;
    }

    private static int Facing(int from, int to)
    {
        static int Across(int c) => c % 14 * 2 + (c / 14 & 1);
        return (Math.Sign(Across(to) - Across(from)), Math.Sign(to / 14 - from / 14)) switch
        {
            (1, 0) => 0, (1, 1) => 1, (0, 1) => 2, (-1, 1) => 3, (-1, 0) => 4, (-1, -1) => 5, (0, -1) => 6, _ => 7,
        };
    }

    public static HashSet<int> Floor(string root, string file, long map, string? key = null)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(System.IO.Path.Combine(root, "datos", file)));
        if (!json.RootElement.TryGetProperty(map.ToString(), out var cells)) return [];
        if (key != null) cells = cells.GetProperty(key);
        return cells.EnumerateArray().Select(c => c.GetInt32()).ToHashSet();
    }
}
