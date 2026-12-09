using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;
using Tessa.Desktop.Localization;

namespace Tessa.Desktop.Views;

public partial class MainWindow : Window, IDialogs
{
    // With the sidebar hidden, the toolbar starts after the window controls.
    public static readonly IValueConverter ToolbarInset =
        new FuncValueConverter<bool, Thickness>(sidebar => new Thickness(sidebar || !PlatformUi.IsMac ? 0 : 84, 0, 0, 0));

    // The current page when it puts items in the toolbar (RunToolbar), otherwise nothing. (A
    // catch-all DataTemplate would also be inherited by the controls inside the toolbar items.)
    public static readonly IValueConverter ToolbarItems =
        new FuncValueConverter<object?, object?>(page => page is ViewModels.RunDetailViewModel or ViewModels.StudyViewModel ? page : null);

    public MainWindow()
    {
        InitializeComponent();
        // The colour under the sidebar where the window isn't translucent (Linux, Reduce
        // Transparency, no compositor), following the light/dark appearance.
        Bind(TransparencyBackgroundFallbackProperty, this.GetResourceObservable("SidebarFallbackBrush"));
        if (OperatingSystem.IsLinux()) TransparencyLevelHint = [WindowTransparencyLevel.None];
        if (!PlatformUi.IsMac)
        {
            // A normal title bar, the menu in the window, Ctrl shortcuts.
            ExtendClientAreaToDecorationsHint = false;
            SidebarList.Margin = new Thickness(8);
            MenuBar.IsVisible = true;
            if (NativeMenu.GetMenu(this) is { } menu) PlatformUi.Adapt(menu);
            PlatformUi.Adapt(this);
        }
        // The window's toolbar area moves the window, as a title bar does.
        Toolbar.PointerPressed += (_, e) =>
        {
            if (e.Source == Toolbar && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        };
        Toolbar.DoubleTapped += (_, e) =>
        {
            if (e.Source == Toolbar) OnZoom(this, e);
        };
    }

    // macOS: the window buttons inside the sidebar panel, again after AppKit lays out the
    // title bar (resizing, activation, leaving full screen).
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (!PlatformUi.IsMac) return;
        PlaceWindowButtons();
        Activated += (_, _) => PlaceWindowButtons();
        Deactivated += (_, _) => PlaceWindowButtons();
        PropertyChanged += (_, args) =>
        {
            if (args.Property == WindowStateProperty) Avalonia.Threading.Dispatcher.UIThread.Post(PlaceWindowButtons, Avalonia.Threading.DispatcherPriority.Background);
        };
    }

    private void PlaceWindowButtons()
    {
        if (PlatformUi.IsMac && IsVisible) MacWindowChrome.Place(this);
    }

    // Below this width the inspector closes (it comes back when the window is widened).
    private const double NarrowWidth = 1120;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (DataContext is MainWindowViewModel vm && e.WidthChanged) vm.FitWidth(e.NewSize.Width < NarrowWidth);
        PlaceWindowButtons();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.Dialogs = this;
            vm.SettingsRequested += (_, _) => SettingsWindow.ShowSingle(this, vm);
            vm.AboutRequested += (_, _) => new AboutWindow().ShowDialog(this);
            AddApplicationItems(vm);
        }
    }

    // macOS has Settings and About in the application menu; elsewhere they go into the
    // window's Edit and Help menus.
    private bool _applicationItemsAdded;

    private void AddApplicationItems(MainWindowViewModel vm)
    {
        if (PlatformUi.IsMac || _applicationItemsAdded || NativeMenu.GetMenu(this) is not { } menu) return;
        _applicationItemsAdded = true;
        NativeMenu? Submenu(string header) =>
            menu.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == header)?.Menu;
        if (Submenu(L.T("Edit")) is { } edit)
        {
            edit.Items.Add(new NativeMenuItemSeparator());
            edit.Items.Add(new NativeMenuItem(L.T("Settings…"))
                { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Control), Command = vm.ShowSettingsCommand });
        }
        Submenu(L.T("Help"))?.Items.Add(new NativeMenuItem(L.T("About Tessa")) { Command = vm.ShowAboutCommand });
    }

    // ── IDialogs ────────────────────────────────────────────────────────────

    public async Task<string?> OpenFileAsync(string title, IReadOnlyList<string>? patterns = null)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = patterns is null ? null : [new FilePickerFileType(title) { Patterns = patterns }],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> SaveFileAsync(string title, string suggestedName, IReadOnlyList<string>? patterns = null)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            FileTypeChoices = patterns is null ? null : [new FilePickerFileType(title) { Patterns = patterns }],
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmLabel) =>
        await new ConfirmWindow(title, message, confirmLabel).ShowDialog<bool>(this);

    // ── Sidebar rows: right-click menu and × ────────────────────────────────

    private static SidebarItem? RowItem(object? sender) => (sender as Control)?.DataContext as SidebarItem;

    // New Run and the tools have nothing to remove: no menu.
    private void OnSidebarMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (RowItem(sender) is not { CanRemove: true }) e.Cancel = true;
        else if (sender is ContextMenu menu) // "Show in Explorer" etc. off the Mac
            foreach (var item in menu.Items.OfType<MenuItem>())
                if (item.Header is string header) item.Header = PlatformUi.Text(header);
    }

    private void OnRemoveFromSidebar(object? sender, RoutedEventArgs e)
    {
        if (RowItem(sender) is { } item && DataContext is MainWindowViewModel vm) vm.RemoveFromSidebar(item);
        e.Handled = true; // the × must not also select the row
    }

    private async void OnMoveToTrash(object? sender, RoutedEventArgs e)
    {
        if (RowItem(sender) is { Run: { } run } && DataContext is MainWindowViewModel vm) await vm.MoveRunToTrashAsync(run);
    }

    private void OnRevealSidebarItem(object? sender, RoutedEventArgs e)
    {
        if (RowItem(sender) is { Tooltip: { } path }) Shell.Reveal(path);
    }

    // ── Menu handlers ───────────────────────────────────────────────────────

    private void OnCloseWindow(object? sender, EventArgs e) => Close();
    private void OnMinimize(object? sender, EventArgs e) => WindowState = WindowState.Minimized;
    private void OnZoom(object? sender, EventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnFullScreen(object? sender, EventArgs e) =>
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;

    private void OnTab(object? sender, EventArgs e)
    {
        if (sender is not NativeMenuItem { CommandParameter: string tab }) return;
        switch (DataContext)
        {
            case MainWindowViewModel { CurrentPage: RunDetailViewModel run } when Enum.TryParse<RunTab>(tab, out var value):
                run.SelectedTab = value;
                break;
            // ⌘1–⌘3 on a study: Definition, Runs, Results.
            case MainWindowViewModel { CurrentPage: StudyViewModel study }:
                var index = Array.IndexOf(Enum.GetNames<RunTab>(), tab);
                if (index is >= 0 and < 3) study.SelectedTab = (StudyTab)index;
                break;
        }
    }

    // Edit menu: act on the focused text field.
    private TextBox? FocusedTextBox => FocusManager?.GetFocusedElement() as TextBox;
    private void OnUndo(object? sender, EventArgs e) => FocusedTextBox?.Undo();
    private void OnRedo(object? sender, EventArgs e) => FocusedTextBox?.Redo();
    private void OnCut(object? sender, EventArgs e) => FocusedTextBox?.Cut();
    private void OnCopy(object? sender, EventArgs e) => FocusedTextBox?.Copy();
    private void OnPaste(object? sender, EventArgs e) => FocusedTextBox?.Paste();
    private void OnSelectAll(object? sender, EventArgs e) => FocusedTextBox?.SelectAll();
}
