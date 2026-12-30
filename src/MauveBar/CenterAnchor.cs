using System;
using System.Collections.Generic;
using System.Linq;

namespace MauveBar;

internal static class CenterAnchor
{
    // Join the central run of taskbar controls. Ignore groups far from the center;
    // notification area and Widgets are not candidates.
    public static int? FindLeft(int left, int right, int height, IEnumerable<GapLayout.Span> items)
    {
        if (right <= left || height <= 0) return null;
        int midpoint = left + (right - left) / 2;
        int join = Math.Max(8, height);
        var groups = new List<GapLayout.Span>();
        foreach (var item in items.Where(i => i.Width > 0 && i.Width <= 6 * height)
            .Select(i => new GapLayout.Span(Math.Max(i.Left, left), Math.Min(i.Right, right)))
            .Where(i => i.Width > 0).OrderBy(i => i.Left))
        {
            if (groups.Count == 0 || item.Left > groups[^1].Right + join) groups.Add(item);
            else groups[^1] = new(groups[^1].Left, Math.Max(groups[^1].Right, item.Right));
        }
        foreach (var group in groups)
        {
            if (group.Left > midpoint || group.Right < midpoint || group.Left < left + height
                || group.Right > right - height) continue;
            return group.Left;
        }
        return null;
    }

    public static int Position(int left, int right, int centralLeft, int width, int pad)
        => Math.Clamp(centralLeft - width - pad, left + pad, Math.Max(left + pad, right - width - pad));
}
