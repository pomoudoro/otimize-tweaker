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
public sealed partial class MainWindow
{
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
        _suspendBackgroundDuringWatch = SuspendBackgroundCheck.IsChecked == true;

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
                var sessionTweaks = _suspendBackgroundDuringWatch
                    ? _watchedTweaks.Concat(BackgroundAppAuditService.BuildSessionTweaks(game.Id)).ToArray()
                    : _watchedTweaks;
                var session = await new GamingSessionService().StartAsync(sessionTweaks);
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
        await SavePreferencesAsync();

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
        await SavePreferencesAsync();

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
        SetBusy(true,
            $"A/B: {BenchmarkService.DefaultRounds} rodadas alternadas de 15 s " +
            $"({BenchmarkService.DefaultRounds * 2} medições). Mantenha o jogo na mesma cena...");
        try
        {
            var comparison = await BenchmarkService.RunComparisonAsync(
                presentMon, process, selectedTweaks, TimeSpan.FromSeconds(15), BenchmarkService.DefaultRounds);
            await BenchmarkService.AddRecordAsync(comparison.Baseline, process + " (A/B sem sessão)");
            await BenchmarkService.AddRecordAsync(comparison.WithSession, process + " (A/B com sessão)");
            BenchmarkDetails.Text = comparison.Summary +
                "\n\n" + comparison.SessionMessage +
                "\nA sessão foi encerrada e restaurada ao final de cada rodada.";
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

    private void SuspendBackground_Changed(object sender, RoutedEventArgs e)
    {
        if (BackgroundAuditDetails is null) return;
        if (SuspendBackgroundCheck.IsChecked != true)
        {
            BackgroundAuditDetails.Text = "Marque para suspender apps conhecidos; eles são retomados ao encerrar.";
            return;
        }

        try
        {
            var apps = BackgroundAppAuditService.Audit();
            BackgroundAuditDetails.Text = BackgroundAppAuditService.Describe(apps) +
                (apps.Count == 0 ? "" : " Eles são retomados ao encerrar a sessão.");
        }
        catch (Exception ex)
        {
            BackgroundAuditDetails.Text = "Falha ao listar apps de segundo plano: " + ex.Message;
        }
    }

    private async void StartSession_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        await SavePreferencesAsync();

        var selectedTweaks = (SessionTweaksList.ItemsSource as IEnumerable<SessionTweakItem>
                              ?? Array.Empty<SessionTweakItem>())
            .Where(item => item.IsSelected).Select(item => item.Tweak).ToList();

        var backgroundNote = "";
        if (SuspendBackgroundCheck.IsChecked == true)
        {
            var detected = BackgroundAppAuditService.Audit();
            var backgroundTweaks = detected
                .Select(app => new TweakDefinition(
                    $"session.background.suspend.{app.ProcessId}",
                    "Suspender " + app.Label,
                    "Segundo plano",
                    $"{app.Label} (PID {app.ProcessId}) fica suspenso durante a sessão e é retomado ao encerrar.",
                    ChangeKind.ProcessSuspension, ChangeScope.TemporarySession,
                    ChangeReversibility.Reversible,
                    new SuspendProcessTweakPayload(app.ProcessId, app.ProcessName, app.StartedAt.UtcTicks),
                    TweakEvidence.Situational))
                .ToArray();
            selectedTweaks.AddRange(backgroundTweaks);
            backgroundNote = backgroundTweaks.Length == 0
                ? "Nenhum app conhecido de segundo plano detectado agora."
                : $"{backgroundTweaks.Length} app(s) de segundo plano serão suspensos e retomados ao encerrar.";
        }

        if (selectedTweaks.Count == 0)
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
        if (!string.IsNullOrWhiteSpace(backgroundNote))
        {
            groupedLines.Add(backgroundNote);
            groupedLines.Add("");
        }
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

    private async void PickGameExecutable_Click(object sender, RoutedEventArgs e)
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
            await DescribeGameDiskAsync(dialog.FileName);
        }
    }

    private async Task DescribeGameDiskAsync(string path)
    {
        if (GameDiskDetails is null) return;
        GameDiskDetails.Text = "Verificando o tipo do disco do jogo...";
        try
        {
            var disk = await HardwareAuditService.DescribeDiskForPathAsync(path);
            if (GameDiskDetails is null) return;
            GameDiskDetails.Text = disk is null
                ? ""
                : disk.IsHdd
                    ? $"Disco do jogo: {disk.Label}. HDD: espere streaming de textura e carregamentos lentos; SSD é o upgrade de maior efeito percebido."
                    : $"Disco do jogo: {disk.Label}. Sem penalidade de HDD.";
        }
        catch (Exception ex)
        {
            GameDiskDetails.Text = "Não foi possível identificar o disco do jogo: " + ex.Message;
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

    private async void GameDiscovery_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GameExecutable is null || BenchmarkProcess is null || GameProfileDetails is null) return;
        var index = GameDiscoveryList.SelectedIndex;
        if (index < 0 || index >= _discoveredGames.Count) return;
        var game = _discoveredGames[index];
        GameExecutable.Text = game.ExecutablePath;
        BenchmarkProcess.Text = Path.GetFileNameWithoutExtension(game.ExecutablePath);
        GameProfileDetails.Text = $"Selecionado: {game.Name} ({game.Source}).\n{game.ExecutablePath}";
        await DescribeGameDiskAsync(game.ExecutablePath);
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
}
