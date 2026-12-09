using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunyx.App;

/// <summary>Item exibido nos cartões de achado: só apresentação, derivado de <see cref="Finding"/>.</summary>
public sealed class FindingCardItem
{
    private static readonly Brush CriticalBrush = Frozen("#F0A6A6");
    private static readonly Brush CriticalBackground = Frozen("#2C1A1D");
    private static readonly Brush WarningBrush = Frozen("#F2C98A");
    private static readonly Brush WarningBackground = Frozen("#2B2418");
    private static readonly Brush InfoBrush = Frozen("#9BC2E6");
    private static readonly Brush InfoBackground = Frozen("#16222E");

    public FindingCardItem(Finding finding)
    {
        Source = finding;
        SeverityBrush = finding.Severity switch
        {
            FindingSeverity.Critical => CriticalBrush,
            FindingSeverity.Warning => WarningBrush,
            _ => InfoBrush
        };
        SeverityBackground = finding.Severity switch
        {
            FindingSeverity.Critical => CriticalBackground,
            FindingSeverity.Warning => WarningBackground,
            _ => InfoBackground
        };
    }

    public Finding Source { get; }
    public string Title => Source.Title;
    public string Evidence => Source.Evidence;
    public string WhyItMatters => Source.WhyItMatters;
    public string ActionLabel => Source.ActionLabel;
    public string SeverityLabel => Source.SeverityLabel;
    public Brush SeverityBrush { get; }
    public Brush SeverityBackground { get; }

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

public sealed partial class MainWindow
{
    private IReadOnlyList<Finding> _findings = Array.Empty<Finding>();

    private void ApplyFindings()
    {
        var items = _findings.Select(finding => new FindingCardItem(finding)).ToArray();
        if (FindingsList is not null) FindingsList.ItemsSource = items;
        if (FindingsListAnalyze is not null) FindingsListAnalyze.ItemsSource = items;

        var empty = _findings.Count == 0;
        if (FindingsEmpty is not null)
            FindingsEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (FindingsEmptyAnalyze is not null)
            FindingsEmptyAnalyze.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

        var top = FindingBuilder.Top(_findings);
        if (NextAction is not null)
        {
            NextAction.Text = top is null
                ? "Comece pelo diagnóstico. O Lunyx separa o que importa do que é ruído."
                : top.Title + " — " + top.WhyItMatters;
        }

        if (FindingNextButton is not null)
        {
            var actionable = top is not null && top.Action != FindingActionKind.None;
            FindingNextButton.Visibility = actionable ? Visibility.Visible : Visibility.Collapsed;
            FindingNextButton.Content = top?.ActionLabel ?? "";
            FindingNextButton.Tag = top;
        }
    }

    private void FindingAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is FindingCardItem item)
            NavigateToFinding(item.Source);
    }

    private void FindingNext_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is Finding finding)
            NavigateToFinding(finding);
    }

    private void NavigateToFinding(Finding finding)
    {
        switch (finding.Action)
        {
            case FindingActionKind.OpenCleanup:
                NavOptimize_Click(this, new RoutedEventArgs());
                break;
            case FindingActionKind.OpenGaming:
                NavGaming_Click(this, new RoutedEventArgs());
                break;
            case FindingActionKind.OpenDiagnosis:
                NavAnalyze_Click(this, new RoutedEventArgs());
                break;
        }
    }
}
