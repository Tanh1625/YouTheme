namespace GlassDesk.Core.Utils;

/// <summary>
/// Pure geometry solver that keeps widget rectangles non-overlapping within screen bounds
/// by pushing colliding movable widgets out of the way when another widget moves or resizes.
/// </summary>
public static class LayoutCollisionResolver
{
    public sealed class WidgetRect
    {
        public required string Id { get; init; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; init; }
        public double Height { get; init; }
        public bool CanBePushed { get; init; } = true;

        public double Right => Left + Width;
        public double Bottom => Top + Height;
    }

    /// <summary>
    /// Resolves overlaps among <paramref name="widgets"/> inside the supplied bounding rectangle,
    /// prioritizing <paramref name="activeId"/> so dragged/resized widgets push neighbors aside cleanly.
    /// </summary>
    public static void Resolve(
        IList<WidgetRect> widgets,
        string? activeId,
        double boundLeft,
        double boundTop,
        double boundRight,
        double boundBottom,
        double gap = 10.0)
    {
        if (widgets.Count <= 1)
        {
            return;
        }

        for (int i = 0; i < widgets.Count; i++)
        {
            ClampInside(widgets[i], boundLeft, boundTop, boundRight, boundBottom);
        }

        int activeIdx = string.IsNullOrEmpty(activeId)
            ? -1
            : IndexOf(widgets, activeId);

        var queue = new Queue<int>();
        var lockedInStep = new HashSet<int>();
        if (activeIdx >= 0)
        {
            queue.Enqueue(activeIdx);
            lockedInStep.Add(activeIdx);
        }
        else
        {
            for (int i = 0; i < widgets.Count; i++)
            {
                queue.Enqueue(i);
            }
        }

        int steps = 0;
        const int maxSteps = 64;

        while (steps < maxSteps)
        {
            while (queue.Count > 0 && steps < maxSteps)
            {
                int pusherIdx = queue.Dequeue();
                var pusher = widgets[pusherIdx];

                for (int j = 0; j < widgets.Count; j++)
                {
                    if (j == pusherIdx || !Overlaps(pusher, widgets[j], gap))
                    {
                        continue;
                    }

                    steps++;
                    var target = widgets[j];
                    bool canPushTarget = target.CanBePushed && !lockedInStep.Contains(j);

                    if (canPushTarget && TryPushOut(pusher, target, boundLeft, boundTop, boundRight, boundBottom, gap))
                    {
                        queue.Enqueue(j);
                    }
                    else if (pusher.CanBePushed && TryPushOut(target, pusher, boundLeft, boundTop, boundRight, boundBottom, gap))
                    {
                        queue.Enqueue(pusherIdx);
                        break;
                    }
                    else if (target.CanBePushed && TryPushOut(pusher, target, boundLeft, boundTop, boundRight, boundBottom, gap))
                    {
                        queue.Enqueue(j);
                    }
                }
            }

            // Verify any remaining colliding pair across the whole board.
            bool foundRemaining = false;
            for (int i = 0; i < widgets.Count && !foundRemaining; i++)
            {
                for (int j = i + 1; j < widgets.Count; j++)
                {
                    if (Overlaps(widgets[i], widgets[j], gap))
                    {
                        queue.Enqueue(i == activeIdx ? i : (widgets[i].CanBePushed ? j : i));
                        lockedInStep.Clear();
                        if (activeIdx >= 0)
                        {
                            lockedInStep.Add(activeIdx);
                        }
                        foundRemaining = true;
                        break;
                    }
                }
            }

            if (!foundRemaining)
            {
                break;
            }
        }
    }

    public static bool Overlaps(WidgetRect a, WidgetRect b, double gap = 0.0)
    {
        return a.Left < b.Right + gap &&
               a.Right + gap > b.Left &&
               a.Top < b.Bottom + gap &&
               a.Bottom + gap > b.Top;
    }

    private static bool TryPushOut(
        WidgetRect obstacle,
        WidgetRect mover,
        double boundLeft,
        double boundTop,
        double boundRight,
        double boundBottom,
        double gap)
    {
        double maxLeft = Math.Max(boundLeft, boundRight - mover.Width);
        double maxTop = Math.Max(boundTop, boundBottom - mover.Height);

        var candidates = new (double Left, double Top)[]
        {
            (obstacle.Right + gap, mover.Top),
            (obstacle.Left - gap - mover.Width, mover.Top),
            (mover.Left, obstacle.Bottom + gap),
            (mover.Left, obstacle.Top - gap - mover.Height)
        };

        double bestDist = double.MaxValue;
        (double Left, double Top)? best = null;

        foreach (var (candLeft, candTop) in candidates)
        {
            if (candLeft < boundLeft - 0.5 || candLeft > maxLeft + 0.5 ||
                candTop < boundTop - 0.5 || candTop > maxTop + 0.5)
            {
                continue;
            }

            double clampedLeft = Math.Clamp(candLeft, boundLeft, maxLeft);
            double clampedTop = Math.Clamp(candTop, boundTop, maxTop);
            double dx = clampedLeft - mover.Left;
            double dy = clampedTop - mover.Top;
            double dist = (dx * dx) + (dy * dy);

            if (dist < bestDist)
            {
                bestDist = dist;
                best = (clampedLeft, clampedTop);
            }
        }

        if (best is null)
        {
            return false;
        }

        mover.Left = best.Value.Left;
        mover.Top = best.Value.Top;
        return true;
    }

    private static void ClampInside(WidgetRect rect, double boundLeft, double boundTop, double boundRight, double boundBottom)
    {
        double maxLeft = Math.Max(boundLeft, boundRight - rect.Width);
        double maxTop = Math.Max(boundTop, boundBottom - rect.Height);
        rect.Left = Math.Clamp(rect.Left, boundLeft, maxLeft);
        rect.Top = Math.Clamp(rect.Top, boundTop, maxTop);
    }

    private static int IndexOf(IList<WidgetRect> list, string id)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }
}
