using System.Windows;
using System.Windows.Media;

namespace Lunyx.App;

public sealed class HistoryItem
{
    public HistoryItem(ChangeEntry entry)
    {
        EntryId = entry.Id;
        Headline = $"{entry.Action}  ·  {entry.StateLabel}";
        Meta = $"{entry.CreatedAt.LocalDateTime:dd/MM/yyyy HH:mm}  |  {entry.ScopeLabel}  |  {entry.ReversibilityLabel}";
        Details = (string.IsNullOrWhiteSpace(entry.Target) ? "" : $"Destino: {entry.Target}\n") + entry.Details;
        Error = string.IsNullOrWhiteSpace(entry.Error) ? "" : "Aviso: " + entry.Error;
        CanRestore = entry.CanRestore;
    }

    public Guid EntryId { get; }
    public string Headline { get; }
    public string Meta { get; }
    public string Details { get; }
    public string Error { get; }
    public bool CanRestore { get; }
}

public sealed class SessionTweakItem
{
    public SessionTweakItem(TweakDefinition tweak)
    {
        Tweak = tweak;
        Name = tweak.Name;
        Description = tweak.Description;
    }

    public TweakDefinition Tweak { get; }
    public string Name { get; }
    public string Description { get; }
    public bool IsSelected { get; set; } = true;

    public bool RequiresAdmin => Tweak.Kind is ChangeKind.ServiceStartup
        or ChangeKind.ScheduledTask or ChangeKind.PowerPlan
        || Tweak.Payload is RegistryTweakPayload { Hive: "HKLM" };

    public string Badge => RequiresAdmin
        ? "ADMIN"
        : TweakEvidenceInfo.Label(Tweak.Evidence);

    public Brush BadgeBrush => new SolidColorBrush(RequiresAdmin
        ? Color.FromRgb(242, 201, 138)
        : Tweak.Evidence is TweakEvidence.LowImpact or TweakEvidence.PlaceboLikely
            ? Color.FromRgb(140, 154, 175)
            : Color.FromRgb(114, 224, 193));

    public Brush BadgeBackground => new SolidColorBrush(RequiresAdmin
        ? Color.FromRgb(58, 46, 23)
        : Tweak.Evidence is TweakEvidence.LowImpact or TweakEvidence.PlaceboLikely
            ? Color.FromRgb(30, 41, 59)
            : Color.FromRgb(23, 53, 44));
}

public sealed class CleanupCategoryItem
{
    public CleanupCategoryItem(CleanupCategoryResult result)
    {
        Result = result;
        Label = result.Label;
        Path = result.Path;
        SizeLabel = result.SizeLabel;
        FileCountLabel = $"{result.FileCount} arquivo(s)";
        IsSelected = result.SelectedByDefault;
    }

    public CleanupCategoryResult Result { get; }
    public string Label { get; }
    public string Path { get; }
    public string SizeLabel { get; }
    public string FileCountLabel { get; }
    public bool IsSelected { get; set; }

    public string RiskLabel => Result.Risk switch
    {
        CleanupRisk.Safe => "SEGURO",
        CleanupRisk.Advanced => "AVANÇADO",
        _ => "IRREVERSÍVEL"
    };

    public Brush RiskBrush => new SolidColorBrush(Result.Risk switch
    {
        CleanupRisk.Safe => Color.FromRgb(114, 224, 193),
        CleanupRisk.Advanced => Color.FromRgb(242, 201, 138),
        _ => Color.FromRgb(240, 166, 166)
    });

    public string Warning => Result.Warning;
    public Visibility WarningVisibility =>
        string.IsNullOrWhiteSpace(Result.Warning) ? Visibility.Collapsed : Visibility.Visible;
}

public sealed class MaintenanceItem
{
    public MaintenanceItem(MaintenanceScan scan) => Scan = scan;

    public MaintenanceScan Scan { get; }
    public string Id => Scan.Id;
    public string Name => Scan.Name;
    public string Description => Scan.Description;
    public string State => Scan.State;
    public string Warning => Scan.Warning;
    public string ActionLabel => Scan.ActionLabel;
    public bool CanRun => Scan.CanRun;
    public string RiskLabel => Scan.RiskLabel;

    public Brush RiskBrush => new SolidColorBrush(Scan.Risk == MaintenanceRisk.Irreversible
        ? Color.FromRgb(240, 166, 166)
        : Color.FromRgb(114, 224, 193));
}

public sealed class PrivacyTweakItem
{
    public PrivacyTweakItem(PrivacyTweak option, bool elevated)
    {
        Option = option;
        var blocked = option.RequiresAdmin && !elevated;
        CanSelect = !blocked;
        IsSelected = option.Recommended && !blocked;
    }

    public PrivacyTweak Option { get; }
    public string Name => Option.Tweak.Name;
    public string Description => Option.Tweak.Description;
    public string Impact => Option.Impact;
    public string Group => Option.Group;
    public bool CanSelect { get; }
    public bool IsSelected { get; set; }

    public string Badge => Option.RequiresAdmin ? "ADMIN" : Option.Recommended ? "RECOMENDADO" : "OPCIONAL";

    public Brush BadgeBrush => new SolidColorBrush(Option.RequiresAdmin
        ? Color.FromRgb(242, 201, 138)
        : Option.Recommended ? Color.FromRgb(114, 224, 193) : Color.FromRgb(140, 154, 175));
}

public sealed class StartupItem
{
    public StartupItem(StartupEntry entry, bool elevated)
    {
        Entry = entry;
        CanSelect = !entry.RequiresAdmin || elevated;
        IsSelected = true;
    }

    public StartupEntry Entry { get; }
    public string Name => Entry.Name;
    public string Command => Entry.Command;
    public string Hive => Entry.Hive + (Entry.RequiresAdmin ? " · ADMIN" : "");
    public bool CanSelect { get; }
    public bool IsSelected { get; set; }
}

public enum FirstRunGoal { Play, FreeSpace, Analyze }
