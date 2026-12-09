using Avalonia.Controls;
using Tessa.Desktop.Localization;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class SectionView : UserControl
{
    public SectionView()
    {
        InitializeComponent();
        var button = ImageExport.Button(SuggestedName, (path, scale) =>
        {
            SaveHost.Opacity = 0;
            try { ImageExport.SaveControl(ViewArea, path, scale); }
            finally { SaveHost.Opacity = 1; }
            return Task.CompletedTask;
        });
        SaveHost.Content = button;

        // Runs (not tessellation files) can also be exported as a virtual EBSD map.
        if (button.Flyout is MenuFlyout menu)
        {
            var separator = new Separator();
            var item = new MenuItem { Header = L.T("Export EBSD Map…") };
            ToolTip.SetTip(item, L.F("The section as an EBSD map (.ang or .ctf, square grid, step {0} of the cube) with its ground truth (-truth.csv)",
                SectionViewModel.EbsdStep));
            item.Click += async (_, _) => await ExportEbsdAsync();
            menu.Items.Add(separator);
            menu.Items.Add(item);
            DataContextChanged += (_, _) => separator.IsVisible = item.IsVisible = DataContext is SectionViewModel { IsRun: true };
        }
    }

    private string SuggestedName() => DataContext is SectionViewModel vm
        ? Charts.ChartCard.FileName(vm.ImageName) + ".png"
        : "section.png";

    private async Task ExportEbsdAsync()
    {
        var main = TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;
        if (DataContext is not SectionViewModel { IsRun: true } vm || main?.Dialogs is not { } dialogs) return;
        if (await dialogs.SaveFileAsync(L.T("Export EBSD Map"), vm.EbsdName, ["*.ang", "*.ctf"]) is not { } path) return;
        try
        {
            var written = await vm.ExportEbsdAsync(path);
            Shell.Reveal(written[0]);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException
                                       or Config.ConfigException or System.Text.Json.JsonException)
        {
            main.RunError = L.F("The EBSD map can't be written: {0}", ex.Message);
        }
    }
}
