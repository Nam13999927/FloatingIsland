namespace FloatingIsland.Core.UI;

public enum SegmentNavigationKey
{
    Previous,
    Next,
    First,
    Last
}

public static class SegmentedNavigationMath
{
    public static int ResolveNextIndex(int currentIndex, int count, SegmentNavigationKey key)
    {
        if (count <= 0)
            return -1;

        return key switch
        {
            SegmentNavigationKey.First => 0,
            SegmentNavigationKey.Last => count - 1,
            SegmentNavigationKey.Previous => currentIndex <= 0 ? 0 : Math.Min(count - 1, currentIndex - 1),
            SegmentNavigationKey.Next => currentIndex < 0 ? 0 : Math.Min(count - 1, currentIndex + 1),
            _ => Math.Clamp(currentIndex, 0, count - 1)
        };
    }
}
