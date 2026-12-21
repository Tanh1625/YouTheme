using GlassDesk.Core.Utils;
using Xunit;

namespace GlassDesk.Tests;

public class RingBufferTests
{
    [Fact]
    public void Push_OverwritesOldestWhenCapacityExceeded()
    {
        var rb = new RingBuffer<int>(3);
        rb.Push(10);
        rb.Push(20);
        rb.Push(30);
        rb.Push(40);

        Assert.Equal(3, rb.Count);
        Assert.Equal([20, 30, 40], rb.ToArray());
    }
}
