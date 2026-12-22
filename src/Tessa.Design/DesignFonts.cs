using Avalonia;
using Avalonia.Media;

namespace Tessa.Design;

public static class DesignFonts
{
    // Inter, bundled with the app, on every platform. The macOS system font as Skia draws it
    // keeps its display spacing at text sizes, so small letters run together ("rn" reads as
    // "m"); Inter is drawn for screens at 11–13 px, has the Czech carons (Skia's default,
    // Helvetica, drops them), tabular figures (the .num class) and looks the same on Linux and
    // Windows. Glyphs Inter lacks (⌘, ⌥) come from the system fonts.
    public static AppBuilder WithDesignFonts(this AppBuilder builder) =>
        builder.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });
}
