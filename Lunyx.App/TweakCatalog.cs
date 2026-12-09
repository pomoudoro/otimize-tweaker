using Microsoft.Win32;

namespace Lunyx.App;

public static class TweakCatalog
{
    public static IReadOnlyList<TweakDefinition> SessionTweaks { get; } = new TweakDefinition[]
    {
        new("session.power.ultimate", "Plano de energia Ultimate Performance", "Energia",
            "Ativa o plano de máximo desempenho durante a sessão e devolve o plano original ao encerrar.",
            ChangeKind.PowerPlan, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new PowerPlanTweakPayload("e9a42b02-d5df-448d-aa00-03f14749eb61"), TweakEvidence.Situational),

        new("session.gamedvr.enabled", "Desativar gravação do Game DVR", "Jogos",
            "Impede a captura em segundo plano do Game DVR durante a sessão.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", @"System\GameConfigStore", "GameDVR_Enabled",
                RegistryValueKind.DWord, 0), TweakEvidence.Proven),

        new("session.gamedvr.appcapture", "Desativar captura de apps", "Jogos",
            "Desliga a captura automática de clipes de aplicativos.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR",
                "AppCaptureEnabled", RegistryValueKind.DWord, 0), TweakEvidence.Proven),

        new("session.gamedvr.fse", "Honrar fullscreen exclusivo", "Jogos",
            "Faz o Windows respeitar o fullscreen exclusivo do jogo e evita a composição forçada.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", @"System\GameConfigStore", "GameDVR_FSEBehaviorMode",
                RegistryValueKind.DWord, 2), TweakEvidence.Situational),

        new("session.gamedvr.fse.honor", "Honrar preferência de FSE", "Jogos",
            "Mantém a preferência do jogo para fullscreen exclusivo.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode",
                RegistryValueKind.DWord, 1), TweakEvidence.Situational),

        new("session.gamedvr.fse.dxgi", "Compatibilidade DXGI em FSE", "Jogos",
            "Evita a otimização de fullscreen em janela para jogos DXGI.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", @"System\GameConfigStore",
                "GameDVR_DXGIHonorFSEWindowsCompatible", RegistryValueKind.DWord, 1), TweakEvidence.Situational),

        new("session.gamemode", "Ativar Game Mode", "Jogos",
            "Garante o modo jogo do Windows ativo durante a sessão.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled",
                RegistryValueKind.DWord, 1), TweakEvidence.Situational),

        new("session.gamebar.nexus", "Desativar Game Bar moderno", "Jogos",
            "Evita o painel da Game Bar durante o jogo.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled",
                RegistryValueKind.DWord, 0), TweakEvidence.Situational),

        new("session.background.apps", "Bloquear apps da Store em segundo plano", "Sistema",
            "Impede que apps da Store continuem rodando em segundo plano durante a sessão. " +
            "Para navegadores e sincronização já abertos, use a opção de suspender apps detectados.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU",
                @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications",
                "GlobalUserDisabled", RegistryValueKind.DWord, 1), TweakEvidence.Situational),

        new("session.mmcss.responsiveness", "Liberar CPU para o jogo (reserva multimídia)", "Scheduler",
            "SystemResponsiveness = 0 libera a CPU reservada para multimídia. Pode afetar áudio em alguns sistemas.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKLM",
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
                "SystemResponsiveness", RegistryValueKind.DWord, 0), TweakEvidence.Situational),

        new("session.mmcss.throttling", "Remover limite de rede do Windows", "Rede",
            "NetworkThrottlingIndex = 0xFFFFFFFF remove o limite de pacotes por milissegundo.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKLM",
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
                "NetworkThrottlingIndex", RegistryValueKind.DWord, unchecked((int)0xFFFFFFFF)), TweakEvidence.PlaceboLikely),

        new("session.mmcss.games.gpu", "Prioridade de vídeo para jogos", "Scheduler",
            "Aumenta a prioridade de GPU da task Games do MMCSS.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKLM",
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
                "GPU Priority", RegistryValueKind.DWord, 8), TweakEvidence.PlaceboLikely),

        new("session.mmcss.games.priority", "Prioridade de CPU para o jogo", "Scheduler",
            "Aumenta a prioridade de CPU da task Games do MMCSS.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKLM",
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
                "Priority", RegistryValueKind.DWord, 6), TweakEvidence.LowImpact),

        new("session.mmcss.games.category", "Agendamento do jogo em alta prioridade", "Scheduler",
            "Coloca a task Games na categoria High do MMCSS.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKLM",
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
                "Scheduling Category", RegistryValueKind.String, "High"), TweakEvidence.LowImpact),

        new("session.mmcss.games.sfio", "Prioridade de leitura do jogo (disco)", "Scheduler",
            "Coloca a task Games em prioridade alta de I/O no MMCSS.",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKLM",
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
                "SFIO Priority", RegistryValueKind.String, "High"), TweakEvidence.PlaceboLikely),

        new("session.timer", "Resolução do timer em 0,5 ms", "Sistema",
            "Pede resolução de timer de 0,5 ms enquanto a sessão durar; é devolvida ao encerrar e liberada pelo Windows se o app fechar.",
            ChangeKind.TimerResolution, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new TimerResolutionTweakPayload(5000), TweakEvidence.Situational)
    };

    public static IReadOnlyList<TweakDefinition> BuildSessionTweaks() =>
        SessionTweaks.Concat(NetworkTweaks.BuildInterfaceTweaks()).ToArray();
}
