namespace Lunyx.App;

public enum SessionPreset
{
    Competitive,
    Balanced,
    AudioProduction,
    Custom
}

/// <summary>
/// Presets de intenção para a sessão de jogo. O Competitive é o conjunto completo;
/// os demais só desmarcam tweaks cujo custo (calor/bateria, áudio/DPC) o perfil evita.
/// Desmarcar manualmente continua mandando: preset é ponto de partida, não trava.
/// </summary>
public static class SessionPresets
{
    private static readonly HashSet<string> BalancedExcluded = new(StringComparer.Ordinal)
    {
        "session.power.ultimate",
        "session.timer"
    };

    private static readonly HashSet<string> AudioExcluded = new(StringComparer.Ordinal)
    {
        "session.mmcss.responsiveness",
        "session.mmcss.games.gpu",
        "session.mmcss.games.priority",
        "session.mmcss.games.category",
        "session.mmcss.games.sfio",
        "session.timer"
    };

    public static string Name(SessionPreset preset) => preset switch
    {
        SessionPreset.Competitive => "Competitivo (FPS máximo)",
        SessionPreset.Balanced => "Equilibrado (menos calor/ruído)",
        SessionPreset.AudioProduction => "Áudio/produção (protege DPC)",
        SessionPreset.Custom => "Personalizado",
        _ => "Personalizado"
    };

    public static string Description(SessionPreset preset) => preset switch
    {
        SessionPreset.Competitive => "Todos os ajustes da sessão marcados, incluindo Ultimate Performance e timer 0,5 ms.",
        SessionPreset.Balanced => "Remove Ultimate Performance e o timer: menos calor, menos consumo, sem travar clock em idle.",
        SessionPreset.AudioProduction => "Remove a reserva multimídia zerada, a elevação da task Games e o timer: protege áudio e DPC sob carga de produção.",
        SessionPreset.Custom => "Seleção manual atual dos ajustes.",
        _ => "Seleção manual atual dos ajustes."
    };

    public static bool Includes(SessionPreset preset, string tweakId) => preset switch
    {
        SessionPreset.Balanced => !BalancedExcluded.Contains(tweakId),
        SessionPreset.AudioProduction => !AudioExcluded.Contains(tweakId),
        _ => true
    };

    public static IReadOnlyList<TweakDefinition> Filter(IReadOnlyList<TweakDefinition> tweaks, SessionPreset preset) =>
        tweaks.Where(tweak => Includes(preset, tweak.Id)).ToArray();
}
