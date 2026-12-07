using Avalonia.Markup.Xaml;

namespace Tessa.Desktop.Localization;

// {l:T 'English text'} in XAML: the text in the app's language (see L). Context names the
// meaning of a word that has two: {l:T 'Run', Context=verb}.
public sealed class TExtension(string text) : MarkupExtension
{
    public string Text { get; } = text;

    public string? Context { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        Context is null ? L.T(Text) : L.T(Text, Context);
}
