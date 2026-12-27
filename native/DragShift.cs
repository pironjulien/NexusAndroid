namespace NexusAndroid;

/// <summary>Where a drop target went when lifting an item moved the screen: the same words, read before and after, give one
/// scale and one shift for the whole page.</summary>
internal static class DragShift
{
    /// <summary>The new place of (endX, endY), or the same point when nothing says clearly that the page moved.</summary>
    internal static (int X, int Y) Follow(List<OcrLine> before, List<OcrLine> after, int startX, int startY, int endX, int endY, int width, int height)
    {
        var pairs = Pairs(before, after).Where(p => !Near(p, startX, startY, width)).ToList();
        // Bars and docks stay where they are: the page around the target decides, so the farthest from the common move leave one by one.
        while (pairs.Count >= 3)
        {
            if (Fit(pairs) is not var (scale, shiftX, shiftY) || scale is < 0.5 or > 1.5)
                return (endX, endY);
            var worst = pairs.MaxBy(p => Miss(p, scale, shiftX, shiftY))!;
            if (Miss(worst, scale, shiftX, shiftY) <= width / 60.0)
            {
                var (x, y) = ((int)Math.Round(scale * endX + shiftX), (int)Math.Round(scale * endY + shiftY));
                // The target must lie among the words that moved together. An icon stands above its label, never below the last
                // one, where a dock stays still; at the sides, a column whose labels were not read still counts.
                var (above, aside) = (Math.Max(width, height) / 16, Math.Min(width, height) / 3);
                var inside = endX >= pairs.Min(p => p.X) - aside && endX <= pairs.Max(p => p.X) + aside && endY >= pairs.Min(p => p.Y) - above && endY <= pairs.Max(p => p.Y);
                return inside && x >= 0 && x < width && y >= 0 && y < height ? (x, y) : (endX, endY);
            }
            pairs.Remove(worst);
        }
        return (endX, endY);
    }
    private sealed record Pair(double X, double Y, double NewX, double NewY);
    private static List<Pair> Pairs(List<OcrLine> before, List<OcrLine> after)
    {
        static Dictionary<string, OcrLine> Once(List<OcrLine> lines) => lines.Where(l => l.Text.Trim().Length > 1).GroupBy(l => l.Text.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single(), StringComparer.OrdinalIgnoreCase);
        var now = Once(after);
        return Once(before).Where(b => now.ContainsKey(b.Key)).Select(b => (Was: b.Value, Is: now[b.Key]))
            .Select(p => new Pair((p.Was.Left + p.Was.Right) / 2.0, (p.Was.Top + p.Was.Bottom) / 2.0, (p.Is.Left + p.Is.Right) / 2.0, (p.Is.Top + p.Is.Bottom) / 2.0)).ToList();
    }
    /// <summary>The label of the lifted item moves with the finger.</summary>
    private static bool Near(Pair p, int x, int y, int width) => Math.Abs(p.X - x) < width / 10.0 && Math.Abs(p.Y - y) < width / 6.0;
    private static double Miss(Pair p, double scale, double shiftX, double shiftY) => Math.Max(Math.Abs(scale * p.X + shiftX - p.NewX), Math.Abs(scale * p.Y + shiftY - p.NewY));
    /// <summary>Least squares for one scale and two shifts.</summary>
    private static (double Scale, double ShiftX, double ShiftY)? Fit(List<Pair> pairs)
    {
        var (mx, my, nx, ny) = (pairs.Average(p => p.X), pairs.Average(p => p.Y), pairs.Average(p => p.NewX), pairs.Average(p => p.NewY));
        var spread = pairs.Sum(p => (p.X - mx) * (p.X - mx) + (p.Y - my) * (p.Y - my));
        if (spread < 1)
            return null;
        var scale = pairs.Sum(p => (p.X - mx) * (p.NewX - nx) + (p.Y - my) * (p.NewY - ny)) / spread;
        return (scale, nx - scale * mx, ny - scale * my);
    }
}
