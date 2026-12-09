using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Lunyx.App;

public partial class App : Application
{
    private SingleInstance? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.EnsureDirectories();
        AppLog.Info($"Lunyx iniciado. Args: {string.Join(' ', e.Args)}");

        // O modo resgate precisa funcionar mesmo com a instância principal aberta
        // (por exemplo, se a interface travou). O FileLock do ledger serializa o acesso.
        if (e.Args.Any(arg => string.Equals(arg, "--rescue", StringComparison.OrdinalIgnoreCase)))
        {
            RunRescue();
            return;
        }

        _singleInstance = new SingleInstance(@"Local\Lunyx.App.SingleInstance");
        if (!_singleInstance.IsFirst)
        {
            MessageBox.Show("O Lunyx já está aberto nesta sessão do Windows.", "Lunyx",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        RegisterExceptionHandlers();

        if (e.Args.Length > 0 && string.Equals(e.Args[0], "--ui-smoke", StringComparison.OrdinalIgnoreCase))
        {
            RunUiSmoke(e.Args.Length > 1 ? e.Args[1] : Path.Combine(Path.GetTempPath(), "lunyx-ui-smoke"));
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    /// <summary>Libera o mutex antes de relançar elevado, evitando a corrida com a nova instância.</summary>
    public void ReleaseSingleInstance()
    {
        _singleInstance?.Dispose();
        _singleInstance = null;
    }

    /// <summary>Readquire o mutex se a elevação for cancelada.</summary>
    public void ReacquireSingleInstance()
    {
        if (_singleInstance is not null) return;
        _singleInstance = new SingleInstance(@"Local\Lunyx.App.SingleInstance");
        if (!_singleInstance.IsFirst)
        {
            AppLog.Warn("Não foi possível readquirir a instância única após cancelar a elevação.");
            _singleInstance.Dispose();
            _singleInstance = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void RegisterExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Exceção não tratada na interface", args.Exception);
            MessageBox.Show(
                "Ocorreu um erro inesperado. Os detalhes foram gravados no log local.\n\n" + args.Exception.Message,
                "Lunyx", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Exceção não tratada", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Exceção de tarefa não observada", args.Exception);
            args.SetObserved();
        };
    }

    private void RunRescue()
    {
        try
        {
            var state = Task.Run(() => RecoveryService.InspectAsync()).GetAwaiter().GetResult();
            if (!state.HasPending)
            {
                MessageBox.Show("Nada pendente para restaurar.", "Lunyx - resgate",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(0);
                return;
            }

            var result = Task.Run(() => new GamingSessionService().EndAsync()).GetAwaiter().GetResult();
            MessageBox.Show(result.Message + "\n\nO histórico local foi atualizado.",
                "Lunyx - resgate", MessageBoxButton.OK,
                result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            Shutdown(result.Success ? 0 : 1);
        }
        catch (Exception ex)
        {
            AppLog.Error("Modo resgate falhou", ex);
            MessageBox.Show("Falha no modo resgate: " + ex.Message,
                "Lunyx - resgate", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void RunUiSmoke(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var window = new MainWindow
            {
                RenderMode = true,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false
            };
            window.Show();
            window.UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            var report = new List<string>();
            window.RenderPagesTo(directory, report);

            // Segunda passada no menor tamanho suportado: é onde o layout quebra primeiro.
            window.Width = 1040;
            window.Height = 660;
            window.UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            var compact = Path.Combine(directory, "compact");
            window.RenderPagesTo(compact, report);

            File.WriteAllText(Path.Combine(directory, "layout-report.txt"),
                report.Count == 0 ? "sem problemas de layout ou acessibilidade" : string.Join("\n", report));

            var wizard = new OptimizeWizardWindow
            {
                RenderMode = true,
                Owner = window,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false
            };
            wizard.Show();
            wizard.UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            wizard.RenderStepsTo(Path.Combine(directory, "wizard"));
            wizard.Close();

            var glossary = new GlossaryWindow
            {
                Owner = window,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false
            };
            glossary.Show();
            glossary.UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            glossary.RenderTo(Path.Combine(directory, "glossary.png"));
            glossary.Close();

            window.Close();
            AppLog.Info($"UI smoke concluído em {directory}");
            Shutdown(report.Any(line => line.Contains("scroll horizontal")) ? 2 : 0);
        }
        catch (Exception ex)
        {
            AppLog.Error("UI smoke falhou", ex);
            Shutdown(1);
        }
    }
}
