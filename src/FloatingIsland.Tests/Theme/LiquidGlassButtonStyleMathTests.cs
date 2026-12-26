using System.Text.Json;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class LiquidGlassButtonStyleMathTests
{
    [Fact]
    public void AppSettings_LiquidGlassButtonsEnabled_DefaultsFalse_AndSurvivesResetToDefaults()
    {
        var settings = new AppSettings();
        Assert.False(settings.LiquidGlassButtonsEnabled);

        settings.LiquidGlassButtonsEnabled = true;
        settings.LiquidGlassStyle = LiquidGlassStyle.Smoky;
        settings.LiquidGlassRefraction = 0.25;

        LiquidGlassSettingsClamp.ResetToDefaults(settings);

        Assert.True(settings.LiquidGlassButtonsEnabled);
        Assert.Equal(LiquidGlassStyle.Crystal, settings.LiquidGlassStyle);

        var json = JsonSerializer.Serialize(settings);
        var roundTrip = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(roundTrip);
        Assert.True(roundTrip.LiquidGlassButtonsEnabled);
    }

    [Fact]
    public void ResolveScope_DisablesUnderHighContrast_AndTracksThemeAndReduceTransparency()
    {
        var obsidian = LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.Obsidian, false, false);
        Assert.True(obsidian.IsEnabled);
        Assert.False(obsidian.IsLiquidGlassTheme);
        Assert.False(obsidian.ReduceTransparency);

        var liquid = LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.LiquidGlass, false, false);
        Assert.True(liquid.IsEnabled);
        Assert.True(liquid.IsLiquidGlassTheme);
        Assert.False(liquid.ReduceTransparency);

        var highContrast = LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.LiquidGlass, true, false);
        Assert.False(highContrast.IsEnabled);

        var disabled = LiquidGlassButtonStyleMath.ResolveScope(false, IslandTheme.LiquidGlass, false, false);
        Assert.False(disabled.IsEnabled);

        var reduceTrans = LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.Obsidian, false, true);
        Assert.True(reduceTrans.IsEnabled);
        Assert.False(reduceTrans.IsLiquidGlassTheme);
        Assert.True(reduceTrans.ReduceTransparency);
    }

    [Fact]
    public void ResolveSurface_DisabledOrNone_NeverRendersGlass()
    {
        var disabled = new GlassButtonScopeState(false, true, false);
        var enabled = new GlassButtonScopeState(true, true, false);

        Assert.False(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Primary, disabled, true, true, true).ShouldRenderGlass);
        Assert.False(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Secondary, disabled, false, false, false).ShouldRenderGlass);
        Assert.False(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.None, enabled, true, true, true).ShouldRenderGlass);
    }

    [Fact]
    public void ResolveSurface_SubtleTabSegment_CleanAtRest_BloomsOnHoverOrActive()
    {
        var scope = new GlassButtonScopeState(true, true, false);

        Assert.False(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Subtle, scope, false, false, false).ShouldRenderGlass);
        Assert.False(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Tab, scope, false, false, false).ShouldRenderGlass);
        Assert.False(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Segment, scope, false, false, false).ShouldRenderGlass);

        Assert.True(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Subtle, scope, true, false, false).ShouldRenderGlass);
        Assert.True(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Subtle, scope, false, true, false).ShouldRenderGlass);
        Assert.True(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Tab, scope, false, false, true).ShouldRenderGlass);
        Assert.True(LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Segment, scope, false, false, true).ShouldRenderGlass);
    }

    [Fact]
    public void ResolveSurface_Tinted_PreservesBaseFill_AndAddsGlassChrome()
    {
        var scope = new GlassButtonScopeState(true, false, false);
        var spec = LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Tinted, scope, false, false, false);
        Assert.True(spec.ShouldRenderGlass);
        Assert.True(spec.PreserveBaseFill);
    }

    [Fact]
    public void HasSemanticBaseFill_IdentifiesSemanticOverrides_AndIgnoresNeutrals()
    {
        // Semantic fills should be preserved
        Assert.True(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0xFF, 0x4F, 0x7C, 0xFF))); // AccentPrimary
        Assert.True(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0xFF, 0xF5, 0x9E, 0x0B))); // AccentAmber
        Assert.True(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF))); // PrimaryActionBg
        Assert.True(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x26, 0x4F, 0x7C, 0xFF))); // WorkingBg
        Assert.True(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x33, 0xF5, 0x9E, 0x0B))); // Paused amber
        Assert.True(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x2E, 0xFF, 0x9F, 0x0A))); // Deferred amber

        // Translucent neutral white overlays and near-transparent tints must NOT false-positive as semantic.
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x1F, 0xFF, 0xFF, 0xFF))); // #1FFFFFFF
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x26, 0xFF, 0xFF, 0xFF))); // #26FFFFFF
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x01, 0xFF, 0x00, 0x00))); // alpha too low

        // Neutral theme surfaces / transparent should NOT be treated as semantic
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(null));
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x00, 0xFF, 0xFF, 0xFF)));
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0xFF, 0x22, 0x22, 0x2B))); // CardHoverBg Obsidian
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0xFF, 0x38, 0x38, 0x44))); // NavActiveBg Obsidian
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x94, 0x1E, 0x26, 0x36))); // CardSelectedBg LiquidGlass
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(new ArgbColor(0x75, 0x12, 0x16, 0x22))); // UtilityCircleBg LiquidGlass
        var adaptive = ThemePaletteBuilder.Build(IslandTheme.AdaptiveTint, new ArgbColor(0xFF, 0xFF, 0x30, 0x30));
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(adaptive.CardBg));
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(adaptive.CardHoverBg));
        Assert.False(LiquidGlassButtonStyleMath.HasSemanticBaseFill(adaptive.NavActiveBg));
    }

    [Fact]
    public void ResolveSurface_SemanticBackgroundOnSecondarySubtleCircle_PreservesBaseFill()
    {
        var scope = new GlassButtonScopeState(true, true, false);
        var accent = new ArgbColor(0xFF, 0x4F, 0x7C, 0xFF);
        var amber = new ArgbColor(0x33, 0xF5, 0x9E, 0x0B);
        var white = new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF);

        var secAccent = LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Secondary, scope, false, false, false, accent);
        Assert.True(secAccent.ShouldRenderGlass);
        Assert.True(secAccent.PreserveBaseFill);

        var secWhite = LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Secondary, scope, false, false, false, white);
        Assert.True(secWhite.ShouldRenderGlass);
        Assert.True(secWhite.PreserveBaseFill);

        var subtleAmber = LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Subtle, scope, false, false, false, amber);
        Assert.True(subtleAmber.ShouldRenderGlass);
        Assert.True(subtleAmber.PreserveBaseFill);

        var circleAccent = LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Circle, scope, false, false, false, accent);
        Assert.True(circleAccent.ShouldRenderGlass);
        Assert.True(circleAccent.PreserveBaseFill);

        var neutral = new ArgbColor(0xFF, 0x22, 0x22, 0x2B);
        var secNeutral = LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Secondary, scope, false, false, false, neutral);
        Assert.True(secNeutral.ShouldRenderGlass);
        Assert.False(secNeutral.PreserveBaseFill);
    }

    [Fact]
    public void ResolveSurface_ReduceTransparency_ProducesOpaqueFills()
    {
        var scope = new GlassButtonScopeState(true, true, true);
        var variants = new[]
        {
            GlassSurfaceVariant.Primary,
            GlassSurfaceVariant.Secondary,
            GlassSurfaceVariant.Circle,
            GlassSurfaceVariant.Card,
            GlassSurfaceVariant.Tab,
            GlassSurfaceVariant.Segment
        };

        foreach (var v in variants)
        {
            var spec = LiquidGlassButtonStyleMath.ResolveSurface(v, scope, isHovered: false, isPressed: false, isActiveSurface: true);
            Assert.True(spec.ShouldRenderGlass);
            Assert.Equal(255, spec.FillTop.A);
            Assert.Equal(255, spec.FillBottom.A);
        }
    }

    [Fact]
    public void ResolveSurface_LiquidGlassTheme_IsMoreTranslucentThanOpaqueTheme()
    {
        var liquid = LiquidGlassButtonStyleMath.ResolveSurface(
            GlassSurfaceVariant.Secondary,
            new GlassButtonScopeState(true, true, false),
            isHovered: false, isPressed: false, isActiveSurface: false);
        var obsidian = LiquidGlassButtonStyleMath.ResolveSurface(
            GlassSurfaceVariant.Secondary,
            new GlassButtonScopeState(true, false, false),
            isHovered: false, isPressed: false, isActiveSurface: false);

        Assert.True(liquid.FillTop.A < obsidian.FillTop.A);
    }

    [Fact]
    public void ResolveSurface_ContrastMeetsWcagAA()
    {
        var darkBackdrop = new ArgbColor(0xFF, 0x0C, 0x0C, 0x0F);
        var liquidScrimBackdrop = new ArgbColor(0xFF, 0x5C, 0x5E, 0x64);
        var darkFg = new ArgbColor(0xFF, 0x0C, 0x0E, 0x14);
        var whiteFg = new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF);

        var scopes = new[]
        {
            new GlassButtonScopeState(true, false, false),
            new GlassButtonScopeState(true, true, false),
            new GlassButtonScopeState(true, false, true),
            new GlassButtonScopeState(true, true, true)
        };

        var darkVariants = new[]
        {
            GlassSurfaceVariant.Secondary,
            GlassSurfaceVariant.Subtle,
            GlassSurfaceVariant.Circle,
            GlassSurfaceVariant.Card,
            GlassSurfaceVariant.Tab,
            GlassSurfaceVariant.Segment
        };

        var states = new[]
        {
            (Hovered: false, Pressed: false, Active: false),
            (Hovered: false, Pressed: false, Active: true),
            (Hovered: true, Pressed: false, Active: false),
            (Hovered: true, Pressed: false, Active: true),
            (Hovered: true, Pressed: true, Active: false),
            (Hovered: true, Pressed: true, Active: true)
        };

        foreach (var scope in scopes)
        {
            foreach (var st in states)
            {
                var primary = LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant.Primary, scope, st.Hovered, st.Pressed, st.Active);
                var pTop = CompositeOver(primary.FillTop, darkBackdrop);
                var pBottom = CompositeOver(primary.FillBottom, darkBackdrop);
                Assert.True(ContrastRatio(darkFg, pTop) >= 7.0, $"Primary top contrast failed for {scope} {st}");
                Assert.True(ContrastRatio(darkFg, pBottom) >= 7.0, $"Primary bottom contrast failed for {scope} {st}");
            }

            foreach (var v in darkVariants)
            {
                foreach (var st in states)
                {
                    var spec = LiquidGlassButtonStyleMath.ResolveSurface(v, scope, st.Hovered, st.Pressed, st.Active);
                    if (!spec.ShouldRenderGlass)
                        continue;

                    var backdrop = scope.IsLiquidGlassTheme && !scope.ReduceTransparency ? liquidScrimBackdrop : darkBackdrop;
                    var compositedTop = CompositeOver(spec.FillTop, backdrop);
                    compositedTop = CompositeOver(spec.SheenTop, compositedTop);
                    if (st.Hovered || st.Pressed)
                    {
                        byte glowA = (byte)Math.Clamp(Math.Round(spec.PointerGlowOpacity * 255.0), 0, 255);
                        var glow = new ArgbColor(glowA, spec.PointerGlowColor.R, spec.PointerGlowColor.G, spec.PointerGlowColor.B);
                        compositedTop = CompositeOver(glow, compositedTop);
                    }
                    var compositedBottom = CompositeOver(spec.FillBottom, backdrop);

                    Assert.True(ContrastRatio(whiteFg, compositedTop) >= 4.5, $"{v} peak top contrast failed ({ContrastRatio(whiteFg, compositedTop):F2}:1) for {scope} {st}");
                    Assert.True(ContrastRatio(whiteFg, compositedBottom) >= 4.5, $"{v} bottom contrast failed ({ContrastRatio(whiteFg, compositedBottom):F2}:1) for {scope} {st}");
                }
            }
        }
    }

    [Fact]
    public void ComputeTargetScale_MatchesSpec_AndRespectsReduceMotion()
    {
        Assert.Equal(1.0, LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant.Secondary, true, false, false));
        Assert.Equal(1.0, LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant.Primary, false, true, false));
        Assert.Equal(1.0, LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant.Card, true, true, false));

        var pillVariants = new[]
        {
            GlassSurfaceVariant.Secondary,
            GlassSurfaceVariant.Primary,
            GlassSurfaceVariant.Circle,
            GlassSurfaceVariant.Tab,
            GlassSurfaceVariant.Segment,
            GlassSurfaceVariant.Subtle,
            GlassSurfaceVariant.Tinted
        };
        foreach (var v in pillVariants)
        {
            Assert.Equal(1.0, LiquidGlassButtonStyleMath.ComputeTargetScale(v, false, false, true), 4);
            Assert.Equal(1.025, LiquidGlassButtonStyleMath.ComputeTargetScale(v, true, false, true), 4);
            Assert.Equal(0.955, LiquidGlassButtonStyleMath.ComputeTargetScale(v, true, true, true), 4);
        }

        Assert.Equal(1.0, LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant.Card, false, false, true), 4);
        Assert.Equal(1.012, LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant.Card, true, false, true), 4);
        Assert.Equal(0.980, LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant.Card, true, true, true), 4);

        Assert.Equal(1.0, LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant.None, true, true, true), 4);
    }

    [Fact]
    public void NormalizePointer_ClampsAndHandlesInvalidInputs()
    {
        var center = LiquidGlassButtonStyleMath.NormalizePointer(50, 16, 100, 32);
        Assert.Equal(0.5, center.U, 4);
        Assert.Equal(0.5, center.V, 4);

        var clamped = LiquidGlassButtonStyleMath.NormalizePointer(-10, 999, 100, 32);
        Assert.Equal(0.0, clamped.U, 4);
        Assert.Equal(1.0, clamped.V, 4);

        var zeroWidth = LiquidGlassButtonStyleMath.NormalizePointer(10, 10, 0, 32);
        Assert.Equal(0.5, zeroWidth.U, 4);
        Assert.Equal(0.5, zeroWidth.V, 4);

        var nan = LiquidGlassButtonStyleMath.NormalizePointer(double.NaN, 10, 100, 32);
        Assert.Equal(0.5, nan.U, 4);
        Assert.Equal(0.5, nan.V, 4);

        var inf = LiquidGlassButtonStyleMath.NormalizePointer(double.PositiveInfinity, double.NegativeInfinity, 100, 32);
        Assert.Equal(0.5, inf.U, 4);
        Assert.Equal(0.5, inf.V, 4);
    }

    private static ArgbColor CompositeOver(ArgbColor fg, ArgbColor bg)
    {
        double a = fg.A / 255.0;
        byte r = (byte)Math.Clamp(Math.Round(fg.R * a + bg.R * (1.0 - a)), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(fg.G * a + bg.G * (1.0 - a)), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round(fg.B * a + bg.B * (1.0 - a)), 0, 255);
        return new ArgbColor(255, r, g, b);
    }

    private static double RelativeLuminance(ArgbColor c)
    {
        static double Linearize(byte ch)
        {
            double s = ch / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }

    private static double ContrastRatio(ArgbColor a, ArgbColor b)
    {
        double la = RelativeLuminance(a);
        double lb = RelativeLuminance(b);
        double hi = Math.Max(la, lb);
        double lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }
}
