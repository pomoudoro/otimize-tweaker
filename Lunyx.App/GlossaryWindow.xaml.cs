using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunyx.App;

public sealed record GlossaryTerm(string Term, string Definition);

public partial class GlossaryWindow : Window
{
    public GlossaryWindow()
    {
        InitializeComponent();
        TermList.ItemsSource = new[]
        {
            new GlossaryTerm("Backup", "Cópia fiel do valor original gravada antes de qualquer alteração. Fica em %LOCALAPPDATA%\\Lunyx\\Backups, com hash de integridade."),
            new GlossaryTerm("Restauração", "Devolver ao sistema o valor original capturado no backup. É sempre individual e verificada antes e depois."),
            new GlossaryTerm("Conflito", "O valor atual mudou depois que o Lunyx aplicou o ajuste. O app avisa e não sobrescreve sem você confirmar."),
            new GlossaryTerm("Quarentena", "Pasta para onde vão arquivos duplicados em vez de serem apagados. Pode restaurar ou esvaziar depois."),
            new GlossaryTerm("Permanente", "Alteração que continua aplicada depois de encerrar uma sessão de jogo."),
            new GlossaryTerm("Temporária de sessão", "Alteração que existe só durante a Gaming Session e é restaurada ao encerrar."),
            new GlossaryTerm("Irreversível", "Ação sem backup restaurável, como apagar arquivos. O app avisa antes e não promete recuperação."),
            new GlossaryTerm("HAGS", "Hardware-Accelerated GPU Scheduling: agendamento de GPU por hardware. Requer reinício e pode ajudar ou piorar, dependendo do sistema."),
            new GlossaryTerm("MMCSS", "Serviço de agendamento multimídia do Windows. Os ajustes mudam a reserva de CPU e a prioridade das tarefas de jogo."),
            new GlossaryTerm("Nagle", "Algoritmo que agrupa pacotes pequenos. Desligado (TcpNoDelay/TcpAckFrequency), reduz atraso de rede, não aumenta FPS."),
            new GlossaryTerm("FSE", "Fullscreen exclusivo. É o modo de tela cheia que evita a composição do Windows."),
            new GlossaryTerm("Timer resolution", "Granularidade do timer do sistema. Mais fina pode reduzir jitter de frametime; é devolvida ao encerrar."),
            new GlossaryTerm("SystemResponsiveness", "Reserva de CPU do Windows para multimídia. Zero libera mais CPU para o jogo, mas pode afetar áudio."),
            new GlossaryTerm("Drift", "Quando um ajuste registrado muda por fora (Windows Update, outro app). A verificação do histórico detecta isso.")
        };
    }

    public void RenderTo(string path)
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

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
