using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class RunView : UserControl
{
    private RunViewModel? _bound;

    public RunView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_bound is not null)
            _bound.PropertyChanged -= OnViewModelPropertyChanged;

        _bound = DataContext as RunViewModel;

        if (_bound is not null)
        {
            _bound.ConfigPicker = PickConfigAsync;
            _bound.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunViewModel.LogText))
            LogScroller.ScrollToEnd();
    }

    private async Task<string?> PickConfigAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a Tessa config",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Tessa config") { Patterns = ["*.json"] }],
        });

        return files.Count > 0 ? files[0].Path.LocalPath : null;
    }
}
