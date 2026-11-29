namespace DicomFlow.Controls;

/// <summary>A colour theme of the Dicom Flow user interface (chosen per Windows user in the header's theme menu).</summary>
public sealed record FlowTheme
{
    public required string Name { get; init; }
    public required bool IsDark { get; init; }
    public required Color Chrome { get; init; }
    public required Color ChromeDark { get; init; }
    public required Color HeaderText { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentSoft { get; init; }
    public required Color OnAccent { get; init; }
    public required Color AccentHover { get; init; }
    public required Color Window { get; init; }
    public required Color WindowText { get; init; }
    public required Color SubtleText { get; init; }
    public required Color Surface { get; init; }
    public required Color InputBack { get; init; }
    public required Color ButtonBack { get; init; }
    public required Color ButtonHover { get; init; }
    public required Color Border { get; init; }
    public required Color Selection { get; init; }
    public required Color Rail { get; init; }
    public required Color RailHover { get; init; }
    public required Color RailText { get; init; }
    public required Color RailAccent { get; init; }

    // Status colours: shared light / dark sets unless a theme overrides them
    public Color Good { get; init; }
    public Color Bad { get; init; }
    public Color Changed { get; init; }
    public Color Info { get; init; }
    public Color ModifiedBack { get; init; }
    public Color SentBack { get; init; }
    public Color FailedBack { get; init; }

    private static Color C(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    private static FlowTheme Light(FlowTheme t) => t with
    {
        Good = t.Good.IsEmpty ? C(0x15803D) : t.Good, Bad = t.Bad.IsEmpty ? C(0xC0392B) : t.Bad,
        Changed = t.Changed.IsEmpty ? C(0xB45309) : t.Changed, Info = t.Info.IsEmpty ? C(0x1D4ED8) : t.Info,
        ModifiedBack = C(0xFEF3C7), SentBack = C(0xDCFCE7), FailedBack = C(0xFEE2E2)
    };

    private static FlowTheme DarkSet(FlowTheme t) => t with
    {
        Good = t.Good.IsEmpty ? C(0x4ADE80) : t.Good, Bad = t.Bad.IsEmpty ? C(0xF87171) : t.Bad,
        Changed = t.Changed.IsEmpty ? C(0xFBBF24) : t.Changed, Info = t.Info.IsEmpty ? C(0x60A5FA) : t.Info,
        ModifiedBack = t.ModifiedBack.IsEmpty ? C(0x4D390F) : t.ModifiedBack,
        SentBack = t.SentBack.IsEmpty ? C(0x14462D) : t.SentBack,
        FailedBack = t.FailedBack.IsEmpty ? C(0x5A1E1E) : t.FailedBack
    };

    public static readonly FlowTheme FlowLight = Light(new FlowTheme
    {
        Name = "Flow Light", IsDark = false,
        Chrome = C(0xEEF1F5), ChromeDark = C(0xD6DCE4), HeaderText = C(0x102A43),
        Accent = C(0x0F8B8D), AccentSoft = C(0xD6F0EE), OnAccent = Color.White, AccentHover = C(0x0C7678),
        Window = Color.White, WindowText = C(0x1F2933), SubtleText = C(0x66788A), Surface = C(0xF7F9FB),
        InputBack = Color.White, ButtonBack = Color.White, ButtonHover = C(0xE6EBF0), Border = C(0xC5CED8), Selection = C(0x0F8B8D),
        Rail = C(0x0B2540), RailHover = C(0x163658), RailText = C(0xA9BCCF), RailAccent = C(0x2EC4B6)
    });

    public static readonly FlowTheme FlowDark = DarkSet(new FlowTheme
    {
        Name = "Flow Dark", IsDark = true,
        Chrome = C(0x16191E), ChromeDark = C(0x2A3039), HeaderText = C(0xE6EBF1),
        Accent = C(0x2EC4B6), AccentSoft = C(0x134A48), OnAccent = C(0x061E1E), AccentHover = C(0x46D6C8),
        Window = C(0x1C2026), WindowText = C(0xE3E8EE), SubtleText = C(0x8D9AA8), Surface = C(0x20252C),
        InputBack = C(0x262C34), ButtonBack = C(0x2A3039), ButtonHover = C(0x343B45), Border = C(0x3A424D), Selection = C(0x136F6A),
        Rail = C(0x0D1014), RailHover = C(0x1E232A), RailText = C(0x8D9AA8), RailAccent = C(0x2EC4B6)
    });

    public static readonly FlowTheme Ocean = Light(new FlowTheme
    {
        Name = "Ocean", IsDark = false,
        Chrome = C(0xEDF2FA), ChromeDark = C(0xD3DDEC), HeaderText = C(0x0B2A5B),
        Accent = C(0x2563EB), AccentSoft = C(0xDBE7FE), OnAccent = Color.White, AccentHover = C(0x1D4FD0),
        Window = Color.White, WindowText = C(0x1E293B), SubtleText = C(0x64748B), Surface = C(0xF6F8FC),
        InputBack = Color.White, ButtonBack = Color.White, ButtonHover = C(0xE3EAF6), Border = C(0xC3CFE2), Selection = C(0x2563EB),
        Rail = C(0x0F2A5F), RailHover = C(0x1C3D7A), RailText = C(0xA8BCE0), RailAccent = C(0x60A5FA)
    });

    public static readonly FlowTheme Forest = Light(new FlowTheme
    {
        Name = "Forest", IsDark = false,
        Chrome = C(0xEEF3EF), ChromeDark = C(0xD4DFD6), HeaderText = C(0x12321F),
        Accent = C(0x15803D), AccentSoft = C(0xDCF2E3), OnAccent = Color.White, AccentHover = C(0x116B33),
        Window = Color.White, WindowText = C(0x1C2A21), SubtleText = C(0x5F7466), Surface = C(0xF6F9F7),
        InputBack = Color.White, ButtonBack = Color.White, ButtonHover = C(0xE3ECE5), Border = C(0xBFD0C3), Selection = C(0x15803D),
        Rail = C(0x13301F), RailHover = C(0x1F4630), RailText = C(0xA9C6B2), RailAccent = C(0x4ADE80),
        Good = C(0x0E7490)
    });

    public static readonly FlowTheme Sunset = Light(new FlowTheme
    {
        Name = "Sunset", IsDark = false,
        Chrome = C(0xF7F1EC), ChromeDark = C(0xE8DCD2), HeaderText = C(0x4A1D1F),
        Accent = C(0xC2410C), AccentSoft = C(0xFDE5D8), OnAccent = Color.White, AccentHover = C(0xA9380A),
        Window = Color.White, WindowText = C(0x2B1D1A), SubtleText = C(0x806A62), Surface = C(0xFBF7F4),
        InputBack = Color.White, ButtonBack = Color.White, ButtonHover = C(0xF1E6DE), Border = C(0xD9C6B9), Selection = C(0xC2410C),
        Rail = C(0x3B1418), RailHover = C(0x55222A), RailText = C(0xD9B3AD), RailAccent = C(0xFB923C),
        Changed = C(0x7C3AED)
    });

    public static readonly FlowTheme Graphite = DarkSet(new FlowTheme
    {
        Name = "Graphite", IsDark = true,
        Chrome = C(0x1A1A1A), ChromeDark = C(0x333333), HeaderText = C(0xEDEDED),
        Accent = C(0xF59E0B), AccentSoft = C(0x4A3510), OnAccent = C(0x1A1205), AccentHover = C(0xFBB43C),
        Window = C(0x222222), WindowText = C(0xE8E8E8), SubtleText = C(0x9A9A9A), Surface = C(0x262626),
        InputBack = C(0x2D2D2D), ButtonBack = C(0x303030), ButtonHover = C(0x3A3A3A), Border = C(0x474747), Selection = C(0x8A5A06),
        Rail = C(0x0F0F0F), RailHover = C(0x262626), RailText = C(0x9A9A9A), RailAccent = C(0xF59E0B),
        Changed = C(0xF472B6)
    });

    public static readonly FlowTheme Midnight = DarkSet(new FlowTheme
    {
        Name = "Midnight", IsDark = true,
        Chrome = C(0x15131F), ChromeDark = C(0x2C2840), HeaderText = C(0xECE9FA),
        Accent = C(0xA78BFA), AccentSoft = C(0x362A63), OnAccent = C(0x160F2E), AccentHover = C(0xBBA5FC),
        Window = C(0x1C1929), WindowText = C(0xE6E3F3), SubtleText = C(0x9590AE), Surface = C(0x211D31),
        InputBack = C(0x27223A), ButtonBack = C(0x2C2840), ButtonHover = C(0x363150), Border = C(0x433C60), Selection = C(0x5B47A8),
        Rail = C(0x0E0C17), RailHover = C(0x221E36), RailText = C(0x9590AE), RailAccent = C(0xA78BFA)
    });

    public static readonly FlowTheme HighContrast = DarkSet(new FlowTheme
    {
        Name = "High Contrast", IsDark = true,
        Chrome = C(0x050505), ChromeDark = C(0xBFBFBF), HeaderText = Color.White,
        Accent = C(0xFFD400), AccentSoft = C(0x4D4000), OnAccent = Color.Black, AccentHover = C(0xFFE14D),
        Window = C(0x0B0B0B), WindowText = Color.White, SubtleText = C(0xD0D0D0), Surface = C(0x121212),
        InputBack = C(0x0B0B0B), ButtonBack = C(0x0B0B0B), ButtonHover = C(0x333333), Border = Color.White, Selection = C(0x806A00),
        Rail = C(0x050505), RailHover = C(0x333333), RailText = C(0xE0E0E0), RailAccent = C(0xFFD400),
        Good = C(0x3FFF7F), Bad = C(0xFF6B6B), Changed = C(0xFF9F1C), Info = C(0x66CCFF),
        ModifiedBack = C(0x4D3A00), SentBack = C(0x00401A), FailedBack = C(0x4D0000)
    });

    public static IReadOnlyList<FlowTheme> All { get; } = new[] { FlowLight, FlowDark, Ocean, Forest, Sunset, Graphite, Midnight, HighContrast };

    public static FlowTheme? Find(string? name) =>
        All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
}
