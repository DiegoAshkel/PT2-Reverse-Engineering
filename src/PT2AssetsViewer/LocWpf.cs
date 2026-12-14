using System.Windows;
using System.Windows.Controls;

namespace PT2AssetsViewer;

/// <summary>Translates the US English text declared in XAML (title, labels, buttons, tooltips, combo items) to the active language.</summary>
static class LocWpf
{
    public static void Translate(DependencyObject o)
    {
        switch (o)
        {
            case Window w: w.Title = Loc.T(w.Title); break;
            case TextBlock t when !string.IsNullOrEmpty(t.Text): t.Text = Loc.T(t.Text); break;
            case ContentControl c when c.Content is string s: c.Content = Loc.T(s); break;
        }
        if (o is FrameworkElement fe && fe.ToolTip is string tip) fe.ToolTip = Loc.T(tip);
        foreach (var child in LogicalTreeHelper.GetChildren(o)) if (child is DependencyObject d) Translate(d);
    }
}
