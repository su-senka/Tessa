using Avalonia.Controls;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class SectionView : UserControl
{
    public SectionView()
    {
        InitializeComponent();
        SaveHost.Content = ImageExport.Button(SuggestedName, (path, scale) =>
        {
            SaveHost.Opacity = 0;
            try { ImageExport.SaveControl(ViewArea, path, scale); }
            finally { SaveHost.Opacity = 1; }
            return Task.CompletedTask;
        });
    }

    private string SuggestedName() => DataContext is SectionViewModel vm
        ? Charts.ChartCard.FileName(vm.ImageName) + ".png"
        : "section.png";
}
