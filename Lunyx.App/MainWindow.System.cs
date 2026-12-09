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
}
