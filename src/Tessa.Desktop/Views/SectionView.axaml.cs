using Avalonia;
using Avalonia.Controls;
using Tessa.Design.Localization;
using Tessa.Desktop.Rendering;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class SectionView : UserControl
{
    // Off when an inspector hosts the controls (SectionInspector): the view is then only the
    // viewport.
    public static readonly StyledProperty<bool> InspectorInlineProperty =
        AvaloniaProperty.Register<SectionView, bool>(nameof(InspectorInline), true);

    public bool InspectorInline { get => GetValue(InspectorInlineProperty); set => SetValue(InspectorInlineProperty, value); }

    public SectionView()
    {
        InitializeComponent();
        var button = ImageExport.Button(SuggestedName, (path, scale) =>
        {
            TopBar.Opacity = 0;
            try { ImageExport.SaveControl(ViewArea, path, scale); }
            finally { TopBar.Opacity = 1; }
            return Task.CompletedTask;
        });
        SaveHost.Content = button;
        ViewArea.SizeChanged += (_, e) => FitInset(e.NewSize);
        Tessa.Design.Theme.TextSize.OnLookChanged(this, () => FitInset(ViewArea.Bounds.Size));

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

    // The thumbnail takes about a quarter of the viewport's width (within limits); below
    // CompactWidth the numbers are left out.
    private const double CompactWidth = 600;

    private void FitInset(Size size)
    {
        double width = Math.Clamp(Math.Round(size.Width * 0.26), 132, 248), height = Math.Round(width * 0.76);
        Resources["InsetWidth"] = width;
        Resources["InsetHeight"] = height;
        Resources["BesideInsetMargin"] = new Thickness(16, 16, 16 + width + 16, 16);
        // The legend narrows with the view (Compare's two views side by side) and widens with
        // the text.
        Resources["LegendWidth"] = Math.Max(120, Math.Min(236 * Tessa.Design.Theme.TextSize.PanelScale, size.Width - 32));
        ViewArea.Classes.Set("compact", size.Width < CompactWidth * Tessa.Design.Theme.TextSize.PanelScale);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Colormaps.ScalarChanged += OnScalarChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Colormaps.ScalarChanged -= OnScalarChanged;
    }

    private void OnScalarChanged(object? sender, EventArgs e) => (DataContext as SectionViewModel)?.RefreshColormap();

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
