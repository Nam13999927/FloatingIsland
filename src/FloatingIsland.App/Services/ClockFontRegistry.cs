using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Services;

public static class ClockFontRegistry
{
    private const string InterKey = "Inter";

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, FontFamily> FamilyCache = new(StringComparer.Ordinal);

    internal static int LoadedFamilyCount
    {
        get
        {
            lock (CacheLock)
            {
                return FamilyCache.Count;
            }
        }
    }

    public static FontFamily GetFontFamily(ClockFaceStyle style)
    {
        ClockFaceStyleSpec spec = ClockFaceCatalog.Get(style);
        if (spec.UsesVectorRails || string.IsNullOrEmpty(spec.FontFolder) || string.IsNullOrEmpty(spec.PackFontUri))
        {
            return GetOrCreate(InterKey, ClockFaceCatalog.InterPackFontUri);
        }

        return GetOrCreate(spec.FontFolder, spec.PackFontUri);
    }

    public static FontFamily GetDateFontFamily(ClockFaceStyle style)
    {
        ClockFaceStyleSpec spec = ClockFaceCatalog.Get(style);
        if (spec.UsesInterDateFallback || spec.UsesVectorRails || string.IsNullOrEmpty(spec.FontFolder) || string.IsNullOrEmpty(spec.PackFontUri))
        {
            return GetOrCreate(InterKey, ClockFaceCatalog.InterPackFontUri);
        }

        return GetOrCreate(spec.FontFolder, spec.PackFontUri);
    }

    public static FontStretch GetFontStretch(ClockFaceStyle style) =>
        style == ClockFaceStyle.Condensed ? FontStretches.Condensed : FontStretches.Normal;

    internal static void ResetCacheForTests()
    {
        lock (CacheLock)
        {
            FamilyCache.Clear();
        }
    }

    private static FontFamily GetOrCreate(string cacheKey, string packFontUri)
    {
        lock (CacheLock)
        {
            if (FamilyCache.TryGetValue(cacheKey, out FontFamily? existing))
                return existing;

            // WPF's FontFamily(string) silently ignores pack:// URIs and falls back to system fonts;
            // the two-argument FontFamily(baseUri, "./#FamilyName") constructor is required to bind
            // embedded font resources in code-behind.
            int hashIndex = packFontUri.IndexOf('#');
            FontFamily family = hashIndex > 0
                ? new FontFamily(new Uri(packFontUri[..hashIndex]), $"./{packFontUri[hashIndex..]}")
                : new FontFamily(packFontUri);

            FamilyCache[cacheKey] = family;
            return family;
        }
    }
}
