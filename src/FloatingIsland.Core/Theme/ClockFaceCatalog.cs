namespace FloatingIsland.Core.Theme;

public static class ClockFaceCatalog
{
    public const string InterPackFontUri =
        "pack://application:,,,/FloatingIsland;component/Assets/Fonts/Inter/#Inter";

    private static string BuildPackFontUri(string folder, string familyName) =>
        $"pack://application:,,,/FloatingIsland;component/Assets/Fonts/{folder}/#{familyName}";

    public static IReadOnlyList<ClockFaceStyleSpec> Styles { get; } = new ClockFaceStyleSpec[]
    {
        new(
            Style: ClockFaceStyle.Default,
            DisplayName: "Default",
            NarratorNameVi: "Kiểu đồng hồ Default — hiện đại, cân đối",
            FontFolder: "Inter",
            PackFontUri: BuildPackFontUri("Inter", "Inter"),
            UsesVectorRails: false,
            UsesInterDateFallback: false,
            HasNativeTabularDigits: true,
            Pill36FontSize: 17.0,
            UltraThin24FontSize: 12.5,
            StaticWeights: new[] { 300, 400, 500, 600, 700 },
            DefaultWeightStep: 4,
            UltraThin24MinWeightStep: 2,
            LicenseName: "SIL OFL 1.1"),
        new(
            Style: ClockFaceStyle.Rounded,
            DisplayName: "Rounded",
            NarratorNameVi: "Kiểu đồng hồ Rounded — bo tròn mềm mại",
            FontFolder: "Nunito",
            PackFontUri: BuildPackFontUri("Nunito", "Nunito"),
            UsesVectorRails: false,
            UsesInterDateFallback: false,
            HasNativeTabularDigits: false,
            Pill36FontSize: 18.0,
            UltraThin24FontSize: 13.0,
            StaticWeights: new[] { 400, 600, 700, 800, 900 },
            DefaultWeightStep: 3,
            UltraThin24MinWeightStep: 2,
            LicenseName: "SIL OFL 1.1"),
        new(
            Style: ClockFaceStyle.Stencil,
            DisplayName: "Stencil",
            NarratorNameVi: "Kiểu đồng hồ Stencil — nét cắt kiến trúc",
            FontFolder: "BigShouldersStencil",
            PackFontUri: BuildPackFontUri("BigShouldersStencil", "Big Shoulders Stencil"),
            UsesVectorRails: false,
            UsesInterDateFallback: true,
            HasNativeTabularDigits: false,
            Pill36FontSize: 20.0,
            UltraThin24FontSize: 15.0,
            StaticWeights: new[] { 400, 500, 600, 700, 800 },
            DefaultWeightStep: 3,
            UltraThin24MinWeightStep: 2,
            LicenseName: "SIL OFL 1.1"),
        new(
            Style: ClockFaceStyle.Serif,
            DisplayName: "Serif",
            NarratorNameVi: "Kiểu đồng hồ Serif — cổ điển có chân",
            FontFolder: "SourceSerif4",
            PackFontUri: BuildPackFontUri("SourceSerif4", "Source Serif 4 18pt 18pt"),
            UsesVectorRails: false,
            UsesInterDateFallback: false,
            HasNativeTabularDigits: true,
            Pill36FontSize: 19.0,
            UltraThin24FontSize: 13.5,
            StaticWeights: new[] { 400, 500, 600, 700, 800 },
            DefaultWeightStep: 3,
            UltraThin24MinWeightStep: 2,
            LicenseName: "SIL OFL 1.1"),
        new(
            Style: ClockFaceStyle.Slab,
            DisplayName: "Slab",
            NarratorNameVi: "Kiểu đồng hồ Slab — nét chân vuông vững chắc",
            FontFolder: "RobotoSlab",
            PackFontUri: BuildPackFontUri("RobotoSlab", "Roboto Slab"),
            UsesVectorRails: false,
            UsesInterDateFallback: false,
            HasNativeTabularDigits: false,
            Pill36FontSize: 17.0,
            UltraThin24FontSize: 12.5,
            StaticWeights: new[] { 400, 500, 600, 700, 800 },
            DefaultWeightStep: 3,
            UltraThin24MinWeightStep: 2,
            LicenseName: "Apache 2.0"),
        new(
            Style: ClockFaceStyle.Rails,
            DisplayName: "Rails",
            NarratorNameVi: "Kiểu đồng hồ Rails — đường ray song song",
            FontFolder: null,
            PackFontUri: null,
            UsesVectorRails: true,
            UsesInterDateFallback: true,
            HasNativeTabularDigits: true,
            Pill36FontSize: 18.5,
            UltraThin24FontSize: 13.5,
            StaticWeights: new[] { 400 },
            DefaultWeightStep: 1,
            UltraThin24MinWeightStep: 1,
            LicenseName: "GPL-3.0 (Vector gốc)"),
        new(
            Style: ClockFaceStyle.Mono,
            DisplayName: "Mono",
            NarratorNameVi: "Kiểu đồng hồ Mono — chữ số đồng rộng kỹ thuật",
            FontFolder: "JetBrainsMono",
            PackFontUri: BuildPackFontUri("JetBrainsMono", "JetBrains Mono"),
            UsesVectorRails: false,
            UsesInterDateFallback: false,
            HasNativeTabularDigits: true,
            Pill36FontSize: 16.5,
            UltraThin24FontSize: 12.0,
            StaticWeights: new[] { 300, 400, 500, 600, 700 },
            DefaultWeightStep: 4,
            UltraThin24MinWeightStep: 2,
            LicenseName: "SIL OFL 1.1"),
        new(
            Style: ClockFaceStyle.Condensed,
            DisplayName: "Condensed",
            NarratorNameVi: "Kiểu đồng hồ Condensed — cao gọn thanh thoát",
            FontFolder: "BarlowCondensed",
            PackFontUri: BuildPackFontUri("BarlowCondensed", "Barlow"),
            UsesVectorRails: false,
            UsesInterDateFallback: false,
            HasNativeTabularDigits: false,
            Pill36FontSize: 20.0,
            UltraThin24FontSize: 14.5,
            StaticWeights: new[] { 400, 500, 600, 700, 800 },
            DefaultWeightStep: 3,
            UltraThin24MinWeightStep: 2,
            LicenseName: "SIL OFL 1.1"),
    };

    public static IReadOnlyList<ClockFacePresetColor> PresetColors { get; } = new ClockFacePresetColor[]
    {
        new("Trắng", "#FFFFFF"),
        new("Xanh băng", "#7DD3FC"),
        new("Xanh trời", "#93C5FD"),
        new("Oải hương", "#D8B4FE"),
        new("Lan tím", "#F0ABFC"),
        new("Hồng đào", "#FDA4AF"),
        new("Hổ phách", "#FCD34D"),
        new("Bạc hà", "#6EE7B7"),
    };

    public static ClockFaceStyleSpec Get(ClockFaceStyle style)
    {
        for (int i = 0; i < Styles.Count; i++)
        {
            if (Styles[i].Style == style)
                return Styles[i];
        }

        return Styles[0];
    }
}
