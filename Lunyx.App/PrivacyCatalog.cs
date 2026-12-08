using Microsoft.Win32;

namespace Lunyx.App;

public sealed record PrivacyTweak(string Group, TweakDefinition Tweak, bool Recommended,
    bool RequiresAdmin, string Impact);

public static class PrivacyCatalog
{
    public const string Category = "Serviços e telemetria";

    public static IReadOnlyList<PrivacyTweak> Items { get; } = Build();

    private static IReadOnlyList<PrivacyTweak> Build()
    {
        var items = new List<PrivacyTweak>();

        void Service(string id, string name, string description, string service,
            bool recommended, string impact, TweakEvidence evidence = TweakEvidence.LowImpact) =>
            items.Add(new PrivacyTweak("Serviços", new TweakDefinition(id, name, Category,
                description, ChangeKind.ServiceStartup, ChangeScope.Permanent,
                ChangeReversibility.Reversible,
                new ServiceTweakPayload(service, ServiceStartMode.Disabled), evidence), recommended, true, impact));

        void ScheduledTask(string id, string name, string taskPath, bool recommended, string impact) =>
            items.Add(new PrivacyTweak("Tarefas", new TweakDefinition(id, name, Category,
                "Desativa a tarefa agendada " + name + ".", ChangeKind.ScheduledTask,
                ChangeScope.Permanent, ChangeReversibility.Reversible,
                new ScheduledTaskTweakPayload(taskPath, false)), recommended, true, impact));

        void Policy(string id, string name, string description, string hive, string keyPath,
            string valueName, RegistryValueKind kind, object data, bool recommended, string impact) =>
            items.Add(new PrivacyTweak("Políticas", new TweakDefinition(id, name, Category,
                description, ChangeKind.RegistryValue, ChangeScope.Permanent,
                ChangeReversibility.Reversible,
                new RegistryTweakPayload(hive, keyPath, valueName, kind, data)), recommended,
                hive.Equals("HKLM", StringComparison.OrdinalIgnoreCase), impact));

        Service("privacy.diagtrack", "Desativar DiagTrack",
            "Interrompe o serviço de telemetria Connected User Experiences.",
            "DiagTrack", true, "Reduz envio de dados de uso; o Windows continua funcionando.", TweakEvidence.Situational);
        Service("privacy.dmwappush", "Desativar WAP Push",
            "Interrompe o dmwappushservice, usado por telemetria e mensagens.",
            "dmwappushservice", true, "Menos um serviço em segundo plano.");
        Service("privacy.sysmain", "Desativar SysMain",
            "Desliga o Superfetch.", "SysMain", false,
            "Costuma ajudar em SSD; pode piorar o carregamento em HDD.", TweakEvidence.Situational);
        Service("privacy.wsearch", "Desativar WSearch",
            "Desliga a indexação de arquivos.", "WSearch", false,
            "Perde a busca de arquivos no menu Iniciar.");
        Service("privacy.wersvc", "Desativar WerSvc",
            "Desliga os relatórios de erro do Windows.", "WerSvc", false,
            "Sem relatórios de erro.");

        ScheduledTask("privacy.task.compat", "Desativar Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            true, "Menos coleta de compatibilidade.");
        ScheduledTask("privacy.task.programdata", "Desativar ProgramDataUpdater",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            true, "Menos coleta de dados de programas.");
        ScheduledTask("privacy.task.dmclient", "Desativar DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            true, "Menos coleta de feedback.");
        ScheduledTask("privacy.task.wer", "Desativar QueueReporting",
            @"\Microsoft\Windows\Windows Error Reporting\QueueReporting",
            true, "Menos envio de relatórios de erro.");
        ScheduledTask("privacy.task.winsat", "Desativar WinSAT",
            @"\Microsoft\Windows\Maintenance\WinSAT",
            true, "Evita a avaliação de desempenho do Windows.");

        Policy("privacy.telemetry.policy", "AllowTelemetry = 0",
            "Aplica a política de telemetria mínima.",
            "HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "AllowTelemetry", RegistryValueKind.DWord, 0, true, "Telemetria no nível mínimo.");
        Policy("privacy.telemetry.feedback", "Desativar notificações de feedback",
            "Impede notificações de feedback do Windows.",
            "HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "DoNotShowFeedbackNotifications", RegistryValueKind.DWord, 1, true, "Sem pedidos de feedback.");
        Policy("privacy.activity.feed", "Desativar feed de atividades",
            "Desativa o feed de atividades do Windows.",
            "HKLM", @"SOFTWARE\Policies\Microsoft\Windows\System",
            "EnableActivityFeed", RegistryValueKind.DWord, 0, true, "Sem histórico de atividades.");
        Policy("privacy.activity.publish", "Não publicar atividades",
            "Impede a publicação de atividades do usuário.",
            "HKLM", @"SOFTWARE\Policies\Microsoft\Windows\System",
            "PublishUserActivities", RegistryValueKind.DWord, 0, true, "Menos dados de atividade.");
        Policy("privacy.activity.upload", "Não enviar atividades",
            "Impede o envio de atividades para a Microsoft.",
            "HKLM", @"SOFTWARE\Policies\Microsoft\Windows\System",
            "UploadUserActivities", RegistryValueKind.DWord, 0, true, "Menos dados de atividade.");
        Policy("privacy.consumer.features", "Desativar apps e dicas sugeridas",
            "Desliga recursos de consumidor, dicas e apps sugeridos.",
            "HKLM", @"SOFTWARE\Policies\Microsoft\Windows\CloudContent",
            "DisableWindowsConsumerFeatures", RegistryValueKind.DWord, 1, true, "Menos conteúdo promocional.");
        Policy("privacy.do.mode", "Delivery Optimization: somente HTTP",
            "Evita compartilhamento P2P de atualizações.",
            "HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization",
            "DODownloadMode", RegistryValueKind.DWord, 0, true, "Sem upload P2P de updates.");
        Policy("privacy.advertising.id", "Desativar ID de publicidade",
            "Desliga o ID de publicidade por usuário.",
            "HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled", RegistryValueKind.DWord, 0, true, "Sem ID de publicidade.");
        Policy("privacy.search.bing", "Desativar Bing no menu Iniciar",
            "Remove resultados da web da busca do menu Iniciar.",
            "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Search",
            "BingSearchEnabled", RegistryValueKind.DWord, 0, true, "Busca local no menu Iniciar.");
        Policy("privacy.store.suggestions", "Desativar apps sugeridos da Store",
            "Impede a instalação silenciosa de apps sugeridos.",
            "HKCU", @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SilentInstalledAppsEnabled", RegistryValueKind.DWord, 0, true, "Sem apps instalados sem pedir.");
        Policy("privacy.start.suggestions", "Desativar sugestões no menu Iniciar",
            "Remove sugestões do painel Iniciar.",
            "HKCU", @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SystemPaneSuggestionsEnabled", RegistryValueKind.DWord, 0, true, "Menu Iniciar mais limpo.");
        Policy("privacy.sync.notifications", "Desativar notificações de sincronização",
            "Remove avisos de sync do provedor no Explorer.",
            "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "ShowSyncProviderNotifications", RegistryValueKind.DWord, 0, true, "Menos avisos no Explorer.");

        return items;
    }
}
