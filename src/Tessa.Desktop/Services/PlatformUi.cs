using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Services;

// The app is written for macOS (menu bar, ⌘ shortcuts, Finder). On Windows and Linux the
// same menu is shown inside the window, ⌘ becomes Ctrl, and Finder becomes the platform's
// file manager. Views call Adapt after InitializeComponent.
public static partial class PlatformUi
{
    // Tests set this to render the Windows/Linux layout on a Mac.
    internal static bool? OverrideIsMac { get; set; }

    public static bool IsMac => OverrideIsMac ?? OperatingSystem.IsMacOS();

    public static string FileManager =>
        IsMac ? "Finder" : OperatingSystem.IsWindows() ? "Explorer" : L.T("the file manager");

    // ⌘R → Ctrl+R, ⇧⌘E → Ctrl+Shift+E, ⌥⌘I → Ctrl+Alt+I; ⌃⌘S → Ctrl+Alt+S (Ctrl+Shift+S is
    // Save As); ⌃⌘F (full screen) → F11.
    public static KeyGesture Gesture(KeyGesture mac)
    {
        if (IsMac || !mac.KeyModifiers.HasFlag(KeyModifiers.Meta)) return mac;
        var mods = mac.KeyModifiers & ~KeyModifiers.Meta;
        if (mods.HasFlag(KeyModifiers.Control))
            return mac.Key == Key.F ? new KeyGesture(Key.F11) : new KeyGesture(mac.Key, KeyModifiers.Control | KeyModifiers.Alt);
        return new KeyGesture(mac.Key, mods | KeyModifiers.Control);
    }

    // The same mapping for shortcuts written in text ("Stop the run (⌘.)").
    public static string Text(string mac) => IsMac ? mac : Shortcut().Replace(mac, m =>
    {
        var glyphs = m.Groups[1].Value;
        var key = m.Groups[2].Value;
        bool ctrl = glyphs.Contains('⌃'), cmd = glyphs.Contains('⌘');
        if (ctrl && cmd) return key == "F" ? "F11" : "Ctrl+Alt+" + key;
        var parts = new List<string>();
        if (cmd || ctrl) parts.Add("Ctrl");
        if (glyphs.Contains('⌥')) parts.Add("Alt");
        if (glyphs.Contains('⇧')) parts.Add("Shift");
        parts.Add(key);
        return string.Join("+", parts);
    }).Replace("Finder", FileManager, StringComparison.Ordinal);

    [GeneratedRegex(@"([⌃⌥⇧⌘]+)([^\s)]+)")]
    private static partial Regex Shortcut();

    // Tooltips, button labels and accessible names of a view's controls.
    // Windows (and KDE) put a dialog's action before Cancel; macOS and GNOME after it.
    public static bool ActionFirst => !IsMac && (OverrideIsMac is not null || OperatingSystem.IsWindows()
        || (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?.Contains("KDE", StringComparison.OrdinalIgnoreCase) ?? false));

    public static void Adapt(Control root)
    {
        if (IsMac) return;
        foreach (var control in root.GetSelfAndLogicalDescendants().OfType<Control>())
        {
            // A row of Cancel then the action (class dialogButtons), written in macOS order.
            if (ActionFirst && control is StackPanel { Orientation: Orientation.Horizontal } buttons
                && buttons.Classes.Contains("dialogButtons") && buttons.Children.Count == 2)
            {
                var cancel = buttons.Children[0];
                buttons.Children.RemoveAt(0);
                buttons.Children.Add(cancel);
            }
            if (ToolTip.GetTip(control) is string tip) ToolTip.SetTip(control, Text(tip));
            if (control is ContentControl { Content: string content } cc && content.Contains("Finder", StringComparison.Ordinal))
                cc.Content = Text(content);
            if (AutomationProperties.GetName(control) is { Length: > 0 } name) AutomationProperties.SetName(control, Text(name));
        }
    }

    // Menu gestures and headers.
    public static void Adapt(NativeMenu menu)
    {
        if (IsMac) return;
        foreach (var item in menu.Items.OfType<NativeMenuItem>())
        {
            if (item.Gesture is { } gesture) item.Gesture = Gesture(gesture);
            if (item.Header is { } header) item.Header = Text(header);
            if (item.Menu is { } sub) Adapt(sub);
        }
    }
}
