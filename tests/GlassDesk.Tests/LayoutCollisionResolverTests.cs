using GlassDesk.Core.Utils;
using Xunit;

namespace GlassDesk.Tests;

public class LayoutCollisionResolverTests
{
    [Fact]
    public void Resolve_PushesCollidingCardWithoutOverlap()
    {
        var clock = new LayoutCollisionResolver.WidgetRect { Id = "Clock", Left = 750, Top = 56, Width = 420, Height = 130 };
        var media = new LayoutCollisionResolver.WidgetRect { Id = "MediaCard", Left = 805, Top = 140, Width = 310, Height = 116 };
        var dock = new LayoutCollisionResolver.WidgetRect { Id = "FloatingDock", Left = 560, Top = 1010, Width = 780, Height = 52, CanBePushed = false };

        LayoutCollisionResolver.Resolve(
            [clock, media, dock],
            activeId: "MediaCard",
            boundLeft: 0,
            boundTop: 0,
            boundRight: 1920,
            boundBottom: 1080,
            gap: 10);

        Assert.False(LayoutCollisionResolver.Overlaps(clock, media, 9.5));
        Assert.InRange(clock.Left, 0, 1920 - clock.Width);
        Assert.InRange(clock.Top, 0, 1080 - clock.Height);
        Assert.Equal(1010, dock.Top);
    }

    [Fact]
    public void Resolve_CascadesPushWhenThreeCardsCollide()
    {
        var a = new LayoutCollisionResolver.WidgetRect { Id = "A", Left = 100, Top = 100, Width = 300, Height = 150 };
        var b = new LayoutCollisionResolver.WidgetRect { Id = "B", Left = 120, Top = 200, Width = 300, Height = 150 };
        var c = new LayoutCollisionResolver.WidgetRect { Id = "C", Left = 120, Top = 320, Width = 300, Height = 150 };

        LayoutCollisionResolver.Resolve(
            [a, b, c],
            activeId: "A",
            boundLeft: 0,
            boundTop: 0,
            boundRight: 1920,
            boundBottom: 1080,
            gap: 10);

        Assert.False(LayoutCollisionResolver.Overlaps(a, b, 9.5));
        Assert.False(LayoutCollisionResolver.Overlaps(b, c, 9.5));
        Assert.False(LayoutCollisionResolver.Overlaps(a, c, 9.5));
    }
}
