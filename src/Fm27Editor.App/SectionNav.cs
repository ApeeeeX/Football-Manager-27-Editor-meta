using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fm27Editor.App;

/// <summary>
/// Left section list shared by every Advanced Search scope, so Player, Coach and Club look the same. One button per section;
/// the selected section is shaded, the others are plain text.
/// </summary>
internal sealed class SectionNav : Grid
{
    public const double NavWidth = 190;
    readonly IReadOnlyList<(string Title, Control Content)> pages;
    readonly ContentControl body;
    readonly List<(Button Button, TextBlock Text)> buttons = [];

    public void Select(string title)
    {
        for (int i = 0; i < pages.Count; i++)
            if (string.Equals(pages[i].Title, title, StringComparison.Ordinal))
            {
                SelectPage(i);
                return;
            }
    }

    public SectionNav(IReadOnlyList<(string Title, Control Content)> pages)
    {
        this.pages = pages;
        ColumnDefinitions = new ColumnDefinitions($"{NavWidth},*");
        ColumnSpacing = 10;

        var list = new StackPanel { Spacing = 2, Margin = new Thickness(6, 8, 0, 0) };
        body = new ContentControl();

        for (int i = 0; i < pages.Count; i++)
        {
            int index = i;
            var text = Loc.BindText(new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 }, pages[i].Title);
            var button = new Button
            {
                Content = text,
                Width = NavWidth - 6,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(12, 7),
                MinHeight = 32,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(3),
            };
            button.Click += (_, _) => SelectPage(index);
            buttons.Add((button, text));
            list.Children.Add(button);
        }

        Grid.SetColumn(list, 0);
        Grid.SetColumn(body, 1);
        Children.Add(list);
        Children.Add(body);
        SelectPage(0);
    }

    void SelectPage(int index)
    {
        for (int i = 0; i < buttons.Count; i++)
        {
            bool active = i == index;
            buttons[i].Button.Background = active ? UiKit.AccentSoft : Brushes.Transparent;
            buttons[i].Text.Foreground = active ? UiKit.TextPrimary : UiKit.TextSecondary;
            buttons[i].Text.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
        }
        if (index >= 0 && index < pages.Count) body.Content = pages[index].Content;
    }
}
