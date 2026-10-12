using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Tessa.Desktop.ViewModels;

public sealed class PlaceholderViewModel(
    string title,
    string headline,
    string body,
    Geometry icon,
    string badge) : ObservableObject
{
    public string Title { get; } = title;
    public string Headline { get; } = headline;
    public string Body { get; } = body;
    public Geometry Icon { get; } = icon;
    public string Badge { get; } = badge;
}
