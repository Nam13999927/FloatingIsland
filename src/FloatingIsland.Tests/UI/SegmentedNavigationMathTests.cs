using FloatingIsland.Core.UI;

namespace FloatingIsland.Tests.UI;

public sealed class SegmentedNavigationMathTests
{
    [Theory]
    [InlineData(0, 3, SegmentNavigationKey.Next, 1)]
    [InlineData(1, 3, SegmentNavigationKey.Next, 2)]
    [InlineData(2, 3, SegmentNavigationKey.Next, 2)]
    [InlineData(2, 3, SegmentNavigationKey.Previous, 1)]
    [InlineData(1, 3, SegmentNavigationKey.Previous, 0)]
    [InlineData(0, 3, SegmentNavigationKey.Previous, 0)]
    [InlineData(1, 3, SegmentNavigationKey.First, 0)]
    [InlineData(0, 3, SegmentNavigationKey.Last, 2)]
    [InlineData(-1, 3, SegmentNavigationKey.Next, 0)]
    [InlineData(-1, 3, SegmentNavigationKey.Previous, 0)]
    [InlineData(0, 1, SegmentNavigationKey.Next, 0)]
    [InlineData(0, 1, SegmentNavigationKey.Previous, 0)]
    [InlineData(0, 1, SegmentNavigationKey.First, 0)]
    [InlineData(0, 1, SegmentNavigationKey.Last, 0)]
    [InlineData(0, 0, SegmentNavigationKey.Next, -1)]
    [InlineData(0, 0, SegmentNavigationKey.First, -1)]
    public void ResolveNextIndex_HandlesExpectedKeyboardNavigation(
        int currentIndex,
        int count,
        SegmentNavigationKey key,
        int expected)
    {
        Assert.Equal(expected, SegmentedNavigationMath.ResolveNextIndex(currentIndex, count, key));
    }
}
