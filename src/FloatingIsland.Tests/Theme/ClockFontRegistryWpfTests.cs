using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Theme;
using Xunit.Abstractions;

namespace FloatingIsland.Tests.Theme;

public sealed class ClockFontRegistryWpfTests
{
    private readonly ITestOutputHelper _output;

    public ClockFontRegistryWpfTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void RootFontsDirectory_HasNoLooseTtfFiles()
    {
        string fontsRoot = GetAssetsFontsRoot();
        Assert.True(Directory.Exists(fontsRoot), $"Fonts directory not found: {fontsRoot}");

        string[] looseTtfs = Directory.GetFiles(fontsRoot, "*.ttf", SearchOption.TopDirectoryOnly);
        Assert.Empty(looseTtfs);
    }

    [Fact]
    public void AllSevenFontFolders_ContainLicenseFile()
    {
        string fontsRoot = GetAssetsFontsRoot();
        var fontSpecs = ClockFaceCatalog.Styles.Where(s => s.FontFolder is not null).ToList();
        Assert.Equal(7, fontSpecs.Count);

        foreach (var spec in fontSpecs)
        {
            string folder = Path.Combine(fontsRoot, spec.FontFolder!);
            Assert.True(Directory.Exists(folder), $"Missing font folder: {folder}");

            string expectedLicense = spec.LicenseName.Contains("Apache", StringComparison.OrdinalIgnoreCase)
                ? "LICENSE-APACHE.txt"
                : "OFL.txt";
            string licensePath = Path.Combine(folder, expectedLicense);
            Assert.True(File.Exists(licensePath), $"Missing license file: {licensePath}");
            Assert.True(new FileInfo(licensePath).Length > 100, $"License file is unexpectedly empty: {licensePath}");

            string[] ttfs = Directory.GetFiles(folder, "*.ttf", SearchOption.TopDirectoryOnly);
            Assert.Equal(spec.StaticWeights.Length, ttfs.Length);
        }
    }

    [Fact]
    public void Registry_LazyLoadsOnlyRequestedFamily()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();
            ClockFontRegistry.ResetCacheForTests();
            Assert.Equal(0, ClockFontRegistry.LoadedFamilyCount);

            var defaultFamily = ClockFontRegistry.GetFontFamily(ClockFaceStyle.Default);
            Assert.NotNull(defaultFamily);
            Assert.Equal(1, ClockFontRegistry.LoadedFamilyCount);

            var railsFamily = ClockFontRegistry.GetFontFamily(ClockFaceStyle.Rails);
            Assert.Same(defaultFamily, railsFamily);
            Assert.Equal(1, ClockFontRegistry.LoadedFamilyCount);

            var railsDateFamily = ClockFontRegistry.GetDateFontFamily(ClockFaceStyle.Rails);
            Assert.Same(defaultFamily, railsDateFamily);
            Assert.Equal(1, ClockFontRegistry.LoadedFamilyCount);

            var stencilDateFamily = ClockFontRegistry.GetDateFontFamily(ClockFaceStyle.Stencil);
            Assert.Same(defaultFamily, stencilDateFamily);
            Assert.Equal(1, ClockFontRegistry.LoadedFamilyCount);

            var serifFamily = ClockFontRegistry.GetFontFamily(ClockFaceStyle.Serif);
            Assert.NotNull(serifFamily);
            Assert.NotSame(defaultFamily, serifFamily);
            Assert.Equal(2, ClockFontRegistry.LoadedFamilyCount);

            var serifDateFamily = ClockFontRegistry.GetDateFontFamily(ClockFaceStyle.Serif);
            Assert.Same(serifFamily, serifDateFamily);
            Assert.Equal(2, ClockFontRegistry.LoadedFamilyCount);
        });
    }

    [Fact]
    public void AllSevenFamilies_ResolveFiveDistinctStaticWeights()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();
            ClockFontRegistry.ResetCacheForTests();

            var fontSpecs = ClockFaceCatalog.Styles.Where(s => !s.UsesVectorRails).ToList();
            Assert.Equal(7, fontSpecs.Count);

            foreach (var spec in fontSpecs)
            {
                FontFamily family = ClockFontRegistry.GetFontFamily(spec.Style);
                FontStretch stretch = ClockFontRegistry.GetFontStretch(spec.Style);
                var signatures = new HashSet<string>(StringComparer.Ordinal);
                var resolvedWeights = new HashSet<int>();

                foreach (int weightValue in spec.StaticWeights)
                {
                    var fontWeight = FontWeight.FromOpenTypeWeight(weightValue);
                    var typeface = new Typeface(family, FontStyles.Normal, fontWeight, stretch);

                    if (!typeface.TryGetGlyphTypeface(out GlyphTypeface? glyphTypeface) || glyphTypeface is null)
                    {
                        var folderBase = new Uri($"pack://application:,,,/FloatingIsland;component/Assets/Fonts/{spec.FontFolder}/");
                        string discovered = string.Join("; ",
                            Fonts.GetFontFamilies(folderBase, "./").Select(f =>
                                $"[{string.Join(",", f.FamilyNames.Values)}] tfs={string.Join(",", f.GetTypefaces().Where(t => t.Style == FontStyles.Normal).Select(t => $"{t.Weight.ToOpenTypeWeight()}/{t.Stretch}"))}"));
                        Assert.Fail($"Failed to resolve GlyphTypeface for {spec.DisplayName} weight {weightValue} ({spec.PackFontUri}). Discovered: {discovered}");
                        return;
                    }

                    string fontUri = glyphTypeface.FontUri.ToString();
                    Assert.Contains(
                        $"/Assets/Fonts/{spec.FontFolder}/",
                        fontUri,
                        StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("Segoe", fontUri, StringComparison.OrdinalIgnoreCase);

                    if (glyphTypeface.Weight.ToOpenTypeWeight() != weightValue)
                    {
                        var folderBase = new Uri($"pack://application:,,,/FloatingIsland;component/Assets/Fonts/{spec.FontFolder}/");
                        string discovered = string.Join("; ",
                            Fonts.GetFontFamilies(folderBase, "./").Select(f =>
                                $"[{string.Join(",", f.FamilyNames.Values)}] tfs={string.Join(",", f.GetTypefaces().Where(t => t.Style == FontStyles.Normal).Select(t => $"{t.Weight.ToOpenTypeWeight()}/{t.Stretch}"))}"));
                        Assert.Fail($"{spec.DisplayName} w={weightValue} stretch={stretch} resolved to actual={glyphTypeface.Weight.ToOpenTypeWeight()} ({Path.GetFileName(fontUri)}). Discovered: {discovered}");
                        return;
                    }
                    resolvedWeights.Add(glyphTypeface.Weight.ToOpenTypeWeight());

                    var formatted = new FormattedText(
                        "1280",
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        typeface,
                        48.0,
                        Brushes.White,
                        1.0);
                    Geometry geometry = formatted.BuildGeometry(new Point(0, 0));
                    Rect bounds = geometry.Bounds;
                    double inkArea = geometry.GetArea();

                    Assert.True(inkArea > 1.0, $"Zero ink area for {spec.DisplayName} weight {weightValue}.");
                    string sig = $"{glyphTypeface.Weight.ToOpenTypeWeight()}|{bounds.Width:F2}x{bounds.Height:F2}|{inkArea:F2}";
                    signatures.Add(sig);
                    _output.WriteLine($"{spec.DisplayName,-10} w={weightValue} -> actual={glyphTypeface.Weight.ToOpenTypeWeight()} uri={Path.GetFileName(fontUri)} bounds={bounds.Width:F2}x{bounds.Height:F2} area={inkArea:F2}");
                }

                Assert.Equal(5, resolvedWeights.Count);
                Assert.Equal(5, signatures.Count);
            }
        });
    }

    private static string GetAssetsFontsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "src", "FloatingIsland.App", "Assets", "Fonts");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate src/FloatingIsland.App/Assets/Fonts from test base directory.");
    }

    private static void EnsureWpfApplicationPackUriSupport()
    {
        if (Application.Current is null)
        {
            // Registers the pack://application:,,, URI scheme in headless test runs.
            _ = new Application();
        }
    }

    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }
}
