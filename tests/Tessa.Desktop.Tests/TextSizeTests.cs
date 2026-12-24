using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Tessa.Design.Theme;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;
using Tessa.Desktop.Views;

namespace Tessa.Desktop.Tests;

// Settings ▸ General ▸ Text size scales the whole type ramp at once, up to 200 %.
[Collection("Headless")]
public sealed partial class TextSizeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-textsize-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // Every size comes from the ramp's resources, so the setting reaches it.
    [Fact]
    public void NoViewOrStyleSetsAFontSizeAsANumber()
    {
        var offenders = new[] { "Tessa.Desktop", "Tessa.Design" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(Headless.RepoRoot, "src", p), "*.axaml", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => LiteralFontSize().Matches(File.ReadAllText(f)).Select(m => $"{Path.GetFileName(f)}: {m.Value}"))
            .ToList();
        Assert.Empty(offenders);
    }

    // Icons grow with the text too (IconNSize); only the mark inside a run cell, whose square
    // keeps its size, is a number.
    [Fact]
    public void IconsTakeTheirSizeFromTheTextSize()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(Headless.RepoRoot, "src"), "*.axaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"<PathIcon\b[^>]*>")
                .Where(m => System.Text.RegularExpressions.Regex.IsMatch(m.Value, @"(Width|Height)=""[0-9.]+""") && !m.Value.Contains("IsFailed"))
                .Select(m => $"{Path.GetFileName(f)}: {m.Value}"))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void StepsGoFrom100To200()
    {
        Assert.Equal(100, TextSize.Steps[0]);
        Assert.Equal(200, TextSize.Steps[^1]);
        Assert.Equal(115, TextSize.Bigger(100));
        Assert.Equal(200, TextSize.Bigger(200));
        Assert.Equal(100, TextSize.Smaller(115));
        Assert.Equal(150, TextSize.Clamp(149));
    }

    [Fact]
    public async Task TheSettingScalesTextAndPanelsAtOnceAndIsSaved()
    {
        await Headless.Run(() =>
        {
            var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
            using var vm = new MainWindowViewModel(settings);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
            window.Show();
            try
            {
                Assert.Equal(13, window.FontSize);
                vm.TextSizePercent = 200;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(26, window.FontSize);
                Assert.Equal(2, TextSize.Scale);
                Assert.Equal(216 * 1.5, window.FindControl<Border>("SidebarPanel")!.Width);
                Assert.Equal(200, new SettingsStore(Path.Combine(_dir, "settings.json")).Current.TextSize);
                Assert.False(vm.BiggerTextCommand.CanExecute(null));
                vm.SmallerTextCommand.Execute(null);
                Assert.Equal(175, vm.TextSizePercent);
                vm.ActualSizeTextCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(13, window.FontSize);
                Assert.Equal(216, window.FindControl<Border>("SidebarPanel")!.Width);
            }
            finally
            {
                TextSize.Apply(Application.Current!, 100);
                window.Close();
            }
        });
    }

    [GeneratedRegex(@"FontSize""?\s*(Value)?=""[0-9.]+""")]
    private static partial Regex LiteralFontSize();
}
