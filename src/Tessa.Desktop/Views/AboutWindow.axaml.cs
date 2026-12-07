using System.Reflection;
using Avalonia.Controls;
using Tessa.Desktop.Localization;

namespace Tessa.Desktop.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var version = typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+');
        VersionText.Text = plus > 0 ? L.F("Version {0} ({1})", version[..plus], version[(plus + 1)..][..Math.Min(7, version.Length - plus - 1)]) : L.F("Version {0}", version);
    }
}
