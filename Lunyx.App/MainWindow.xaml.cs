using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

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

public partial class MainWindow : Window
{
    private SystemSnapshot? _snapshot;
    private CleanupScan? _cleanupScan;
    private DuplicateScan? _duplicateScan;
    private string _duplicateRoot = "";
    private Dictionary<string, MaintenanceScan> _maintenanceScans = new();
    private GameWatcher? _gameWatcher;
    private readonly HashSet<Guid> _autoPriorityEntries = new();
    private string? _autoSessionId;
    private TweakDefinition[] _watchedTweaks = Array.Empty<TweakDefinition>();
    private readonly List<GameCandidate> _discoveredGames = new();
    private readonly SemaphoreSlim _autoGate = new(1, 1);
    private bool _benchmarkRunning;
    private bool _isBusy;
    private bool _allowClose;
    private bool _closingInProgress;

    public MainWindow()
    {
        InitializeComponent();
        DuplicateFolder.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        SessionTweaksList.ItemsSource = TweakCatalog.BuildSessionTweaks()
            .Select(tweak => new SessionTweakItem(tweak)).ToArray();
        PrivacyList.ItemsSource = PrivacyCatalog.Items
            .Select(item => new PrivacyTweakItem(item, ElevationService.IsElevated)).ToArray();
        PresentMonPath.Text = BenchmarkService.FindPresentMon() ?? "";
        HagsStatus.Text = "Estado atual: " + GraphicsService.DescribeHags();
        Loaded += MainWindow_Loaded;
        if (Application.Current is not null) Application.Current.SessionEnding += OnSessionEnding;
    }

    public bool RenderMode { get; set; }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded;
        if (RenderMode) return;
        RefreshElevationUi();
        await RefreshSessionUiAsync();
        await CheckRecoveryAsync();
        await RunFirstRunAsync();
    }

    private async Task RunFirstRunAsync()
    {
        var settings = await SettingsService.LoadAsync();
        if (settings.FirstRunCompleted)
        {
            if (FirstStepsCard is not null) FirstStepsCard.Visibility = Visibility.Collapsed;
            return;
        }

        if (FirstStepsCard is not null) FirstStepsCard.Visibility = Visibility.Visible;
        var goal = ShowFirstRunGoalDialog();
        await SettingsService.SaveAsync(settings with
        {
            FirstRunCompleted = true,
            FirstRunAt = DateTimeOffset.Now
        });
        if (FirstStepsCard is not null) FirstStepsCard.Visibility = Visibility.Collapsed;

        switch (goal)
        {
            case FirstRunGoal.Play:
                NavGaming_Click(this, new RoutedEventArgs());
                if (!ElevationService.IsElevated)
                {
                    var answer = MessageBox.Show(this,
                        "Para aplicar o plano de energia e os ajustes de MMCSS é necessário administrador. " +
                        "Reabrir o Lunyx como administrador agora?",
                        "Lunyx", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (answer == MessageBoxResult.Yes) Elevate_Click(this, new RoutedEventArgs());
                }
                break;
            case FirstRunGoal.FreeSpace:
                OpenWizard_Click(this, new RoutedEventArgs());
                break;
            default:
                NavAnalyze_Click(this, new RoutedEventArgs());
                Analyze_Click(this, new RoutedEventArgs());
                break;
        }
    }

    private FirstRunGoal ShowFirstRunGoalDialog()
    {
        var goal = FirstRunGoal.Analyze;
        var window = new Window
        {
            Title = "Bem-vindo ao Lunyx",
            Owner = this,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0F, 0x16)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF5)),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock
        {
            Text = "Bem-vindo ao Lunyx",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF6, 0xFC))
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Nada é aplicado sem a sua confirmação. Escolha o que você quer fazer primeiro:",
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(0xA4, 0xB3, 0xC5))
        });

        Button MakeButton(string content, FirstRunGoal value, bool primary, double topMargin)
        {
            var button = new Button
            {
                Content = content,
                Tag = value,
                Margin = new Thickness(0, topMargin, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            ApplyButtonStyle(button, primary ? "ActionButton" : "SecondaryButton");
            button.Click += (_, _) =>
            {
                goal = value;
                window.DialogResult = true;
            };
            return button;
        }

        panel.Children.Add(MakeButton("Quero jogar melhor", FirstRunGoal.Play, true, 18));
        panel.Children.Add(MakeButton("Quero liberar espaço", FirstRunGoal.FreeSpace, false, 10));
        panel.Children.Add(MakeButton("Só analisar meu PC", FirstRunGoal.Analyze, false, 10));
        window.Content = panel;
        window.ShowDialog();
        return goal;
    }

    private static void ApplyButtonStyle(Button button, string key)
    {
        if (Application.Current?.TryFindResource(key) is Style style) button.Style = style;
    }

    // ---------------------------------------------------------------- primeiros passos / atalhos da página de jogo

    private void FirstStepPlay_Click(object sender, RoutedEventArgs e) => NavGaming_Click(sender, e);

    private void FirstStepFreeSpace_Click(object sender, RoutedEventArgs e) => OpenWizard_Click(sender, e);

    private void FirstStepAnalyze_Click(object sender, RoutedEventArgs e)
    {
        NavAnalyze_Click(sender, e);
        Analyze_Click(sender, e);
    }

    private void GamingJump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag) return;
        FrameworkElement? target = tag switch
        {
            "session" => GamingSessionPanel,
            "game" => GameProfilePanel,
            "bench" => BenchmarkPanel,
            _ => null
        };
        target?.BringIntoView();
    }

    // ---------------------------------------------------------------- navegação

    private void ShowPage(string page, string eyebrow, string title, string subtitle)
    {
        HomePage.Visibility = page == "home" ? Visibility.Visible : Visibility.Collapsed;
        AnalyzePage.Visibility = page == "analyze" ? Visibility.Visible : Visibility.Collapsed;
        OptimizePage.Visibility = page == "optimize" ? Visibility.Visible : Visibility.Collapsed;
        GamingPage.Visibility = page == "gaming" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = page == "history" ? Visibility.Visible : Visibility.Collapsed;
        PageEyebrow.Text = eyebrow;
        PageTitle.Text = title;
        PageSubtitle.Text = subtitle;
        var buttons = new[] { NavHome, NavAnalyze, NavOptimize, NavGaming, NavHistory };
        var active = page switch
        {
            "home" => NavHome,
            "analyze" => NavAnalyze,
            "optimize" => NavOptimize,
            "gaming" => NavGaming,
            _ => NavHistory
        };
        foreach (var button in buttons)
        {
            button.Background = Brushes.Transparent;
            button.Foreground = new SolidColorBrush(Color.FromRgb(170, 182, 200));
        }
        active.Background = new SolidColorBrush(Color.FromRgb(27, 42, 55));
        active.Foreground = new SolidColorBrush(Color.FromRgb(114, 224, 193));

        if (RenderMode) return;
        if (page == "history") _ = RefreshHistoryAsync();
        if (page == "gaming") _ = RefreshSessionUiAsync();
    }

    private void NavHome_Click(object sender, RoutedEventArgs e) =>
        ShowPage("home", "CENTRAL DE CONTROLE", "Seu PC, sob controle.",
            "Entenda o estado do sistema antes de decidir o que otimizar.");

    private void NavAnalyze_Click(object sender, RoutedEventArgs e) =>
        ShowPage("analyze", "DIAGNÓSTICO", "Análise do computador.",
            "Informações reais do hardware e do Windows, sem alterar o sistema.");

    private void NavOptimize_Click(object sender, RoutedEventArgs e) =>
        ShowPage("optimize", "OTIMIZAÇÃO SEGURA", "Remova apenas o que é descartável.",
            "Pré-visualize a limpeza antes de confirmar qualquer exclusão.");

    private void NavGaming_Click(object sender, RoutedEventArgs e) =>
        ShowPage("gaming", "MODO JOGO", "Jogue com o PC no modo certo.",
            "Ajustes temporários de jogo — tudo volta ao normal ao encerrar.");

    private void NavHistory_Click(object sender, RoutedEventArgs e) =>
        ShowPage("history", "TRANSPARÊNCIA", "Resultados e restauração.",
            "Histórico local, com separação entre ações permanentes e temporárias.");

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Verificando atualizações no GitHub...");
        try
        {
            var info = await UpdateCheckService.CheckAsync();
            if (info is null)
            {
                MessageBox.Show(this,
                    "Não foi possível verificar agora (sem internet, rate limit do GitHub ou nenhuma release publicada).",
                    "Lunyx", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!info.IsNewer)
            {
                MessageBox.Show(this, info.Summary, "Lunyx", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var answer = MessageBox.Show(this,
                info.Summary + "\n\nAbrir a página da release no GitHub?",
                "Lunyx", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes && !string.IsNullOrWhiteSpace(info.Url))
                Process.Start(new ProcessStartInfo(info.Url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha ao verificar atualizações", ex);
            MessageBox.Show(this, "Falha ao verificar atualizações: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private void OpenGlossary_Click(object sender, RoutedEventArgs e)
    {
        var glossary = new GlossaryWindow { Owner = this };
        glossary.ShowDialog();
    }

    private void HistoryFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _ = RefreshHistoryAsync();
    }

    // ---------------------------------------------------------------- análise / limpeza

    private void OpenWizard_Click(object sender, RoutedEventArgs e)
    {
        var wizard = new OptimizeWizardWindow { Owner = this };
        wizard.ShowDialog();
        _ = RefreshSessionUiAsync();
        _ = RefreshHistoryAsync();
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Analisando hardware e sistema...");
        try
        {
            _snapshot = await SystemInspector.CaptureAsync();
            CpuMetric.Text = Shorten(_snapshot.CpuName, 27);
            RamMetric.Text = $"{_snapshot.TotalRamGb:F0} GB";
            RamSubMetric.Text = $"{_snapshot.AvailableRamGb:F1} GB disponíveis";
            DiskMetric.Text = $"{_snapshot.DriveFreeGb:F0} GB";
            DiskSubMetric.Text = $"livres de {_snapshot.DriveTotalGb:F0} GB";
            CpuLoadMetric.Text = $"{_snapshot.CpuLoadPercent:F0}%";
            SystemSummary.Text = _snapshot.Summary;
            NextAction.Text = _snapshot.IsWindows10EndOfSupport
                ? "Seu Windows 10 está fora do suporte padrão desde 14/10/2025. Mantenha as atualizações de segurança disponíveis e avalie as opções oficiais de suporte ou migração."
                : "Revise o espaço livre e os programas de inicialização. Só recomendamos ajustes quando houver evidência de benefício.";
            AnalysisDetails.Text = string.Join("\n", AnalysisInsights.Build(_snapshot)) +
                "\n\nDetalhes técnicos\n" + _snapshot.Summary + "\n\nGPU: " + _snapshot.GpuName +
                $"\nUso momentâneo de CPU: {_snapshot.CpuLoadPercent:F1}%" +
                $"\nProcessadores lógicos: {_snapshot.LogicalProcessors}" +
                $"\nProcessos ativos: {_snapshot.RunningProcessCount}" +
                $"\nEntradas de inicialização encontradas: {_snapshot.StartupEntryCount}" +
                "\n\nProcessos com maior memória:\n• " + string.Join("\n• ", _snapshot.TopProcesses);
            ShowPage("analyze", "DIAGNÓSTICO", "Análise concluída.", "Dados coletados localmente. Nenhuma configuração foi alterada.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível concluir a análise.\n\n" + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async void CaptureSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Capturando snapshot do sistema...");
        try
        {
            var snapshot = await SystemStateSnapshotService.CaptureAsync();
            var path = await SystemStateSnapshotService.SaveAsync(snapshot);
            SnapshotDetails.Text =
                $"Snapshot salvo com {snapshot.Items.Count} itens:\n{path}\n\n" +
                string.Join("\n", snapshot.Items.Take(12).Select(item => $"• {item.Label}: {item.Value}"));
        }
        catch (Exception ex)
        {
            SnapshotDetails.Text = "Falha ao capturar snapshot: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void CompareSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Comparando os dois últimos snapshots...");
        try
        {
            var snapshots = await SystemStateSnapshotService.ListAsync();
            if (snapshots.Count < 2)
            {
                SnapshotDetails.Text = "Capture pelo menos dois snapshots para comparar.";
                return;
            }

            var after = snapshots[0].Snapshot;
            var before = snapshots[1].Snapshot;
            var diff = SystemStateSnapshotService.Diff(before, after);
            SnapshotDetails.Text = diff.Count == 0
                ? $"Nenhuma diferença entre {before.CapturedAt.LocalDateTime:dd/MM HH:mm} e {after.CapturedAt.LocalDateTime:dd/MM HH:mm}."
                : $"Diferenças entre {before.CapturedAt.LocalDateTime:dd/MM HH:mm} e {after.CapturedAt.LocalDateTime:dd/MM HH:mm}:\n" +
                  string.Join("\n", diff.Select(line => "• " + line));
        }
        catch (Exception ex)
        {
            SnapshotDetails.Text = "Falha ao comparar snapshots: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void ScanCleanup_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Analisando arquivos temporários...");
        try
        {
            _cleanupScan = await CleanupService.ScanAsync();
            CleanupList.ItemsSource = _cleanupScan.Categories
                .Select(category => new CleanupCategoryItem(category)).ToArray();
            CleanupDetails.Text =
                $"Total elegível: {_cleanupScan.FileCount} arquivo(s), {_cleanupScan.SizeLabel}.\n" +
                "Critério: arquivos com mais de 24 horas.\n\n" +
                "Itens seguros vêm marcados; itens avançados, não. Leia os avisos antes de marcar e confirme a limpeza.";
            CleanButton.IsEnabled = _cleanupScan.FileCount > 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Falha ao analisar temporários: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (_cleanupScan == null || _cleanupScan.FileCount == 0 || _isBusy) return;

        var selected = (CleanupList.ItemsSource as IEnumerable<CleanupCategoryItem>
                        ?? Array.Empty<CleanupCategoryItem>())
            .Where(item => item.IsSelected).ToArray();
        if (selected.Length == 0)
        {
            MessageBox.Show(this, "Marque ao menos uma categoria para limpar.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var selectedFiles = selected.Sum(item => item.Result.FileCount);
        var selectedBytes = selected.Sum(item => item.Result.TotalBytes);
        var advanced = selected.Where(item => item.Result.Risk != CleanupRisk.Safe).ToArray();
        var advancedLine = advanced.Length == 0
            ? ""
            : "\n\nInclui item(ns) AVANÇADO(S): " + string.Join(", ", advanced.Select(item => item.Label)) +
              ". Leia os avisos na lista antes de continuar.";
        var answer = MessageBox.Show(this,
            $"Limpar {selectedFiles} arquivo(s) ({selectedBytes / 1024d / 1024d:F1} MB) nas categorias selecionadas?\n\n" +
            $"Essa exclusão é permanente e não é restaurada ao encerrar uma sessão de jogo.{advancedLine}\n\nDeseja continuar?",
            "Confirmar limpeza permanente", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        SetBusy(true, "Removendo arquivos selecionados...");
        try
        {
            var result = await CleanupActionService.RunAsync(_cleanupScan,
                selected.Select(item => item.Label).ToArray());
            CleanupDetails.Text = result.Summary +
                "\n\nA limpeza foi concluída e registrada como permanente. Ela não será desfeita ao encerrar uma sessão.";
            CleanupList.ItemsSource = null;
            CleanButton.IsEnabled = false;
            _cleanupScan = null;
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Falha durante a limpeza: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async void ScanDuplicates_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var folder = DuplicateFolder.Text.Trim().Trim('"');
        if (!Directory.Exists(folder))
        {
            MessageBox.Show(this, "Pasta inválida: " + folder, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true, "Varrendo duplicados por tamanho e hash...");
        try
        {
            _duplicateRoot = folder;
            _duplicateScan = await DuplicateService.ScanAsync(folder);
            QuarantineButton.IsEnabled = _duplicateScan.DuplicateCount > 0;
            DuplicateDetails.Text = DescribeScan(_duplicateScan);
        }
        catch (Exception ex)
        {
            _duplicateScan = null;
            QuarantineButton.IsEnabled = false;
            DuplicateDetails.Text = "Falha ao varrer duplicados: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void QuarantineDuplicates_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _duplicateScan is null) return;
        var answer = MessageBox.Show(this,
            $"Mover {_duplicateScan.DuplicateCount} cópia(s) ({_duplicateScan.ReclaimableBytes / 1024d / 1024d:F1} MB) para a quarentena?\n\n" +
            "Nada é apagado. O espaço só é liberado ao esvaziar a quarentena, e os arquivos podem ser restaurados.",
            "Mover para quarentena", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Movendo cópias para a quarentena...");
        try
        {
            var batch = await DuplicateService.QuarantineAsync(_duplicateScan, _duplicateRoot);
            DuplicateDetails.Text =
                $"{batch.Manifest.Items.Count} arquivo(s) movidos para a quarentena.\n{batch.Directory}\n\n" +
                "Use \"Restaurar quarentena\" para devolver ou \"Esvaziar quarentena\" para liberar o espaço.";
            _duplicateScan = null;
            QuarantineButton.IsEnabled = false;
        }
        catch (Exception ex)
        {
            DuplicateDetails.Text = "Falha ao mover para a quarentena: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void RestoreQuarantine_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Lendo a quarentena...");
        try
        {
            var batches = await DuplicateService.ListBatchesAsync();
            if (batches.Count == 0) { DuplicateDetails.Text = "Quarentena vazia."; return; }
            var total = batches.Sum(batch => batch.Manifest.Items.Count);
            var answer = MessageBox.Show(this,
                $"Restaurar {total} arquivo(s) de {batches.Count} lote(s) de quarentena?\n\n" +
                "Arquivos cujo caminho original já existe não são sobrescritos.",
                "Restaurar quarentena", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            var restored = 0;
            foreach (var batch in batches) restored += await DuplicateService.RestoreAsync(batch);
            DuplicateDetails.Text = $"{restored} arquivo(s) restaurados para os caminhos originais.";
        }
        catch (Exception ex)
        {
            DuplicateDetails.Text = "Falha ao restaurar a quarentena: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void PurgeQuarantine_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Lendo a quarentena...");
        try
        {
            var batches = await DuplicateService.ListBatchesAsync();
            if (batches.Count == 0) { DuplicateDetails.Text = "Quarentena vazia."; return; }
            var total = batches.Sum(batch => batch.Manifest.Items.Count);
            var bytes = batches.Sum(batch => batch.TotalBytes);
            var answer = MessageBox.Show(this,
                $"APAGAR PERMANENTEMENTE {total} arquivo(s) ({bytes / 1024d / 1024d:F1} MB) da quarentena?\n\nNão há recuperação.",
                "Esvaziar quarentena", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes) return;

            foreach (var batch in batches) await DuplicateService.PurgeAsync(batch);
            DuplicateDetails.Text =
                $"Quarentena esvaziada: {total} arquivo(s), {bytes / 1024d / 1024d:F1} MB liberados.";
        }
        catch (Exception ex)
        {
            DuplicateDetails.Text = "Falha ao esvaziar a quarentena: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private static string DescribeScan(DuplicateScan scan)
    {
        if (scan.Groups.Count == 0) return "Nenhum duplicado encontrado.";

        var lines = new List<string> { scan.Summary, "" };
        foreach (var group in scan.Groups.Take(8))
        {
            lines.Add($"[{group.Size / 1024d / 1024d:F1} MB] manter: {group.Keep}");
            foreach (var duplicate in group.Duplicates.Take(4)) lines.Add("    mover: " + duplicate);
            if (group.Duplicates.Count > 4) lines.Add($"    ... +{group.Duplicates.Count - 4} cópia(s)");
        }
        if (scan.Groups.Count > 8) lines.Add($"... +{scan.Groups.Count - 8} grupo(s)");
        return string.Join("\n", lines);
    }

    private async void MaintenanceScan_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Analisando manutenção do sistema...");
        try
        {
            var scans = await new SystemMaintenanceService().ScanAllAsync();
            _maintenanceScans = scans.ToDictionary(scan => scan.Id);
            MaintenanceList.ItemsSource = scans.Select(scan => new MaintenanceItem(scan)).ToArray();
            MaintenanceDetails.Text = "Análise concluída. Nada foi alterado.";
        }
        catch (Exception ex)
        {
            MaintenanceDetails.Text = "Falha ao analisar: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void RunMaintenance_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button button || button.Tag is not string id) return;
        if (!_maintenanceScans.TryGetValue(id, out var scan)) return;

        var irreversible = scan.Risk == MaintenanceRisk.Irreversible;
        var answer = MessageBox.Show(this,
            scan.Name + "\n\n" + scan.Description + "\n\n" +
            (irreversible ? "ATENÇÃO: esta ação é IRREVERSÍVEL. " : "Esta ação pode ser alternada de volta. ") +
            scan.Warning + "\n\nDeseja continuar?",
            "Confirmar manutenção", MessageBoxButton.YesNo,
            irreversible ? MessageBoxImage.Warning : MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Executando: " + scan.Name + "...");
        try
        {
            var result = await new SystemMaintenanceService()
                .ExecuteAsync(id, new MaintenanceOptions(ResetBaseCheck.IsChecked == true));
            MessageBox.Show(this, result.Message, "Lunyx", MessageBoxButton.OK,
                result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            MaintenanceDetails.Text = result.Message;
            await RefreshHistoryAsync();

            var scans = await new SystemMaintenanceService().ScanAllAsync();
            _maintenanceScans = scans.ToDictionary(item => item.Id);
            MaintenanceList.ItemsSource = scans.Select(item => new MaintenanceItem(item)).ToArray();
        }
        catch (Exception ex)
        {
            MaintenanceDetails.Text = "Falha ao executar: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private PrivacyTweakItem[] SelectedPrivacy() =>
        (PrivacyList.ItemsSource as IEnumerable<PrivacyTweakItem> ?? Array.Empty<PrivacyTweakItem>())
        .Where(item => item.IsSelected).ToArray();

    private async void ApplyPrivacy_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var selected = SelectedPrivacy();
        if (selected.Length == 0)
        {
            MessageBox.Show(this, "Marque ao menos um item para aplicar.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var previews = new List<string>();
        var executors = ExecutorRegistry.CreateDefault();
        foreach (var item in selected)
        {
            try
            {
                previews.Add("• " + (await executors[item.Option.Tweak.Kind]
                    .PreviewAsync(item.Option.Tweak)).DisplayLine);
            }
            catch (Exception ex)
            {
                previews.Add($"• {item.Name}: erro na prévia ({ex.Message})");
            }
        }

        var answer = MessageBox.Show(this,
            "Prévia (atual → desejado):\n\n" + string.Join("\n", previews.Take(30)) +
            (previews.Count > 30 ? "\n..." : "") +
            "\n\nCada valor original será salvo em backup. Aplicar?",
            "Aplicar serviços e telemetria", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Aplicando ajustes de serviços e telemetria...");
        try
        {
            var entries = new List<ChangeEntry>();
            var failures = new List<string>();
            foreach (var item in selected)
            {
                try
                {
                    var entry = await executors[item.Option.Tweak.Kind].ApplyAsync(item.Option.Tweak, "");
                    await ChangeLedger.AddAsync(entry);
                    entries.Add(entry);
                }
                catch (Exception ex)
                {
                    // Um item com backup quebrado não pode impedir os seguintes.
                    AppLog.Error($"Falha ao aplicar {item.Name}", ex);
                    failures.Add($"• {item.Name}: {ex.Message}");
                }
            }

            PrivacyDetails.Text =
                $"{entries.Count(entry => entry.State == ChangeStatus.Verified)} aplicado(s), " +
                $"{entries.Count(entry => entry.State == ChangeStatus.Failed)} falha(s).\n" +
                string.Join("\n", entries.Select(entry =>
                    $"• {entry.Action}: {entry.StateLabel}" +
                    (string.IsNullOrEmpty(entry.Error) ? "" : " - " + entry.Error))) +
                (failures.Count == 0 ? "" : "\nNão aplicados:\n" + string.Join("\n", failures));
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            PrivacyDetails.Text = "Falha ao aplicar: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void RestorePrivacy_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var entries = (await ChangeLedger.ReadAsync())
            .Where(entry => (entry.TweakId.StartsWith("privacy.", StringComparison.Ordinal)
                             || entry.Category == PrivacyCatalog.Category) && entry.CanRestore)
            .OrderByDescending(entry => entry.CreatedAt)
            .ToArray();
        if (entries.Length == 0)
        {
            PrivacyDetails.Text = "Nada para restaurar neste painel.";
            return;
        }

        var answer = MessageBox.Show(this,
            $"Restaurar {entries.Length} ajuste(s) de serviços/telemetria ao estado original?\n\n" +
            "Conflitos não são sobrescritos.",
            "Restaurar painel", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Restaurando serviços e telemetria...");
        try
        {
            var restored = 0;
            var pending = 0;
            foreach (var entry in entries)
            {
                var result = await new RestoreService().RestoreAsync(entry.Id);
                if (result.Success) restored++; else pending++;
            }
            PrivacyDetails.Text = $"{restored} restaurado(s), {pending} pendente(s). Veja o histórico.";
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            PrivacyDetails.Text = "Falha ao restaurar: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void RefreshNetwork_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Lendo estado da rede...");
        try
        {
            var tcp = await ProcessRunner.RunAsync("netsh.exe", new[] { "int", "tcp", "show", "global" });
            NetworkDetails.Text =
                "Interfaces ativas com gateway:\n" + NetworkTweaks.DescribeActiveInterfaces() +
                "\n\nEstado global do TCP:\n" + (tcp.Output + tcp.Error).Trim();
        }
        catch (Exception ex)
        {
            NetworkDetails.Text = "Falha ao ler a rede: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private void StartWatch_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var path = GameExecutable.Text.Trim();
        if (!File.Exists(path))
        {
            MessageBox.Show(this, "Escolha um executável válido antes de monitorar.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _watchedTweaks = (SessionTweaksList.ItemsSource as IEnumerable<SessionTweakItem>
                          ?? Array.Empty<SessionTweakItem>())
            .Where(item => item.IsSelected).Select(item => item.Tweak).ToArray();
        if (_watchedTweaks.Length == 0)
        {
            MessageBox.Show(this, "Marque ao menos um ajuste de sessão antes de monitorar.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _gameWatcher?.Dispose();
        _gameWatcher = new GameWatcher(new SystemGameProcessProvider());
        _gameWatcher.GameStarted += OnGameStartedAsync;
        _gameWatcher.GameStopped += OnGameStoppedAsync;
        _gameWatcher.Start(path);

        StartWatchButton.IsEnabled = false;
        StopWatchButton.IsEnabled = true;
        WatchStatus.Text = $"Monitorando {Path.GetFileName(path)} a cada 5 s. A sessão inicia quando o jogo abrir.";
    }

    private void StopWatch_Click(object sender, RoutedEventArgs e)
    {
        _gameWatcher?.Dispose();
        _gameWatcher = null;
        StartWatchButton.IsEnabled = true;
        StopWatchButton.IsEnabled = false;
        WatchStatus.Text = "Monitoramento parado. Se houver sessão automática ativa, encerre em \"Encerrar e restaurar\".";
    }

    private async Task OnGameStartedAsync(GameProcess game)
    {
        await _autoGate.WaitAsync();
        try
        {
            await Dispatcher.InvokeAsync(() =>
                WatchStatus.Text = $"Jogo detectado: {game.Name} (PID {game.Id}). Preparando a sessão...");

            var recovery = await RecoveryService.InspectAsync();
            var sessionEntries = Array.Empty<ChangeEntry>();
            if (!recovery.HasPending)
            {
                var session = await new GamingSessionService().StartAsync(_watchedTweaks);
                sessionEntries = session.Entries.ToArray();
                if (sessionEntries.Any(entry => entry.NeedsRestore))
                    _autoSessionId = sessionEntries.FirstOrDefault()?.SessionId;
                await Dispatcher.InvokeAsync(() => WatchStatus.Text = "Sessão automática: " + session.Message);
            }
            else
            {
                await Dispatcher.InvokeAsync(() => WatchStatus.Text =
                    "Já existe sessão pendente; a prioridade será ajustada, mas a sessão não será iniciada.");
            }

            var priorityTweak = new TweakDefinition("auto.priority." + game.Id,
                "Prioridade alta: " + game.Name, "Jogos",
                "Prioridade de CPU elevada e tentativa de I/O alta enquanto o jogo roda (I/O pode exigir administrador).",
                ChangeKind.ProcessPriority, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
                new ProcessPriorityTweakPayload(game.Id, game.Name));
            var entry = await new ProcessPriorityExecutor()
                .ApplyAsync(priorityTweak, sessionEntries.FirstOrDefault()?.SessionId ?? "");
            await ChangeLedger.AddAsync(entry);
            if (entry.NeedsRestore) _autoPriorityEntries.Add(entry.Id);

            await Dispatcher.InvokeAsync(() =>
            {
                WatchStatus.Text += $"\nPrioridade: {entry.StateLabel}" +
                                     (string.IsNullOrEmpty(entry.Error) ? "" : " - " + entry.Error);
                _ = RefreshSessionUiAsync();
                _ = RefreshHistoryAsync();
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha na sessão automática", ex);
            await Dispatcher.InvokeAsync(() => WatchStatus.Text = "Falha na automação: " + ex.Message);
        }
        finally { _autoGate.Release(); }
    }

    private async Task OnGameStoppedAsync(GameProcess game)
    {
        await _autoGate.WaitAsync();
        try
        {
            await Dispatcher.InvokeAsync(() => WatchStatus.Text = $"Jogo encerrado: {game.Name}. Restaurando...");

            if (_autoPriorityEntries.Count > 0)
            {
                var messages = new List<string>();
                foreach (var priorityId in _autoPriorityEntries.ToArray())
                {
                    var result = await new RestoreService().RestoreAsync(priorityId);
                    messages.Add(result.Message);
                }
                _autoPriorityEntries.Clear();
                await Dispatcher.InvokeAsync(() =>
                    WatchStatus.Text += "\nPrioridade: " + string.Join(" | ", messages));
            }

            if (_autoSessionId is not null)
            {
                var end = await new GamingSessionService().EndAsync();
                _autoSessionId = null;
                await Dispatcher.InvokeAsync(() => WatchStatus.Text += "\nSessão encerrada: " + end.Message);
            }

            await Dispatcher.InvokeAsync(() =>
            {
                _ = RefreshSessionUiAsync();
                _ = RefreshHistoryAsync();
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha ao encerrar a sessão automática", ex);
            await Dispatcher.InvokeAsync(() => WatchStatus.Text = "Falha ao restaurar a automação: " + ex.Message);
        }
        finally { _autoGate.Release(); }
    }

    private async void EnableHags_Click(object sender, RoutedEventArgs e) => await ApplyHagsAsync(true);
    private async void DisableHags_Click(object sender, RoutedEventArgs e) => await ApplyHagsAsync(false);

    private async Task ApplyHagsAsync(bool enable)
    {
        if (_isBusy) return;
        var answer = MessageBox.Show(this,
            (enable ? "Ativar" : "Desativar") + " HAGS?\n\n" +
            "Requer reinício. O valor atual será salvo em backup e a alteração pode ser restaurada no histórico.",
            "HAGS", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Ajustando HAGS...");
        try
        {
            var entry = await new RegistryValueExecutor().ApplyAsync(GraphicsService.BuildHagsTweak(enable), "");
            await ChangeLedger.AddAsync(entry);
            HagsStatus.Text = "Estado atual: " + GraphicsService.DescribeHags();
            HagsDetails.Text = $"{(enable ? "Ativação" : "Desativação")} de HAGS: {entry.StateLabel}" +
                (string.IsNullOrEmpty(entry.Error) ? ". Reinicie para aplicar." : " - " + entry.Error);
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            HagsDetails.Text = "Falha ao ajustar HAGS: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void ApplyVisualEffects_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var answer = MessageBox.Show(this,
            "Aplicar efeitos visuais de melhor desempenho?\n\n" +
            "Animações e transparência serão desligadas. Tudo fica reversível no histórico.",
            "Efeitos visuais", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Aplicando efeitos visuais...");
        try
        {
            var executor = new RegistryValueExecutor();
            var entries = new List<ChangeEntry>();
            var failures = new List<string>();
            foreach (var tweak in VisualEffectsService.BuildPerformanceTweaks())
            {
                try
                {
                    var entry = await executor.ApplyAsync(tweak, "");
                    await ChangeLedger.AddAsync(entry);
                    entries.Add(entry);
                }
                catch (Exception ex)
                {
                    AppLog.Error($"Falha ao aplicar {tweak.Name}", ex);
                    failures.Add($"• {tweak.Name}: {ex.Message}");
                }
            }
            VisualEffectsDetails.Text =
                $"{entries.Count(entry => entry.State == ChangeStatus.Verified)} aplicado(s), " +
                $"{entries.Count(entry => entry.State == ChangeStatus.Failed)} falha(s). " +
                "Reinicie o Explorer para ver o efeito." +
                (failures.Count == 0 ? "" : "\nNão aplicados:\n" + string.Join("\n", failures));
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            VisualEffectsDetails.Text = "Falha ao aplicar efeitos: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void RestoreVisualEffects_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var entries = (await ChangeLedger.ReadAsync())
            .Where(entry => entry.Category == VisualEffectsService.Category && entry.CanRestore)
            .OrderByDescending(entry => entry.CreatedAt).ToArray();
        if (entries.Length == 0)
        {
            VisualEffectsDetails.Text = "Nada para restaurar.";
            return;
        }

        var answer = MessageBox.Show(this,
            $"Restaurar {entries.Length} efeito(s) visual(is) ao estado original?",
            "Restaurar efeitos", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Restaurando efeitos visuais...");
        try
        {
            var restored = 0;
            var pending = 0;
            foreach (var entry in entries)
            {
                var result = await new RestoreService().RestoreAsync(entry.Id);
                if (result.Success) restored++; else pending++;
            }
            VisualEffectsDetails.Text = $"{restored} restaurado(s), {pending} pendente(s). Reinicie o Explorer.";
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            VisualEffectsDetails.Text = "Falha ao restaurar efeitos: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private void ScanStartup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var entries = StartupService.ReadRunEntries();
            StartupList.ItemsSource = entries
                .Select(entry => new StartupItem(entry, ElevationService.IsElevated)).ToArray();
            var folderFiles = StartupService.ReadStartupFolderFiles();
            StartupDetails.Text = $"{entries.Count} entrada(s) no registro. Desmarque o que quiser desativar." +
                (folderFiles.Count > 0
                    ? "\n\nNa pasta Inicializar (não alterado aqui):\n• " +
                      string.Join("\n• ", folderFiles.Select(Path.GetFileName))
                    : "");
        }
        catch (Exception ex)
        {
            StartupDetails.Text = "Falha ao analisar a inicialização: " + ex.Message;
        }
    }

    private async void DisableStartup_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var items = (StartupList.ItemsSource as IEnumerable<StartupItem> ?? Array.Empty<StartupItem>())
            .Where(item => !item.IsSelected).ToArray();
        if (items.Length == 0)
        {
            MessageBox.Show(this, "Desmarque ao menos um item para desativar.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(this,
            "Desativar da inicialização:\n\n• " + string.Join("\n• ", items.Select(item => item.Name)) +
            "\n\nCada valor removido tem backup e pode ser restaurado no histórico. Continuar?",
            "Desativar inicialização", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Desativando entradas de inicialização...");
        try
        {
            var executor = new RegistryValueExecutor();
            var entries = new List<ChangeEntry>();
            foreach (var item in items)
            {
                var entry = await executor.ApplyAsync(StartupService.BuildDisableTweak(item.Entry), "");
                await ChangeLedger.AddAsync(entry);
                entries.Add(entry);
            }
            StartupDetails.Text =
                $"{entries.Count(entry => entry.State == ChangeStatus.Verified)} desativado(s), " +
                $"{entries.Count(entry => entry.State == ChangeStatus.Failed)} falha(s).";
            await RefreshHistoryAsync();
            ScanStartup_Click(this, new RoutedEventArgs());
        }
        catch (Exception ex)
        {
            StartupDetails.Text = "Falha ao desativar: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void RunBenchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkRunning || _isBusy) return;
        var presentMon = PresentMonPath.Text.Trim();
        var process = BenchmarkProcess.Text.Trim();
        if (!File.Exists(presentMon))
        {
            BenchmarkDetails.Text = "Informe o caminho do PresentMon.exe. Ele não é baixado automaticamente.";
            return;
        }
        if (string.IsNullOrWhiteSpace(process))
        {
            BenchmarkDetails.Text = "Informe o processo do jogo, sem .exe.";
            return;
        }

        _benchmarkRunning = true;
        RunBenchmarkButton.IsEnabled = false;
        SetBusy(true, "Medindo 60 s de frametime...");
        try
        {
            var result = await BenchmarkService.RunAsync(presentMon, process, TimeSpan.FromSeconds(60));
            await BenchmarkService.AddRecordAsync(result, process);
            BenchmarkDetails.Text = result.Summary;
        }
        catch (Exception ex)
        {
            BenchmarkDetails.Text = "Falha no benchmark: " + ex.Message;
        }
        finally
        {
            _benchmarkRunning = false;
            RunBenchmarkButton.IsEnabled = true;
            SetBusy(false);
        }
    }

    private async void RunABBenchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkRunning || _isBusy) return;
        var presentMon = PresentMonPath.Text.Trim();
        var process = BenchmarkProcess.Text.Trim();
        if (!File.Exists(presentMon))
        {
            BenchmarkDetails.Text = "Informe o caminho do PresentMon.exe. Ele não é baixado automaticamente.";
            return;
        }
        if (string.IsNullOrWhiteSpace(process))
        {
            BenchmarkDetails.Text = "Informe o processo do jogo, sem .exe.";
            return;
        }

        var selectedTweaks = (SessionTweaksList.ItemsSource as IEnumerable<SessionTweakItem>
                              ?? Array.Empty<SessionTweakItem>())
            .Where(item => item.IsSelected).Select(item => item.Tweak).ToArray();
        if (selectedTweaks.Length == 0)
        {
            BenchmarkDetails.Text = "Marque ao menos um ajuste de sessão para o teste A/B.";
            return;
        }

        var recovery = await RecoveryService.InspectAsync();
        if (recovery.HasPending)
        {
            BenchmarkDetails.Text = "Já existe sessão pendente. Encerre e restaure antes do A/B, para não misturar as medições.";
            return;
        }

        _benchmarkRunning = true;
        RunBenchmarkButton.IsEnabled = false;
        RunABBenchmarkButton.IsEnabled = false;
        SetBusy(true, "A/B: 30 s sem sessão, depois 30 s com sessão. Mantenha o jogo na mesma cena...");
        try
        {
            var comparison = await BenchmarkService.RunComparisonAsync(
                presentMon, process, selectedTweaks, TimeSpan.FromSeconds(30));
            await BenchmarkService.AddRecordAsync(comparison.Baseline, process + " (A/B sem sessão)");
            await BenchmarkService.AddRecordAsync(comparison.WithSession, process + " (A/B com sessão)");
            BenchmarkDetails.Text = comparison.Summary +
                "\n\n" + comparison.SessionMessage +
                "\nA sessão foi encerrada e restaurada ao final do teste B.";
            await RefreshSessionUiAsync();
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            BenchmarkDetails.Text = "Falha no A/B: " + ex.Message +
                "\nSe a sessão tiver sido aberta, ela é encerrada no próprio fluxo; confira o histórico.";
        }
        finally
        {
            _benchmarkRunning = false;
            RunBenchmarkButton.IsEnabled = true;
            RunABBenchmarkButton.IsEnabled = true;
            SetBusy(false);
        }
    }

    private async void RefreshBenchmarkHistory_Click(object sender, RoutedEventArgs e) =>
        await RefreshBenchmarkHistoryAsync();

    private async Task RefreshBenchmarkHistoryAsync()
    {
        try
        {
            var records = await BenchmarkService.ListRecordsAsync();
            BenchmarkDetails.Text = records.Count == 0
                ? "Nenhuma medição registrada."
                : "Últimas medições:\n" +
                  string.Join("\n", records.TakeLast(5).Reverse().Select(record => record.DisplayLine));
        }
        catch (Exception ex)
        {
            BenchmarkDetails.Text = "Falha ao ler o histórico de benchmark: " + ex.Message;
        }
    }

    private void RefreshProcesses_Click(object sender, RoutedEventArgs e)
    {
        var processes = Process.GetProcesses();
        try
        {
            var lines = processes
                .Select(p => { try { return (Name: p.ProcessName, Memory: p.WorkingSet64, Id: p.Id); } catch { return (Name: "", Memory: 0L, Id: 0); } })
                .Where(p => p.Id > 0).OrderByDescending(p => p.Memory).Take(18)
                .Select(p => $"{p.Name}  |  PID {p.Id}  |  {p.Memory / 1024d / 1024d:F0} MB");
            ProcessDetails.Text = string.Join("\n", lines) +
                "\n\nEsta visualização é somente leitura. Nenhum processo foi encerrado ou alterado.";
        }
        catch (Exception ex) { ProcessDetails.Text = "Não foi possível listar os processos: " + ex.Message; }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    // ---------------------------------------------------------------- sessão de jogo

    private void SessionPreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        // Durante o InitializeComponent o handler dispara antes dos campos existirem.
        if (SessionTweaksList is null || SessionPresetDescription is null) return;
        var items = SessionTweaksList.ItemsSource as IEnumerable<SessionTweakItem>;
        if (items is null) return;
        var preset = (SessionPreset)Math.Max(0, SessionPresetPicker.SelectedIndex);
        foreach (var item in items)
            item.IsSelected = SessionPresets.Includes(preset, item.Tweak.Id);
        SessionPresetDescription.Text = SessionPresets.Description(preset) +
            " Desmarcar manualmente continua mandando.";
        SessionTweaksList.Items.Refresh();
    }

    private async void StartSession_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        var selectedTweaks = (SessionTweaksList.ItemsSource as IEnumerable<SessionTweakItem>
                              ?? Array.Empty<SessionTweakItem>())
            .Where(item => item.IsSelected).Select(item => item.Tweak).ToArray();
        if (selectedTweaks.Length == 0)
        {
            MessageBox.Show(this, "Marque ao menos um ajuste para iniciar a sessão.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        IReadOnlyList<TweakPreview> previews;
        try { previews = await PreviewSessionAsync(selectedTweaks); }
        catch (Exception ex) { previews = new[] { new TweakPreview("", "Prévia", "", "erro", ex.Message) }; }
        var categoryById = new Dictionary<string, string>();
        foreach (var tweak in selectedTweaks)
            if (!categoryById.ContainsKey(tweak.Id)) categoryById[tweak.Id] = tweak.Category;
        var categoryOrder = new List<string>();
        var linesByCategory = new Dictionary<string, List<string>>();
        foreach (var preview in previews)
        {
            var category = categoryById.TryGetValue(preview.TweakId, out var found) ? found : "Outros";
            if (!linesByCategory.TryGetValue(category, out var lines))
            {
                lines = new List<string>();
                linesByCategory[category] = lines;
                categoryOrder.Add(category);
            }
            lines.Add("• " + preview.DisplayLine);
        }
        var groupedLines = new List<string> { "Prévia dos ajustes (valor atual → desejado):" };
        foreach (var category in categoryOrder)
        {
            groupedLines.Add("");
            groupedLines.Add(category + ":");
            groupedLines.AddRange(linesByCategory[category]);
        }
        groupedLines.Add("");
        groupedLines.Add("Cada valor original será salvo em backup antes da alteração.");
        var previewText = string.Join("\n", groupedLines);

        if (!ShowPreviewDialog("Iniciar modo jogo", previewText)) return;

        SetBusy(true, "Iniciando sessão e gravando backups...");
        try
        {
            var result = await new GamingSessionService().StartAsync(selectedTweaks);
            MessageBox.Show(this, result.Message, "Lunyx", MessageBoxButton.OK,
                result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            await RefreshSessionUiAsync();
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha ao iniciar sessão", ex);
            MessageBox.Show(this, "Falha ao iniciar a sessão: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); await RefreshSessionUiAsync(); }
    }

    private bool ShowPreviewDialog(string title, string text)
    {
        var window = new Window
        {
            Title = title,
            Owner = this,
            Width = 600,
            Height = 420,
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0F, 0x16)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF5)),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var panel = new DockPanel { Margin = new Thickness(18) };
        var textBox = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x22)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF5)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x22, 0x30, 0x44)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            FontSize = 13,
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x72, 0xE0, 0xC1))
        };
        panel.Children.Add(textBox);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var cancelButton = new Button { Content = "Cancelar" };
        ApplyButtonStyle(cancelButton, "SecondaryButton");
        cancelButton.Click += (_, _) => window.DialogResult = false;
        var startButton = new Button { Content = "Iniciar modo jogo", Margin = new Thickness(10, 0, 0, 0) };
        ApplyButtonStyle(startButton, "ActionButton");
        startButton.Click += (_, _) => window.DialogResult = true;
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(startButton);
        panel.Children.Add(buttons);
        window.Content = panel;
        return window.ShowDialog() == true;
    }

    private static async Task<IReadOnlyList<TweakPreview>> PreviewSessionAsync(
        IReadOnlyList<TweakDefinition> tweaks, CancellationToken cancellationToken = default)
    {
        var executors = ExecutorRegistry.CreateDefault();
        var previews = new List<TweakPreview>();
        foreach (var tweak in tweaks)
        {
            if (!executors.TryGetValue(tweak.Kind, out var executor)) continue;
            try { previews.Add(await executor.PreviewAsync(tweak, cancellationToken)); }
            catch (Exception ex) { previews.Add(new TweakPreview(tweak.Id, tweak.Name, "", "erro", ex.Message)); }
        }
        return previews;
    }

    private async void EndSession_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var answer = MessageBox.Show(this,
            "Encerrar a sessão e restaurar os ajustes temporários ao estado original?\n\nCada valor será restaurado a partir do backup verificado.",
            "Encerrar Gaming Session", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Restaurando ajustes da sessão...");
        try
        {
            var result = await new GamingSessionService().EndAsync();
            _autoSessionId = null;
            if (result.Success) _autoPriorityEntries.Clear();
            MessageBox.Show(this, result.Message, "Lunyx", MessageBoxButton.OK,
                result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            await RefreshSessionUiAsync();
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha ao encerrar sessão", ex);
            MessageBox.Show(this, "Falha ao encerrar a sessão: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); await RefreshSessionUiAsync(); }
    }

    private void PickGameExecutable_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolha o executável do jogo",
            Filter = "Executável (*.exe)|*.exe|Todos os arquivos (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            GameExecutable.Text = dialog.FileName;
            BenchmarkProcess.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
        }
    }

    private async void DiscoverGames_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Procurando jogos instalados (Steam, Epic, GOG)...");
        try
        {
            var games = await Task.Run(() => GameDiscoveryService.Discover());
            _discoveredGames.Clear();
            _discoveredGames.AddRange(games);
            GameDiscoveryList.ItemsSource = games.Select(game => game.DisplayLine).ToArray();
            GameProfileDetails.Text = games.Count == 0
                ? "Nenhum jogo detectado em Steam/Epic/GOG. Use \"Escolher .exe\" para informar o caminho manualmente."
                : $"{games.Count} jogo(s) detectado(s). Escolha um na lista para preencher executável e processo do benchmark.";
        }
        catch (Exception ex)
        {
            GameProfileDetails.Text = "Falha ao detectar jogos: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private void GameDiscovery_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GameExecutable is null || BenchmarkProcess is null || GameProfileDetails is null) return;
        var index = GameDiscoveryList.SelectedIndex;
        if (index < 0 || index >= _discoveredGames.Count) return;
        var game = _discoveredGames[index];
        GameExecutable.Text = game.ExecutablePath;
        BenchmarkProcess.Text = Path.GetFileNameWithoutExtension(game.ExecutablePath);
        GameProfileDetails.Text = $"Selecionado: {game.Name} ({game.Source}).\n{game.ExecutablePath}";
    }

    private async void ApplyGameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var path = GameExecutable.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show(this, "Informe o caminho completo do executável do jogo.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true, "Aplicando perfil ao jogo...");
        try
        {
            var profile = GameProfileService.Build(path, HighDpiCheck.IsChecked == true);
            var executors = ExecutorRegistry.CreateDefault();
            var entries = new List<ChangeEntry>();
            foreach (var tweak in profile.Tweaks)
            {
                var entry = await executors[tweak.Kind].ApplyAsync(tweak, "");
                await ChangeLedger.AddAsync(entry);
                entries.Add(entry);
            }

            GameProfileDetails.Text = "Perfil aplicado para " + profile.Executable + ":\n" +
                string.Join("\n", entries.Select(entry =>
                    $"• {entry.Action}: {entry.StateLabel}" +
                    (string.IsNullOrEmpty(entry.Error) ? "" : " - " + entry.Error))) +
                "\n\nO fullscreen exclusivo vale no próximo início do jogo; HIGHDPIAWARE após relogin. " +
                "Restaure individualmente pelo histórico se quiser desfazer.";
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            GameProfileDetails.Text = "Falha ao aplicar o perfil: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async Task RefreshSessionUiAsync()
    {
        try
        {
            var state = await RecoveryService.InspectAsync();
            StartSessionButton.IsEnabled = !state.HasPending && !_isBusy;
            EndSessionButton.IsEnabled = state.HasPending && !_isBusy;
            SessionStatus.Text = state.HasPending
                ? state.Summary + " Use \"Encerrar e restaurar\"."
                : "Nenhuma sessão aberta.";

            var latest = state.Entries.Take(12)
                .Select(entry => $"{entry.Action}: {entry.StateLabel}")
                .ToArray();
            SessionEntriesDetails.Text = latest.Length == 0
                ? "Nenhum ajuste temporário registrado."
                : "Últimos ajustes temporários:\n• " + string.Join("\n• ", latest);
        }
        catch (Exception ex)
        {
            SessionStatus.Text = "Não foi possível ler o estado da sessão: " + ex.Message;
        }
    }

    private async Task CheckRecoveryAsync()
    {
        try
        {
            var state = await RecoveryService.InspectAsync();
            if (!state.HasPending) return;

            var answer = MessageBox.Show(this,
                $"Há ajustes temporários de uma sessão anterior que não foi encerrada.\n\n{state.Summary}\n\nDeseja restaurar agora?",
                "Lunyx - recuperação de sessão", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);

            if (answer == MessageBoxResult.Yes)
            {
                SetBusy(true, "Restaurando ajustes da sessão anterior...");
                var result = await new GamingSessionService().EndAsync();
                MessageBox.Show(this, result.Message, "Lunyx", MessageBoxButton.OK,
                    result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
                await RefreshSessionUiAsync();
                await RefreshHistoryAsync();
            }
            else if (answer == MessageBoxResult.No)
            {
                ShowPage("history", "TRANSPARÊNCIA", "Resultados e restauração.",
                    "Ajustes temporários pendentes. Restaure individualmente quando quiser.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha na recuperação de sessão", ex);
        }
        finally { SetBusy(false); await RefreshSessionUiAsync(); }
    }

    private void RefreshElevationUi()
    {
        var visibility = ElevationService.IsElevated ? Visibility.Collapsed : Visibility.Visible;
        ElevateButton.Visibility = visibility;
        MaintenanceElevateButton.Visibility = visibility;
        PrivacyElevateButton.Visibility = visibility;
        EnableHagsButton.IsEnabled = ElevationService.IsElevated;
        DisableHagsButton.IsEnabled = ElevationService.IsElevated;
    }

    private void Elevate_Click(object sender, RoutedEventArgs e)
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path)) return;

        var app = Application.Current as App;
        // O novo processo precisa adquirir o mutex; soltamos antes de lançar.
        app?.ReleaseSingleInstance();
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" });
            // Fecha sem o prompt de recuperação: os ajustes continuam válidos na nova instância.
            _allowClose = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            app?.ReacquireSingleInstance();
            MessageBox.Show(this, "Não foi possível reabrir como administrador: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        try
        {
            // Melhor esforço: devolve os ajustes temporários no desligamento/logoff.
            var finished = Task.Run(() => new GamingSessionService().EndAsync())
                .Wait(TimeSpan.FromSeconds(8));
            if (!finished)
                AppLog.Warn("Encerramento do Windows: a restauração não terminou em 8 s.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha ao restaurar sessão no encerramento do Windows", ex);
        }
    }

    // ---------------------------------------------------------------- histórico

    private async Task RefreshHistoryAsync()
    {
        try
        {
            var all = await ChangeLedger.ReadAsync();
            var filter = (HistoryFilter)Math.Max(0, HistoryFilter?.SelectedIndex ?? 0);
            var entries = HistoryFilterService.Apply(all, filter);

            var permanent = all.Count(x => x.Scope == ChangeScope.Permanent);
            var temporary = all.Count(x => x.Scope == ChangeScope.TemporarySession);
            var restorable = all.Count(x => x.CanRestore);
            var restored = all.Count(x => x.State == ChangeStatus.Restored);

            HistorySummary.Text = all.Count == 0
                ? "Nenhuma ação registrada ainda."
                : $"{all.Count} registro(s) · {permanent} permanente(s) · {temporary} temporária(s) · " +
                  $"{restorable} restaurável(is) · {restored} restaurada(s) · " +
                  $"filtro {HistoryFilterService.Label(filter)}: {entries.Count}";
            HistoryList.ItemsSource = entries.Select(entry => new HistoryItem(entry)).ToArray();
            HistoryFooter.Text =
                "A restauração é individual, com backup verificado e conferência antes/depois. " +
                "Limpezas de arquivos são irreversíveis e não podem ser recuperadas pelo Lunyx.";
        }
        catch (Exception ex)
        {
            HistorySummary.Text = "Não foi possível carregar o histórico local: " + ex.Message;
            HistoryList.ItemsSource = Array.Empty<HistoryItem>();
        }
    }

    private async void VerifyHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Verificando o estado do histórico...");
        try
        {
            var result = await new HistoryVerificationService().CheckAsync();
            if (result.Items.Count == 0)
            {
                HistoryCheckDetails.Text = "Nada para verificar: nenhuma entrada com backup e executor.";
                return;
            }

            var lines = result.Items.Take(20)
                .Select(item => (item.Ok ? "[OK] " : "[!!] ") + item.Action + ": " + item.Result);
            HistoryCheckDetails.Text =
                $"{result.OkCount} OK · {result.ChangedCount} divergente(s)\n" + string.Join("\n", lines) +
                (result.Items.Count > 20 ? "\n..." : "");
        }
        catch (Exception ex)
        {
            HistoryCheckDetails.Text = "Falha ao verificar: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar relatório do Lunyx",
            Filter = "HTML (*.html)|*.html",
            FileName = $"lunyx-relatorio-{DateTime.Now:yyyyMMdd-HHmmss}.html",
            InitialDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        if (dialog.ShowDialog(this) != true) return;

        SetBusy(true, "Gerando relatório...");
        try
        {
            var path = await ReportService.ExportAsync(dialog.FileName, _snapshot);
            MessageBox.Show(this, "Relatório exportado para:\n" + path, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Falha ao gerar relatório: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async void ExportBackups_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar backups do Lunyx",
            Filter = "ZIP (*.zip)|*.zip",
            FileName = $"lunyx-backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
            InitialDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        if (dialog.ShowDialog(this) != true) return;

        SetBusy(true, "Exportando backups...");
        try
        {
            var path = await BackupMaintenanceService.ExportAsync(dialog.FileName);
            MessageBox.Show(this, "Backups exportados para:\n" + path, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Falha ao exportar backups: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async void PruneBackups_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var answer = MessageBox.Show(this,
            "Remover backups de alterações já restauradas há mais de 30 dias?\n\n" +
            "O histórico permanece, mas essas entradas não poderão mais ser restauradas. A quarentena não é afetada.",
            "Limpar backups antigos", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Limpando backups antigos...");
        try
        {
            var result = await BackupMaintenanceService.PruneAsync(TimeSpan.FromDays(30));
            MessageBox.Show(this,
                $"{result.RemovedBackups} backup(s) removido(s), {result.FreedBytes / 1024d / 1024d:F1} MB liberados.",
                "Lunyx", MessageBoxButton.OK, MessageBoxImage.Information);
            await RefreshHistoryAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Falha ao limpar backups: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private async void RestoreEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button button || button.Tag is not Guid entryId) return;
        var answer = MessageBox.Show(this,
            "Restaurar esta alteração ao estado original?\n\nSomente o valor capturado no backup será restaurado. Se o estado atual tiver mudado por outro motivo, nada será sobrescrito.",
            "Restaurar alteração", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true, "Restaurando alteração...");
        try
        {
            var result = await new RestoreService().RestoreAsync(entryId);
            if (result.Conflict)
            {
                var force = MessageBox.Show(this,
                    result.Message + "\n\nDeseja forçar a restauração para o valor original do backup? Isso sobrescreve o valor atual.",
                    "Conflito de restauração", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (force == MessageBoxResult.Yes)
                    result = await new RestoreService().RestoreAsync(entryId, force: true);
            }

            MessageBox.Show(this, result.Message, "Lunyx", MessageBoxButton.OK,
                result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            await RefreshHistoryAsync();
            await RefreshSessionUiAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Falha ao restaurar: " + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); await RefreshSessionUiAsync(); }
    }

    // ---------------------------------------------------------------- helpers

    private void SetBusy(bool busy, string? message = null)
    {
        _isBusy = busy;
        if (busy && message != null) PageSubtitle.Text = message;
        Cursor = busy ? System.Windows.Input.Cursors.Wait : System.Windows.Input.Cursors.Arrow;
    }

    private static string Shorten(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";

    protected override void OnClosed(EventArgs e)
    {
        _gameWatcher?.Dispose();
        _gameWatcher = null;
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_allowClose || RenderMode) { base.OnClosing(e); return; }
        e.Cancel = true;
        if (_closingInProgress) return;
        _closingInProgress = true;
        _ = HandleCloseAsync();
    }

    private async Task HandleCloseAsync()
    {
        try
        {
            var state = await RecoveryService.InspectAsync();
            if (state.HasPending)
            {
                var answer = MessageBox.Show(this,
                    $"Existem ajustes temporários aplicados.\n\n{state.Summary}\n\n" +
                    "Sim = restaurar e sair\nNão = sair mantendo os ajustes (o próximo lançamento poderá restaurar)\nCancelar = voltar",
                    "Fechar Lunyx", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);

                if (answer == MessageBoxResult.Cancel)
                {
                    _closingInProgress = false;
                    return;
                }

                if (answer == MessageBoxResult.Yes)
                {
                    var result = await new GamingSessionService().EndAsync();
                    if (result.Entries.Any(entry => entry.State is not ChangeStatus.Restored))
                        MessageBox.Show(this,
                            result.Message + "\n\nAlguns ajustes não puderam ser restaurados e continuarão no histórico.",
                            "Lunyx", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha ao preparar o fechamento", ex);
        }

        _allowClose = true;
        Close();
    }

    // ---------------------------------------------------------------- smoke de interface

    public void RenderPagesTo(string directory)
    {
        Directory.CreateDirectory(directory);
        PopulateRenderSampleData();
        var pages = new (string Page, string Eyebrow, string Title, string Subtitle)[]
        {
            ("home", "CENTRAL DE CONTROLE", "Seu PC, sob controle.", "Entenda o estado do sistema antes de decidir o que otimizar."),
            ("analyze", "DIAGNÓSTICO", "Análise concluída.", "Dados coletados localmente. Nenhuma configuração foi alterada."),
            ("optimize", "OTIMIZAÇÃO SEGURA", "Remova apenas o que é descartável.", "Pré-visualize a limpeza antes de confirmar qualquer exclusão."),
            ("gaming", "MODO JOGO", "Jogue com o PC no modo certo.", "Ajustes temporários de jogo — tudo volta ao normal ao encerrar."),
            ("history", "TRANSPARÊNCIA", "Resultados e restauração.", "Histórico local, com separação entre ações permanentes e temporárias.")
        };

        foreach (var page in pages)
        {
            ShowPage(page.Page, page.Eyebrow, page.Title, page.Subtitle);
            UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            RenderCurrentPage(Path.Combine(directory, page.Page + ".png"));
            File.WriteAllText(Path.Combine(directory, page.Page + ".txt"), DumpVisibleText());
        }
    }

    private string DumpVisibleText()
    {
        var builder = new System.Text.StringBuilder();
        var element = (FrameworkElement)Content;
        Walk(element, builder);
        return builder.ToString();

        static void Walk(DependencyObject node, System.Text.StringBuilder builder)
        {
            if (node is TextBlock text && text.IsVisible && !string.IsNullOrWhiteSpace(text.Text))
                builder.AppendLine("TEXT " + text.Text.ReplaceLineEndings(" / "));
            if (node is Button button && button.IsVisible)
                builder.AppendLine("BUTTON " + button.Content);
            var children = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < children; i++) Walk(VisualTreeHelper.GetChild(node, i), builder);
        }
    }

    private void RenderCurrentPage(string path)
    {
        var element = (FrameworkElement)Content;
        element.UpdateLayout();
        var width = Math.Max(1, (int)Math.Round(element.ActualWidth));
        var height = Math.Max(1, (int)Math.Round(element.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private void PopulateRenderSampleData()
    {
        CpuMetric.Text = "AMD Ryzen 7 5800X";
        RamMetric.Text = "32 GB";
        RamSubMetric.Text = "18,4 GB disponíveis";
        DiskMetric.Text = "412 GB";
        DiskSubMetric.Text = "livres de 931 GB";
        CpuLoadMetric.Text = "12%";
        SystemSummary.Text =
            "Windows 10 Pro 22H2 (build 19045)\nCPU: AMD Ryzen 7 5800X — 16 processadores lógicos\nGPU: NVIDIA GeForce RTX 3070\nMemória: 18,4 GB disponíveis de 32,0 GB\nUnidade C: 412,0 GB livres de 931,0 GB\nInicialização: 14 entradas de execução detectadas\nPlano de energia: Ultimate Performance\nProcessos em execução: 186";
        NextAction.Text =
            "Revise o espaço livre e os programas de inicialização. Só recomendamos ajustes quando houver evidência de benefício.";
        AnalysisDetails.Text = SystemSummary.Text +
            "\n\nUso momentâneo de CPU: 12,0%\nProcessadores lógicos: 16\nProcessos ativos: 186\nEntradas de inicialização encontradas: 14\n\nProcessos com maior memória:\n• chrome — 1.204 MB\n• dotnet — 412 MB\n• explorer — 188 MB\n• Discord — 176 MB";
        CleanupDetails.Text =
            "Total elegível: 1.842 arquivo(s), 3,7 GB.\nCritério: arquivos com mais de 24 horas.\n\nTudo vem marcado por padrão. Desmarque o que quiser manter e confirme a limpeza.";
        CleanupList.ItemsSource = new[]
        {
            new CleanupCategoryItem(new CleanupCategoryResult("Temp do usuário", new[] { @"C:\Users\PCMAIN\AppData\Local\Temp" }, 1240, 2_147_483_648L, CleanupRisk.Safe, true, "")),
            new CleanupCategoryItem(new CleanupCategoryResult("Temp do Windows", new[] { @"C:\Windows\Temp" }, 388, 934_281_216L, CleanupRisk.Safe, true, "")),
            new CleanupCategoryItem(new CleanupCategoryResult("Cache do Windows Update", new[] { @"C:\Windows\SoftwareDistribution\Download" }, 214, 651_234_304L, CleanupRisk.Safe, true, "")),
            new CleanupCategoryItem(new CleanupCategoryResult("Cache do Chrome", new[] { @"C:\Users\PCMAIN\AppData\Local\Google\Chrome\User Data\Default\Cache" }, 902, 412_098_560L, CleanupRisk.Advanced, false, "Feche o Chrome antes; cookies, histórico e senhas não são tocados."))
        };
        SnapshotDetails.Text =
            "Snapshot salvo com 13 itens:\nC:\\Users\\PCMAIN\\AppData\\Local\\Lunyx\\Data\\Snapshots\\snapshot-20261208-2110.json\n\n" +
            "• Build do Windows: 19045\n• Edição do Windows: Professional 22H2\n" +
            "• Plano de energia: Alto desempenho\n" +
            "• Espaço livre em C:\\: 412,30 GB\n• Ativar Game Mode: (não existe)";
        SessionStatus.Text = "Sessão ativa desde 08/12 20:14. 9 ajuste(s) aplicado(s) e verificado(s).";
        SessionEntriesDetails.Text =
            "Últimos ajustes temporários:\n• Plano de energia Ultimate Performance: Verificada\n• Desativar gravação do Game DVR: Verificada\n• Ativar Game Mode: Verificada";
        ProcessDetails.Text =
            "chrome  |  PID 12044  |  1204 MB\nLunyx.App  |  PID 8812  |  412 MB\nexplorer  |  PID 3020  |  188 MB\nDiscord  |  PID 7710  |  176 MB\n\nEsta visualização é somente leitura. Nenhum processo foi encerrado ou alterado.";
        DuplicateFolder.Text = @"C:\Users\PCMAIN\Downloads";
        DuplicateDetails.Text =
            "6 cópia(s) em 3 grupo(s), 240,5 MB recuperáveis\n\n" +
            "[120,0 MB] manter: C:\\Users\\PCMAIN\\Downloads\\setup.exe\n" +
            "    mover: C:\\Users\\PCMAIN\\Downloads\\setup (1).exe\n" +
            "[80,5 MB] manter: C:\\Users\\PCMAIN\\Downloads\\video.mp4\n" +
            "    mover: C:\\Users\\PCMAIN\\Downloads\\video - cópia.mp4";
        MaintenanceList.ItemsSource = new[]
        {
            new MaintenanceItem(new MaintenanceScan("recycle-bin", "Lixeira",
                "Esvazia a Lixeira de todos os drives do usuário.",
                "Exclusão permanente: os arquivos não podem ser recuperados pelo Lunyx.",
                MaintenanceRisk.Irreversible, true, "Esvaziar", "128 item(ns), 2048,5 MB")),
            new MaintenanceItem(new MaintenanceScan("hibernation", "Hibernação",
                "Alterna a hibernação; desligada, remove o hiberfil.sys e quebra o Fast Startup.",
                "Reversível pelo mesmo botão, mas exige reinício para consolidar o Fast Startup.",
                MaintenanceRisk.Reversible, true, "Desativar", "Ativada · hiberfil.sys 12,68 GB")),
            new MaintenanceItem(new MaintenanceScan("reserved-storage", "Reserved Storage",
                "Reserva do Windows para updates e componentes (~7 GB por padrão).",
                "Liberar exige administrador. O Windows volta a reservar espaço quando precisar.",
                MaintenanceRisk.Reversible, false, "Liberar", "Requer administrador")),
            new MaintenanceItem(new MaintenanceScan("dism-cleanup", "Limpeza do Component Store (DISM)",
                "Remove componentes substituídos do WinSxS. Com /ResetBase, também impede desinstalar updates.",
                "/ResetBase é irreversível para updates. Pode levar vários minutos; exige administrador.",
                MaintenanceRisk.Irreversible, false, "Executar limpeza", "Requer administrador")),
            new MaintenanceItem(new MaintenanceScan("windows-old", "Windows.old",
                "Pasta do Windows anterior, criada em upgrades. Permite reverter o upgrade.",
                "Remover é irreversível e perde o rollback. Exige administrador.",
                MaintenanceRisk.Irreversible, false, "Remover", "Não existe"))
        };
        MaintenanceDetails.Text = "Análise concluída. Nada foi alterado.";
        PrivacyDetails.Text =
            "7 itens aplicados, 2 falha(s).\n• Desativar DiagTrack: Verificada\n• AllowTelemetry = 0: Verificada\n" +
            "• Desativar WSearch: Falhou - Acesso negado (requer administrador)";
        NetworkDetails.Text =
            "Interfaces ativas com gateway:\n• 192.168.1.10\n\nEstado global do TCP:\n" +
            "Receive Window Auto-Tuning Level : normal\nAdd-On Congestion Control Provider : default\n" +
            "ECN Capability : disabled\nRFC 1323 Timestamps : disabled";
        HistoryCheckDetails.Text =
            "4 OK · 0 divergente(s)\n[OK] Ativar Game Mode: Aplicado, como registrado.\n" +
            "[OK] Plano de energia Ultimate Performance: Restaurado, como registrado.";
        GameExecutable.Text = @"C:\Games\Exemplo\exemplo.exe";
        GameProfileDetails.Text =
            "Perfil aplicado para C:\\Games\\Exemplo\\exemplo.exe:\n" +
            "• GPU de alto desempenho: exemplifica.exe: Verificada\n" +
            "• Fullscreen exclusivo: exemplifica.exe: Verificada";
        WatchStatus.Text =
            "Monitorando exemplo.exe a cada 5 s.\n" +
            "Jogo detectado: exemplo (PID 4242). Sessão automática: Sessão iniciada. 18 ajuste(s) aplicado(s) e verificado(s).\n" +
            "Prioridade: Verificada";
        HagsStatus.Text = "Estado atual: Ativado (HwSchMode = 2)";
        HagsDetails.Text = "Ativação de HAGS: Verificada. Reinicie para aplicar.";
        VisualEffectsDetails.Text = "7 aplicado(s), 0 falha(s). Reinicie o Explorer para ver o efeito.";
        StartupList.ItemsSource = new[]
        {
            new StartupItem(new StartupEntry("Discord",
                @"C:\Users\PCMAIN\AppData\Local\Discord\Update.exe --processStart Discord.exe",
                "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", false), false),
            new StartupItem(new StartupEntry("Steam",
                @"C:\Program Files (x86)\Steam\steam.exe -silent",
                "HKLM", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", true), false)
        };
        StartupDetails.Text = "2 entrada(s) no registro. Desmarque o que quiser desativar.";
        PresentMonPath.Text = @"C:\Users\PCMAIN\AppData\Local\Lunyx\Tools\PresentMon.exe";
        BenchmarkProcess.Text = "exemplo";
        BenchmarkDetails.Text =
            "Frames: 3600\nFPS médio: 144,0\n1% low: 118,2\n0,1% low: 96,4\n" +
            "Frametime médio: 6,94 ms\nP99: 8,46 ms\nDesvio padrão: 0,72 ms";

        var now = DateTimeOffset.Now;
        var samples = new[]
        {
            new ChangeEntry
            {
                CreatedAt = now.AddMinutes(-4), Action = "Ativar Game Mode", Category = "Jogos",
                Scope = ChangeScope.TemporarySession, Reversibility = ChangeReversibility.Reversible,
                Kind = ChangeKind.RegistryValue, Target = @"HKCU\Software\Microsoft\GameBar",
                ValueName = "AutoGameModeEnabled", State = ChangeStatus.Verified,
                BackupPath = @"C:\Users\PCMAIN\AppData\Local\Lunyx\Backups\sample",
                Details = "Garante o modo jogo do Windows ativo durante a sessão."
            },
            new ChangeEntry
            {
                CreatedAt = now.AddMinutes(-9), Action = "Plano de energia Ultimate Performance", Category = "Energia",
                Scope = ChangeScope.TemporarySession, Reversibility = ChangeReversibility.Reversible,
                Kind = ChangeKind.PowerPlan, Target = "Plano de energia ativo", State = ChangeStatus.Restored,
                BackupPath = @"C:\Users\PCMAIN\AppData\Local\Lunyx\Backups\sample",
                Details = "Plano original restaurado ao encerrar a sessão.", RestoredAt = now.AddMinutes(-2)
            },
            new ChangeEntry
            {
                CreatedAt = now.AddHours(-3), Action = "Limpeza de arquivos temporários", Category = "Armazenamento",
                Scope = ChangeScope.Permanent, Reversibility = ChangeReversibility.Irreversible,
                Kind = ChangeKind.FileDeletion, State = ChangeStatus.Applied,
                Details = "Exclusão permanente. Não é revertida ao encerrar sessão de jogo."
            },
            new ChangeEntry
            {
                CreatedAt = now.AddHours(-20), Action = "Honrar fullscreen exclusivo", Category = "Jogos",
                Scope = ChangeScope.TemporarySession, Reversibility = ChangeReversibility.Reversible,
                Kind = ChangeKind.RegistryValue, Target = @"HKCU\System\GameConfigStore",
                ValueName = "GameDVR_FSEBehaviorMode", State = ChangeStatus.Conflict,
                BackupPath = @"C:\Users\PCMAIN\AppData\Local\Lunyx\Backups\sample",
                Error = "O estado atual difere do que o Lunyx aplicou. Nada foi sobrescrito."
            }
        };
        HistorySummary.Text =
            $"{samples.Length} registro(s) · 1 permanente(s) · 3 temporária(s) · 2 restaurável(is) · 1 restaurada(s)";
        HistoryList.ItemsSource = samples.Select(entry => new HistoryItem(entry)).ToArray();
        HistoryFooter.Text =
            "A restauração é individual, com backup verificado e conferência antes/depois. Limpezas de arquivos são irreversíveis e não podem ser recuperadas pelo Lunyx.";
    }
}
