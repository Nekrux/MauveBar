using System;
using System.Collections.Generic;
using System.Linq;

namespace MauveBar;

internal static class GapLayout
{
    internal readonly record struct Span(int Left, int Right)
    {
        public int Width => Right - Left;
    }

    // Work in physical screen pixels. Occupied intervals can overlap or be nested.
    public static Span? Find(int left, int right, IEnumerable<Span> occupied,
        int desired, int minimum, int padding, bool fromRight)
    {
        if (right <= left || desired < minimum || minimum <= 0) return null;
        var gaps = new List<Span>();
        int cursor = left;
        foreach (var span in occupied.Where(s => s.Right > s.Left)
            .Select(s => new Span(Math.Max(left, s.Left - padding), Math.Min(right, s.Right + padding)))
            .Where(s => s.Right > s.Left).OrderBy(s => s.Left))
        {
            if (span.Left > cursor) gaps.Add(new(cursor, span.Left));
            cursor = Math.Max(cursor, span.Right);
        }
        if (right > cursor) gaps.Add(new(cursor, right));
        // Prefer a full-size widget, near the requested side; shrink only if necessary.
        var candidates = gaps.Where(g => g.Width >= minimum)
            .OrderByDescending(g => g.Width >= desired)
            .ThenBy(g => fromRight ? -g.Right : g.Left);
        foreach (var gap in candidates)
        {
            int width = Math.Min(desired, gap.Width);
            return fromRight ? new Span(gap.Right - width, gap.Right) : new Span(gap.Left, gap.Left + width);
        }
        return null;
    }
}
