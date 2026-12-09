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

public sealed partial class MainWindow : Window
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
    private bool _suspendBackgroundDuringWatch;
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
        await ApplyPreferencesAsync();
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

    private static readonly Brush SegmentSelectedBackground = FrozenBrush(0x17, 0x35, 0x2F);
    private static readonly Brush SegmentIdleBackground = FrozenBrush(0x11, 0x1A, 0x26);
    private static readonly Brush SegmentSelectedForeground = FrozenBrush(0x72, 0xE0, 0xC1);
    private static readonly Brush SegmentIdleForeground = FrozenBrush(0xA4, 0xB3, 0xC5);

    private static Brush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static void SetSegment(Button button, bool selected)
    {
        button.Background = selected ? SegmentSelectedBackground : SegmentIdleBackground;
        button.Foreground = selected ? SegmentSelectedForeground : SegmentIdleForeground;
    }

    private void OptimizeTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag) return;
        var secure = tag == "secure";
        OptimizeSecureGroup.Visibility = secure ? Visibility.Visible : Visibility.Collapsed;
        OptimizeAdvancedGroup.Visibility = secure ? Visibility.Collapsed : Visibility.Visible;
        SetSegment(OptimizeSecureTab, secure);
        SetSegment(OptimizeAdvancedTab, !secure);
    }

    private void GamingTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag) return;
        var session = tag == "session";
        var game = tag == "game";
        var bench = tag == "bench";
        GamingSessionGroup.Visibility = session ? Visibility.Visible : Visibility.Collapsed;
        GamingGameGroup.Visibility = game ? Visibility.Visible : Visibility.Collapsed;
        GamingBenchGroup.Visibility = bench ? Visibility.Visible : Visibility.Collapsed;
        SetSegment(GamingSessionTab, session);
        SetSegment(GamingGameTab, game);
        SetSegment(GamingBenchTab, bench);
        if (bench) RefreshBenchmarkProcesses();
    }

    private async void RefreshBenchmarkProcesses()
    {
        if (RenderMode)
        {
            BenchmarkProcessPicker.ItemsSource = new[] { "Cyberpunk2077", "cs2", "ForzaHorizon5" };
            return;
        }

        try
        {
            var names = await Task.Run(() => Process.GetProcesses()
                .Where(process => !string.IsNullOrWhiteSpace(process.MainWindowTitle))
                .Select(process => process.ProcessName)
                .Where(name => !string.IsNullOrWhiteSpace(name) &&
                               !name.Equals("Lunyx.App", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray());

            BenchmarkProcessPicker.ItemsSource = names;
            BenchmarkProcessPicker.SelectedIndex = -1;
            BenchmarkProcessPicker.ToolTip = names.Length == 0
                ? "Nenhum processo com janela aberta agora."
                : $"{names.Length} processos com janela aberta.";
        }
        catch (Exception ex)
        {
            BenchmarkProcessPicker.ToolTip = "Falha ao listar processos: " + ex.Message;
        }
    }

    private void BenchmarkProcess_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (BenchmarkProcessHint is not null)
            BenchmarkProcessHint.Visibility = BenchmarkProcessPicker.SelectedIndex < 0
                ? Visibility.Visible
                : Visibility.Collapsed;

        if (BenchmarkProcessPicker?.SelectedItem is string name && !string.IsNullOrWhiteSpace(name))
            BenchmarkProcess.Text = name;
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
            _findings = FindingBuilder.Build(_snapshot);
            ApplyFindings();
            AnalysisDetails.Text = BuildTechnicalDetails(_snapshot);
            ShowPage("analyze", "DIAGNÓSTICO", "Análise concluída.", "Dados coletados localmente. Nenhuma configuração foi alterada.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível concluir a análise.\n\n" + ex.Message, "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { SetBusy(false); }
    }

    private static string DescribeBackgroundApps()
    {
        try
        {
            var apps = BackgroundAppAuditService.Audit();
            return apps.Count == 0
                ? "• nenhum detectado agora"
                : string.Join("\n", apps.Select(app => $"• {app.DisplayLine} · {app.Category}"));
        }
        catch (Exception ex)
        {
            return "• falha ao listar: " + ex.Message;
        }
    }

    private static string BuildTechnicalDetails(SystemSnapshot snapshot, string? backgroundApps = null) =>
        string.Join("\n", new[]
        {
            $"Windows: {snapshot.WindowsName} {snapshot.WindowsVersion} (build {snapshot.Build})",
            $"CPU: {snapshot.CpuName} — {snapshot.LogicalProcessors} processadores lógicos",
            $"GPU: {snapshot.GpuName}",
            $"Memória: {snapshot.AvailableRamGb:F1} GB disponíveis de {snapshot.TotalRamGb:F1} GB",
            $"Unidade {snapshot.SystemDrive}: {snapshot.DriveFreeGb:F1} GB livres de {snapshot.DriveTotalGb:F1} GB",
            $"Inicialização: {snapshot.StartupEntryCount} entradas encontradas",
            $"Plano de energia: {snapshot.PowerPlan}",
            $"Processos em execução: {snapshot.RunningProcessCount}",
            $"Uso momentâneo de CPU: {snapshot.CpuLoadPercent:F1}%"
        }) +
        "\n\nProcessos com maior memória:\n• " + string.Join("\n• ", snapshot.TopProcesses) +
        "\n\nApps conhecidos em segundo plano:\n" + (backgroundApps ?? DescribeBackgroundApps());

    // ---------------------------------------------------------------- preferências

    private async Task ApplyPreferencesAsync()
    {
        try
        {
            var settings = await SettingsService.LoadAsync();
            if (!string.IsNullOrWhiteSpace(settings.PresentMonPath))
                PresentMonPath.Text = settings.PresentMonPath;
            if (!string.IsNullOrWhiteSpace(settings.BenchmarkProcess))
                BenchmarkProcess.Text = settings.BenchmarkProcess;
            if (settings.SessionPreset is { } preset
                && preset >= 0 && preset < SessionPresetPicker.Items.Count)
                SessionPresetPicker.SelectedIndex = preset;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Falha ao aplicar preferências: " + ex.Message);
        }
    }

    private async Task SavePreferencesAsync()
    {
        try
        {
            var current = await SettingsService.LoadAsync();
            await SettingsService.SaveAsync(current with
            {
                PresentMonPath = PresentMonPath.Text.Trim(),
                BenchmarkProcess = BenchmarkProcess.Text.Trim(),
                SessionPreset = SessionPresetPicker.SelectedIndex
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("Falha ao salvar preferências: " + ex.Message);
        }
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

    public void RenderPagesTo(string directory) => RenderPagesTo(directory, null);

    public void RenderPagesTo(string directory, ICollection<string>? report)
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
            CollectLayoutIssues(page.Page, report);
        }

        // Estados alternativos: abas trocadas e painéis abertos, que o laço acima não cobre.
        ShowPage("optimize", "OTIMIZAÇÃO SEGURA", "Remova apenas o que é descartável.",
            "Pré-visualize a limpeza antes de confirmar qualquer exclusão.");
        OptimizeTab_Click(OptimizeAdvancedTab, new RoutedEventArgs());
        RenderState(Path.Combine(directory, "optimize-advanced.png"), "optimize-advanced", report);
        OptimizeTab_Click(OptimizeSecureTab, new RoutedEventArgs());

        ShowPage("gaming", "MODO JOGO", "Jogue com o PC no modo certo.",
            "Ajustes temporários de jogo — tudo volta ao normal ao encerrar.");
        GamingTab_Click(GamingGameTab, new RoutedEventArgs());
        RenderState(Path.Combine(directory, "gaming-game.png"), "gaming-game", report);
        GamingTab_Click(GamingBenchTab, new RoutedEventArgs());
        RenderState(Path.Combine(directory, "gaming-bench.png"), "gaming-bench", report);
        GamingTab_Click(GamingSessionTab, new RoutedEventArgs());
    }

    private void RenderState(string path, string name, ICollection<string>? report)
    {
        UpdateLayout();
        Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        RenderCurrentPage(path);
        File.WriteAllText(Path.ChangeExtension(path, ".txt"), DumpVisibleText());
        CollectLayoutIssues(name, report);
    }

    /// <summary>Checagens que o dump de texto não faz: scroll horizontal e controles sem nome acessível.</summary>
    private void CollectLayoutIssues(string page, ICollection<string>? report)
    {
        if (report is null) return;

        if (PageScroll is not null && PageScroll.ExtentWidth > PageScroll.ViewportWidth + 1)
        {
            report.Add($"{page}: scroll horizontal " +
                       $"({PageScroll.ExtentWidth:F0}px de conteúdo em {PageScroll.ViewportWidth:F0}px)");
        }

        Walk((DependencyObject)Content);

        void Walk(DependencyObject node)
        {
            if (node is FrameworkElement element && element.IsVisible)
            {
                var name = System.Windows.Automation.AutomationProperties.GetName(element);
                if (string.IsNullOrWhiteSpace(name) && element is not Window)
                {
                    if (element is Button button && string.IsNullOrWhiteSpace(button.Content as string))
                        report.Add($"{page}: botão sem nome acessível");
                    else if (element is TextBox && string.IsNullOrWhiteSpace(name))
                        report.Add($"{page}: caixa de texto sem nome acessível");
                    else if (element is ComboBox && string.IsNullOrWhiteSpace(name))
                        report.Add($"{page}: lista suspensa sem nome acessível");
                }
            }

            var children = VisualTreeHelper.GetChildrenCount(node);
            for (var index = 0; index < children; index++) Walk(VisualTreeHelper.GetChild(node, index));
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
            "Windows 10 Pro 22H2 (build 19045)\nCPU: AMD Ryzen 7 5800X — 16 processadores lógicos\nGPU: NVIDIA GeForce RTX 3070\nMemória: 18,4 GB disponíveis de 32,0 GB\nUnidade C: 412,0 GB livres de 931,0 GB\nInicialização: 14 entradas de execução detectadas\nPlano de energia: Ultimate Performance\nProcessos em execução: 186\n" +
            "Monitor: Monitor 144 Hz — 1920×1080 @ 60 Hz (painel suporta até 144 Hz nesta resolução)\n" +
            "RAM/disco: 2 módulo(s) · 32 GB · 2/4 slots · 2133 MT/s (módulos suportam 3600: XMP/EXPO desligado) · dual-channel · C: SSD";
        var sample = new SystemSnapshot
        {
            WindowsName = "Windows 10 Pro",
            WindowsVersion = "22H2",
            Build = "19045",
            CpuName = "AMD Ryzen 7 5800X",
            LogicalProcessors = 16,
            CpuLoadPercent = 12,
            TotalRamGb = 32,
            AvailableRamGb = 18.4,
            GpuName = "NVIDIA GeForce RTX 3070",
            SystemDrive = "C:",
            DriveTotalGb = 931,
            DriveFreeGb = 412,
            StartupEntryCount = 14,
            PowerPlan = "Ultimate Performance",
            RunningProcessCount = 186,
            TopProcesses = new[] { "chrome — 1.204 MB", "dotnet — 412 MB", "explorer — 188 MB", "Discord — 176 MB" },
            Displays = new[]
            {
                new DisplayAudit(@"\\.\DISPLAY1", "Monitor 144 Hz", 1920, 1080, 60, 144, 144, 1920, 1080)
            },
            Hardware = new HardwareAudit(
                new[]
                {
                    new MemoryModule("DIMM_A1", "BANK 0", 16, 3600, 2133),
                    new MemoryModule("DIMM_B1", "BANK 1", 16, 3600, 2133)
                },
                4,
                new DiskAuditInfo("C:", "ADATA Legend 800", "SSD"))
        };
        _findings = FindingBuilder.Build(sample);
        ApplyFindings();
        AnalysisDetails.Text = BuildTechnicalDetails(sample,
            "3 app(s) detectado(s): Chrome (1.204 MB), OneDrive (86 MB), Wallpaper Engine (212 MB)");
        SuspendBackgroundCheck.IsChecked = true;
        BackgroundAuditDetails.Text =
            "3 app(s) detectado(s): Chrome (1.204 MB), OneDrive (86 MB), Wallpaper Engine (212 MB). " +
            "Eles são retomados ao encerrar a sessão.";
        CleanupDetails.Text =
            "Total elegível: 1.842 arquivo(s), 3,7 GB.\nCritério: arquivos com mais de 24 horas.\n\nTudo vem marcado por padrão. Desmarque o que quiser manter e confirme a limpeza.";
        CleanupList.ItemsSource = new[]
        {
            new CleanupCategoryItem(new CleanupCategoryResult("Temp do usuário", new[] { @"C:\Users\Exemplo\AppData\Local\Temp" }, 1240, 2_147_483_648L, CleanupRisk.Safe, true, "")),
            new CleanupCategoryItem(new CleanupCategoryResult("Temp do Windows", new[] { @"C:\Windows\Temp" }, 388, 934_281_216L, CleanupRisk.Safe, true, "")),
            new CleanupCategoryItem(new CleanupCategoryResult("Cache do Windows Update", new[] { @"C:\Windows\SoftwareDistribution\Download" }, 214, 651_234_304L, CleanupRisk.Safe, true, "")),
            new CleanupCategoryItem(new CleanupCategoryResult("Cache do Chrome", new[] { @"C:\Users\Exemplo\AppData\Local\Google\Chrome\User Data\Default\Cache" }, 902, 412_098_560L, CleanupRisk.Advanced, false, "Feche o Chrome antes; cookies, histórico e senhas não são tocados."))
        };
        SnapshotDetails.Text =
            "Snapshot salvo com 13 itens:\nC:\\Users\\Exemplo\\AppData\\Local\\Lunyx\\Data\\Snapshots\\snapshot-20261208-2110.json\n\n" +
            "• Build do Windows: 19045\n• Edição do Windows: Professional 22H2\n" +
            "• Plano de energia: Alto desempenho\n" +
            "• Espaço livre em C:\\: 412,30 GB\n• Ativar Game Mode: (não existe)";
        SessionStatus.Text = "Sessão ativa desde 08/12 20:14. 9 ajuste(s) aplicado(s) e verificado(s).";
        SessionEntriesDetails.Text =
            "Últimos ajustes temporários:\n• Plano de energia Ultimate Performance: Verificada\n• Desativar gravação do Game DVR: Verificada\n• Ativar Game Mode: Verificada";
        ProcessDetails.Text =
            "chrome  |  PID 12044  |  1204 MB\nLunyx.App  |  PID 8812  |  412 MB\nexplorer  |  PID 3020  |  188 MB\nDiscord  |  PID 7710  |  176 MB\n\nEsta visualização é somente leitura. Nenhum processo foi encerrado ou alterado.";
        DuplicateFolder.Text = @"C:\Users\Exemplo\Downloads";
        DuplicateDetails.Text =
            "6 cópia(s) em 3 grupo(s), 240,5 MB recuperáveis\n\n" +
            "[120,0 MB] manter: C:\\Users\\Exemplo\\Downloads\\setup.exe\n" +
            "    mover: C:\\Users\\Exemplo\\Downloads\\setup (1).exe\n" +
            "[80,5 MB] manter: C:\\Users\\Exemplo\\Downloads\\video.mp4\n" +
            "    mover: C:\\Users\\Exemplo\\Downloads\\video - cópia.mp4";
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
                @"C:\Users\Exemplo\AppData\Local\Discord\Update.exe --processStart Discord.exe",
                "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", false), false),
            new StartupItem(new StartupEntry("Steam",
                @"C:\Program Files (x86)\Steam\steam.exe -silent",
                "HKLM", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", true), false)
        };
        StartupDetails.Text = "2 entrada(s) no registro. Desmarque o que quiser desativar.";
        PresentMonPath.Text = @"C:\Users\Exemplo\AppData\Local\Lunyx\Tools\PresentMon.exe";
        BenchmarkProcess.Text = "exemplo";
        BenchmarkDetails.Text =
            "Frames: 3600\nFPS médio: 144,0\n1% low: 118,2\n0,1% low: 96,4\n" +
            "Frametime médio: 6,94 ms\nP99: 8,46 ms\nDesvio padrão: 0,72 ms\n" +
            "O FPS médio ficou em 144,0, praticamente no limite de 144 Hz. Se o monitor é mais rápido, " +
            "verifique VSync, cap de FPS no jogo ou no driver antes de comparar ajustes.";

        var now = DateTimeOffset.Now;
        var samples = new[]
        {
            new ChangeEntry
            {
                CreatedAt = now.AddMinutes(-4), Action = "Ativar Game Mode", Category = "Jogos",
                Scope = ChangeScope.TemporarySession, Reversibility = ChangeReversibility.Reversible,
                Kind = ChangeKind.RegistryValue, Target = @"HKCU\Software\Microsoft\GameBar",
                ValueName = "AutoGameModeEnabled", State = ChangeStatus.Verified,
                BackupPath = @"C:\Users\Exemplo\AppData\Local\Lunyx\Backups\sample",
                Details = "Garante o modo jogo do Windows ativo durante a sessão."
            },
            new ChangeEntry
            {
                CreatedAt = now.AddMinutes(-9), Action = "Plano de energia Ultimate Performance", Category = "Energia",
                Scope = ChangeScope.TemporarySession, Reversibility = ChangeReversibility.Reversible,
                Kind = ChangeKind.PowerPlan, Target = "Plano de energia ativo", State = ChangeStatus.Restored,
                BackupPath = @"C:\Users\Exemplo\AppData\Local\Lunyx\Backups\sample",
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
                BackupPath = @"C:\Users\Exemplo\AppData\Local\Lunyx\Backups\sample",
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
