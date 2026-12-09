using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Lunyx.App;

public partial class OptimizeWizardWindow : Window
{
    private CleanupScan? _scan;
    private bool _sessionPending;
    private bool _diagnosticReady;
    private int _step = 1;

    public OptimizeWizardWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (RenderMode) return;
            await RunDiagnosticAsync();
        };
    }

    public bool RenderMode { get; set; }

    private async Task RunDiagnosticAsync()
    {
        try
        {
            var snapshot = await SystemStateSnapshotService.CaptureAsync();
            _scan = await CleanupService.ScanAsync();
            var recovery = await RecoveryService.InspectAsync();
            _sessionPending = recovery.HasPending;

            var lines = snapshot.Items
                .Where(item => item.Key is "os.build" or "os.edition" or "power.scheme" or "disk.free" or "reboot.pending")
                .Select(item =>
                {
                    var value = item.Key == "power.scheme" ? item.Value.Split('(')[0].Trim() : item.Value;
                    return $"• {item.Label}: {value}";
                })
                .ToList();
            lines.Add($"• Arquivos temporários elegíveis: {_scan.FileCount} ({_scan.SizeLabel})");
            lines.Add($"• Sessão de jogo pendente: {(_sessionPending ? "sim" : "não")}");
            DiagnosticDetails.Text = string.Join("\n", lines);
            DiagnosticNote.Text = _sessionPending
                ? "Existe uma sessão aberta ou pendente. Encerre/restaure a sessão antes de usar o wizard para jogar."
                : "Nenhuma alteração foi feita. O próximo passo apenas monta as escolhas.";
            _diagnosticReady = true;
            LoadChoices();
        }
        catch (Exception ex)
        {
            DiagnosticDetails.Text = "Falha no diagnóstico: " + ex.Message;
        }
    }

    private void LoadChoices()
    {
        WizardCleanupList.ItemsSource = (_scan?.Categories ?? Array.Empty<CleanupCategoryResult>())
            .Select(category => new CleanupCategoryItem(category)).ToArray();
        WizardSessionList.ItemsSource = TweakCatalog.BuildSessionTweaks()
            .Select(tweak => new SessionTweakItem(tweak)).ToArray();
        WizardSessionList.IsEnabled = !_sessionPending;
        SessionWarning.Visibility = _sessionPending ? Visibility.Visible : Visibility.Collapsed;
        ApplyPreset(0);
    }

    private void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || PresetCombo.SelectedIndex < 0) return;
        ApplyPreset(PresetCombo.SelectedIndex);
    }

    private void ApplyPreset(int index)
    {
        var cleanup = (WizardCleanupList.ItemsSource as IEnumerable<CleanupCategoryItem>
                       ?? Array.Empty<CleanupCategoryItem>()).ToArray();
        var session = (WizardSessionList.ItemsSource as IEnumerable<SessionTweakItem>
                       ?? Array.Empty<SessionTweakItem>()).ToArray();

        foreach (var item in cleanup) item.IsSelected = index != 2 && item.Result.SelectedByDefault;
        foreach (var item in session) item.IsSelected = index != 1 && !_sessionPending;

        // Os itens não implementam INotifyPropertyChanged; reatribuir a fonte redesenha os checkboxes.
        WizardCleanupList.ItemsSource = null;
        WizardCleanupList.ItemsSource = cleanup;
        WizardSessionList.ItemsSource = null;
        WizardSessionList.ItemsSource = session;
    }

    private CleanupCategoryItem[] SelectedCleanup() =>
        (WizardCleanupList.ItemsSource as IEnumerable<CleanupCategoryItem>
         ?? Array.Empty<CleanupCategoryItem>()).Where(item => item.IsSelected).ToArray();

    private SessionTweakItem[] SelectedTweaks() =>
        (WizardSessionList.ItemsSource as IEnumerable<SessionTweakItem>
         ?? Array.Empty<SessionTweakItem>()).Where(item => item.IsSelected).ToArray();

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step == 1 && !_diagnosticReady) return;

        switch (_step)
        {
            case 1:
                ShowStep(2);
                break;
            case 2:
                if (SelectedCleanup().Length == 0 && SelectedTweaks().Length == 0)
                {
                    MessageBox.Show(this, "Marque ao menos uma opção para continuar.", "Lunyx",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                await BuildPreviewAsync();
                ShowStep(3);
                break;
            case 3:
                await ExecuteAsync();
                ShowStep(4);
                break;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_step is 2 or 3) ShowStep(_step - 1);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ShowStep(int step)
    {
        _step = step;
        Step1Panel.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
        Step4Panel.Visibility = step == 4 ? Visibility.Visible : Visibility.Collapsed;

        var active = new SolidColorBrush(Color.FromRgb(114, 224, 193));
        var inactive = new SolidColorBrush(Color.FromRgb(99, 115, 138));
        Step1Label.Foreground = step == 1 ? active : inactive;
        Step2Label.Foreground = step == 2 ? active : inactive;
        Step3Label.Foreground = step == 3 ? active : inactive;
        Step4Label.Foreground = step == 4 ? active : inactive;

        BackButton.IsEnabled = step is 2 or 3;
        NextButton.Content = step == 3 ? "Executar" : "Avançar";
        NextButton.Visibility = step == 4 ? Visibility.Collapsed : Visibility.Visible;
        NextButton.IsEnabled = true;
        CloseButton.Content = step == 4 ? "Concluir" : "Fechar";
    }

    private async Task BuildPreviewAsync()
    {
        var cleanup = SelectedCleanup();
        var tweaks = SelectedTweaks();
        var lines = new List<string>();

        if (cleanup.Length > 0)
        {
            var files = cleanup.Sum(item => item.Result.FileCount);
            var bytes = cleanup.Sum(item => item.Result.TotalBytes);
            lines.Add($"LIMPEZA (permanente, não pode ser desfeita): {files} arquivo(s), {bytes / 1024d / 1024d:F1} MB");
            lines.AddRange(cleanup.Select(item => "• " + item.Label));
        }
        else
        {
            lines.Add("LIMPEZA: nada selecionado.");
        }

        lines.Add("");
        if (tweaks.Length > 0)
        {
            lines.Add($"SESSÃO DE JOGO (temporária, restaurável): {tweaks.Length} ajuste(s)");
            var executors = ExecutorRegistry.CreateDefault();
            foreach (var tweak in tweaks)
            {
                try { lines.Add("• " + (await executors[tweak.Tweak.Kind].PreviewAsync(tweak.Tweak)).DisplayLine); }
                catch (Exception ex) { lines.Add($"• {tweak.Name}: erro na prévia ({ex.Message})"); }
            }
        }
        else
        {
            lines.Add("SESSÃO DE JOGO: nada selecionado.");
        }

        lines.Add("");
        lines.Add("Confirmar executa as ações acima. A limpeza é permanente; a sessão pode ser encerrada depois.");
        PreviewDetails.Text = string.Join("\n", lines);
    }

    private async Task ExecuteAsync()
    {
        NextButton.IsEnabled = false;
        BackButton.IsEnabled = false;
        CloseButton.IsEnabled = false;

        var cleanup = SelectedCleanup();
        var tweaks = SelectedTweaks();
        var lines = new List<string>();
        try
        {
            if (cleanup.Length > 0)
            {
                var result = await CleanupActionService.RunAsync(_scan!,
                    cleanup.Select(item => item.Label).ToArray());
                lines.Add("LIMPEZA");
                lines.Add(result.Summary.Replace("\n", "  |  "));
                lines.Add("");
            }

            if (tweaks.Length > 0)
            {
                var session = await new GamingSessionService()
                    .StartAsync(tweaks.Select(item => item.Tweak).ToArray());
                lines.Add("SESSÃO DE JOGO");
                lines.Add(session.Message);
                lines.AddRange(session.Entries
                    .Where(entry => entry.State == ChangeStatus.Failed)
                    .Select(entry => $"• {entry.Action}: {entry.Error}"));
                if (session.Entries.Any(entry => entry.State is ChangeStatus.Verified or ChangeStatus.Applied))
                    lines.Add("A sessão continua ativa. Encerre em \"Preparar para jogar\" ou ao fechar o app.");
                lines.Add("");
            }

            lines.Add("Concluído. O que for reversível aparece no histórico para restauração individual.");
        }
        catch (Exception ex)
        {
            lines.Add("Falha ao executar: " + ex.Message);
            lines.Add("A limpeza pode ter sido concluída parcialmente e a sessão pode ter ficado aberta. " +
                      "Confira o histórico e, se necessário, use \"Encerrar e restaurar\".");
        }
        finally
        {
            CloseButton.IsEnabled = true;
        }

        ResultDetails.Text = string.Join("\n", lines);
    }

    // ---------------------------------------------------------------- smoke de interface

    public void RenderStepsTo(string directory)
    {
        Directory.CreateDirectory(directory);
        _scan = new CleanupScan(DateTime.Now.AddHours(-24), new[]
        {
            new CleanupCategoryResult("Temp do usuário", new[] { @"C:\Users\Exemplo\AppData\Local\Temp" }, 1240, 2_147_483_648L, CleanupRisk.Safe, true, ""),
            new CleanupCategoryResult("Temp do Windows", new[] { @"C:\Windows\Temp" }, 388, 934_281_216L, CleanupRisk.Safe, true, ""),
            new CleanupCategoryResult("Cache do Windows Update", new[] { @"C:\Windows\SoftwareDistribution\Download" }, 214, 651_234_304L, CleanupRisk.Safe, true, ""),
            new CleanupCategoryResult("Cache do Chrome", new[] { @"C:\Users\Exemplo\AppData\Local\Google\Chrome\User Data\Default\Cache", @"C:\Users\Exemplo\AppData\Local\Google\Chrome\User Data\Default\GPUCache" }, 902, 412_098_560L, CleanupRisk.Advanced, false, "Feche o Chrome antes; cookies, histórico e senhas não são tocados.")
        });
        _sessionPending = false;
        _diagnosticReady = true;
        LoadChoices();

        DiagnosticDetails.Text =
            "• Build do Windows: 19045\n• Edição do Windows: Professional 22H2\n" +
            "• Plano de energia: Alto desempenho\n" +
            "• Espaço livre em C:\\: 412,30 GB\n• Reinício pendente: não\n" +
            "• Arquivos temporários elegíveis: 1.842 (3,7 GB)\n• Sessão de jogo pendente: não";
        DiagnosticNote.Text = "Nenhuma alteração foi feita. O próximo passo apenas monta as escolhas.";
        PreviewDetails.Text =
            "LIMPEZA (permanente, não pode ser desfeita): 1.842 arquivo(s), 3,7 GB\n" +
            "• Temp do usuário\n• Temp do Windows\n• Cache do Windows Update\n\n" +
            "SESSÃO DE JOGO (temporária, restaurável): 9 ajuste(s)\n" +
            "• Plano de energia Ultimate Performance: Alto desempenho → Ultimate Performance\n" +
            "• Ativar Game Mode: já está no valor desejado (DWord=1)\n\n" +
            "Confirmar executa as ações acima. A limpeza é permanente; a sessão pode ser encerrada depois.";
        ResultDetails.Text =
            "LIMPEZA\nArquivos removidos: 1.842  |  Espaço liberado: 3,7 GB  |  Ignorados: 12\n\n" +
            "SESSÃO DE JOGO\nSessão iniciada. 9 ajuste(s) aplicado(s) e verificado(s).\n" +
            "A sessão continua ativa. Encerre em \"Preparar para jogar\" ou ao fechar o app.\n\n" +
            "Concluído. O que for reversível aparece no histórico para restauração individual.";

        foreach (var step in new[] { 1, 2, 3, 4 })
        {
            ShowStep(step);
            UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            Render(Path.Combine(directory, $"wizard-{step}.png"));
            File.WriteAllText(Path.Combine(directory, $"wizard-{step}.txt"), DumpVisibleText());
        }
    }

    private string DumpVisibleText()
    {
        var builder = new System.Text.StringBuilder();
        Walk((DependencyObject)Content, builder);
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

    private void Render(string path)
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
}
