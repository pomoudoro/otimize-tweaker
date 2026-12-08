# LUNYX — PC Performance Optimizer

Aplicativo desktop para Windows, com foco em diagnóstico, otimização segura e sessões de jogo mensuráveis. Validado em Windows 10 Pro 22H2 (build 19045).

## Estado atual

- [x] Interface desktop WPF com navegação simples
- [x] Diagnóstico local de Windows, CPU, GPU, RAM, disco, plano de energia, inicialização e processos
- [x] Aviso sobre o fim do suporte padrão do Windows 10
- [x] Prévia de limpeza ampliada: Temp do usuário e do Windows, cache do Windows Update, Delivery Optimization, WER, crash dumps, minidumps, logs de CBS/DISM e logs de instalação (arquivos com mais de 24 horas), além de caches de navegador, GPU, fontes, miniaturas e Prefetch como itens avançados desmarcados
- [x] Limpeza somente após confirmação explícita
- [x] Monitor de processos em modo somente leitura
- [x] Change Ledger local em JSON, com escopo, reversibilidade, estados e detalhes
- [x] Registro da limpeza como ação permanente e irreversível
- [x] Central de histórico separando ações permanentes e temporárias
- [x] Backup real antes de alterar: valor de registro, serviço, tarefa agendada, plano de energia, timer e prioridade de processo, com manifesto e hash SHA-256
- [x] Executor de restauração por tipo de alteração, com verificação antes/depois
- [x] Restauração individual com detecção de conflito (nunca sobrescreve mudança alheia)
- [x] Dry-run: prévia "valor atual → desejado" antes de iniciar a sessão
- [x] Seleção granular com opções recomendadas pré-marcadas (sessão e limpeza)
- [x] Wizard "Otimizar agora" em 4 etapas (diagnóstico, escolhas com preset, prévia, resultado)
- [x] Perfil por jogo com seletor de executável
- [x] Gaming Session com início/fim e reversão de ajustes temporários
- [x] Recuperação de sessão após encerramento inesperado do aplicativo
- [x] Duplicados por tamanho + SHA-256, com quarentena, restauração e purga
- [x] Manutenção do sistema: Lixeira, hibernação, Reserved Storage, DISM (com /ResetBase opcional) e Windows.old, cada uma com confirmação própria
- [x] Serviços, telemetria e tarefas agendadas com perfil "Gaming Clean" reversível, backup e restauração em lote
- [x] MMCSS, throttling de rede, Nagle por interface ativa e timer resolution de 0,5 ms na sessão
- [x] Detecção automática de jogo com sessão automática e prioridade de processo
- [x] HAGS, efeitos visuais e gerenciador de inicialização com backup
- [x] Benchmark de frametime via PresentMon (opcional, não incluso)
- [x] Comparação A/B automática: mede sem sessão, aplica a Gaming Session, mede de novo e mostra o delta
- [x] Verificação de divergência (drift) do histórico
- [x] Perfil por jogo: GPU dedicada + fullscreen exclusivo por executável, permanente e restaurável
- [x] Exportação dos backups em ZIP e retenção de backups antigos
- [x] Modo resgate por linha de comando (`LUNYX-RESCUE.bat`)
- [x] Instância única e lock de arquivo entre processos
- [x] Primeira execução guiada com diagnóstico opcional
- [x] Glossário embutido e filtros do histórico
- [x] DPI PerMonitorV2, layout arredondado e nomes de acessibilidade
- [x] Testes automatizados dos serviços
- [x] Smoke de interface renderizando todas as páginas em PNG + texto
- [x] Snapshot do sistema com comparação entre capturas
- [x] Presets de sessão por intenção (Competitivo, Equilibrado, Áudio/produção) e rótulo de evidência por tweak (comprovado, situacional, baixo impacto, evidência fraca)
- [x] Detecção somente leitura de jogos instalados (Steam, Epic e GOG) para preencher perfil/watcher
- [x] Relatório HTML local único (snapshot, histórico e benchmarks A/B) para suporte e comparação
- [x] Verificação manual de atualizações via GitHub Releases (só sob clique; nenhum dado do PC é enviado)
- [x] CI no GitHub Actions (build + testes em runner Windows a cada push/pull request)
- [x] UX para leigo: tema escuro consistente (botões e caixas de seleção legíveis inclusive desabilitados), sidebar sem cortes, onboarding por objetivo com card de primeiros passos, página de jogo com passos numerados e atalhos, veredito em linguagem simples na análise e detecção de Valorant (Riot)

## Modelo de alterações

- **Permanente:** permanece aplicada ao encerrar uma sessão de jogo.
- **Temporária de sessão:** existe somente durante uma Gaming Session. Ao encerrar normalmente, o Lunyx restaura apenas os valores originais que ele próprio capturou e modificou.
- **Reversível:** só pode ser desfeita quando existe backup do estado original e um executor específico para aquela categoria.
- **Irreversível:** o aplicativo informa claramente que não pode restaurar o conteúdo removido. Não há promessa de recuperação de arquivos excluídos.
- O histórico fica em `%LOCALAPPDATA%\Lunyx\Data\change-ledger.json`.
- Os backups ficam em `%LOCALAPPDATA%\Lunyx\Backups\<id-da-entrada>\`, com `manifest.json` e hash de cada arquivo.
- O journal da sessão ativa fica em `%LOCALAPPDATA%\Lunyx\Data\active-session.json`.
- Os logs ficam em `%LOCALAPPDATA%\Lunyx\Logs\`.
- O ledger é gravado por substituição atômica do JSON, com versão de schema e migração do formato antigo. Se o JSON estiver corrompido, uma cópia com sufixo `.corrupt-data-hora` é preservada.

## Gaming Session

Inicia uma sessão temporária que aplica, com backup individual e verificação:

- plano de energia Ultimate Performance (restaura o plano ativo original);
- Game DVR e captura de apps desativados;
- fullscreen exclusivo respeitado;
- Game Mode ativo e Game Bar moderno desativado;
- apps em segundo plano suspensos;
- MMCSS: reserva multimídia reduzida, throttling de rede desligado e task Games em prioridade alta;
- Nagle desativado nas interfaces ativas (TcpAckFrequency/TCPNoDelay);
- resolução de timer de 0,5 ms enquanto a sessão durar.

Ao encerrar, cada valor é restaurado em ordem inversa. Se o aplicativo fechar inesperadamente, a próxima abertura detecta os ajustes pendentes e oferece restauração. Conflitos são reportados e nunca sobrescritos sem confirmação.

Presets por intenção ficam na mesma página: **Competitivo** marca tudo; **Equilibrado** remove Ultimate Performance e timer (menos calor/consumo); **Áudio/produção** remove a reserva multimídia zerada, a elevação da task Games e o timer (protege áudio/DPC). Desmarcar manualmente continua mandando. Cada tweak tem rótulo de evidência — COMPROVADO, SITUACIONAL, BAIXO IMPACTO ou EVIDÊNCIA FRACA — para separar ganho real de placebo provável.

## Perfil por jogo

Na página de sessão, informe o caminho completo de um executável para aplicar:

- preferência de GPU de alto desempenho (`UserGpuPreferences`);
- fullscreen exclusivo e, opcionalmente, `HIGHDPIAWARE` (`AppCompatFlags\Layers`).

São alterações permanentes e reversíveis, com backup, que aparecem no histórico para restauração individual. `HIGHDPIAWARE` só passa a valer após relogin.

## Manutenção do sistema

Na página de otimização, cada ação pede confirmação própria e exige administrador quando indicado:

- **Lixeira** — esvazia a lixeira; exclusão permanente.
- **Hibernação** — alterna `powercfg /h on|off`; desligada, remove o hiberfil.sys e quebra o Fast Startup.
- **Reserved Storage** — mostra o estado e permite liberar/reativar via DISM.
- **Component Store (DISM)** — `StartComponentCleanup`, com `/ResetBase` opcional e irreversível para updates.
- **Windows.old** — remove a pasta do Windows anterior; perde o rollback do upgrade.

Hibernação e Reserved Storage são alternáveis pelo próprio painel; as demais são irreversíveis e ficam registradas no histórico como tal.

## Serviços e telemetria

O painel "Serviços e telemetria" aplica um perfil Gaming Clean reversível:

- **Serviços** — DiagTrack e dmwappushservice (recomendados), SysMain, WSearch e WerSvc (opcionais).
- **Tarefas agendadas** — Compatibility Appraiser, ProgramDataUpdater, DmClient, QueueReporting e WinSAT.
- **Políticas** — telemetria, feed de atividades, conteúdo de consumidor, Delivery Optimization, ID de publicidade, busca/Bing, sugestões da Store e do menu Iniciar.

Cada item grava o estado original antes de alterar. A restauração é individual pelo histórico ou em lote pelo botão do painel. Itens que exigem administrador ficam desabilitados sem elevação.

## Detecção automática

Com um executável escolhido, o monitor (consulta a cada 5 s) detecta a abertura do jogo e:

- inicia a Gaming Session com os ajustes marcados;
- eleva a prioridade de CPU do processo (a prioridade de I/O é tentada e pode exigir administrador);
- ao fechar o jogo, restaura a prioridade e encerra a sessão.

Só funciona com o aplicativo aberto; se ele fechar, a recuperação normal da sessão assume.

O botão "Detectar jogos instalados" procura executáveis em Steam (`libraryfolders.vdf` + manifestos), Epic (manifestos `.item`), GOG (registro) e Riot/Valorant (caminho padrão e `RiotClientInstalls.json`), somente leitura, e preenche o caminho do perfil e do benchmark.

**Jornada Valorant (manual, sem automação):** em "Preparar para jogar", escolha o preset (Competitivo vem marcado), clique **Iniciar modo jogo**, confirme a prévia, abra o Valorant normalmente e, ao sair, volte ao Lunyx e clique **Encerrar e restaurar**. Com o modo automático ligado, os passos 2–3 acontecem sozinhos quando o jogo abre/fecha. O Lunyx não lê memória nem injeta nada no jogo — apenas ajusta configurações do Windows e a prioridade do processo.

## Gráficos, efeitos, inicialização e benchmark

- **HAGS** — mostra o estado de `HwSchMode` e alterna entre ativado/desativado. Requer reinício e administrador; reversível no histórico.
- **Efeitos visuais** — aplica "melhor desempenho" (animações e transparência) em lote, com restauração pelo histórico.
- **Inicialização** — lista entradas Run de HKCU/HKLM, permite desativar as desmarcadas com backup e restaurar depois; arquivos da pasta Inicializar são apenas listados.
- **Benchmark** — mede 60 s de frametime via PresentMon (FPS médio, 1% low, 0,1% low, P99 e desvio) e guarda as últimas medições. O PresentMon não é incluso nem baixado automaticamente; informe o caminho do executável.
- **A/B** — "A/B com/sem sessão (30 s ×2)": mede sem sessão, aplica os ajustes marcados, mede de novo, encerra/restaura a sessão e mostra o delta percentual de FPS médio e lows. Exige sessão limpa (sem pendência) e o jogo na mesma cena nas duas medições.
- **Relatório** — "Exportar relatório (HTML)" no histórico gera um arquivo único local com snapshot (se houver análise nesta sessão), comparações A/B, medições e o histórico de alterações.

## Primeira execução e acessibilidade

- Na primeira abertura, o Lunyx pergunta o objetivo em três botões grandes — **Quero jogar melhor** (vai para a página de jogo e oferece reabrir como administrador, com explicação), **Quero liberar espaço** (abre o wizard) ou **Só analisar meu PC** (diagnóstico somente leitura). Um card "Primeiros passos" fica na Visão geral até essa escolha ser feita.
- O glossário da barra lateral explica backup, restauração, conflito, quarentena, HAGS, MMCSS, Nagle, FSE, timer, drift e outros termos.
- O histórico tem filtro por Todos, Temporárias, Permanentes, Restauráveis, Conflitos e Restauradas.
- A interface é PerMonitorV2 (DPI), com layout arredondado, campos nomeados para automação e botões padrão/cancelar no wizard.

## Backups e quarentena

- Backups por alteração em `%LOCALAPPDATA%\Lunyx\Backups`, com manifesto e SHA-256.
- Exportação em ZIP pelo histórico, incluindo o ledger e os backups.
- Retenção manual: remove backups de entradas restauradas há mais de 30 dias e diretórios órfãos antigos.
- Duplicados vão para `%LOCALAPPDATA%\Lunyx\Quarantine`, com manifesto, restauração e purga explícita.

## Resgate

Se um ajuste deixar a interface inutilizável:

    .\LUNYX-RESCUE.bat

ou

    .\Lunyx.App\bin\Release\net10.0-windows\Lunyx.App.exe --rescue

O modo resgate restaura os ajustes temporários pendentes sem abrir a janela principal e informa o resultado.

## Segurança

- A Gaming Session altera valores de registro em HKCU e HKLM, o plano de energia ativo, serviços, tarefas agendadas e configurações de rede das interfaces ativas. Cada item tem backup individual e restauração própria.
- BCD não é alterado. Serviços, tarefas agendadas e rede fazem parte do perfil reversível "Serviços e telemetria" e da sessão de jogo, sempre com backup e restauração.
- Toda alteração passa por backup verificado antes da escrita.
- A restauração confere o estado atual: se outro programa ou o usuário mudou o valor, a entrada vira **Conflito** e nada é sobrescrito. O timer resolution é um recurso global e volátil: a restauração apenas libera a requisição feita pelo Lunyx, sem sobrescrever pedidos de outros processos.
- A análise não modifica o sistema.
- A limpeza cobre Temp do usuário e do Windows, cache do Windows Update, Delivery Optimization, WER, crash dumps, minidumps, logs de CBS/DISM e logs de instalação, sempre com mais de 24 horas, ignorando arquivos em uso, sem permissão e caminhos de reparse point. Caches de navegador, shader de GPU, fontes, miniaturas e Prefetch existem como categorias **avançadas**, desmarcadas por padrão e com aviso próprio; quando marcadas, são apagadas.
- Não apaga Downloads, Documentos, a Lixeira nem arquivos recentes. Caches de navegador, Prefetch e shader só são removidos se a categoria avançada correspondente for marcada.
- Duplicados encontrados são movidos para a quarentena em `%LOCALAPPDATA%\Lunyx\Quarantine`, nunca apagados direto. O hash é recalculado antes de mover; só a purga explícita da quarentena libera espaço.
- Backups de registro incluem um export `.reg` da chave que contém o valor alterado, útil para resgate manual. Ele fica apenas em `%LOCALAPPDATA%\Lunyx\Backups`, com ACL do usuário, e não é enviado para fora.
- Nenhum dado do computador é enviado para fora. A única saída de rede é a verificação manual de atualizações ("Verificar atualizações" na barra lateral), feita só quando você clica; ela apenas consulta a última release no GitHub.
- Não existe botão de restauração universal: cada reversão exige backup e rotina própria validada.

## Requisitos

- Windows 10/11 x64 (validado em Windows 10 Pro 22H2, build 19045)
- Baixando o `Lunyx.App.exe` da seção Releases: nenhum runtime separado é necessário (exe único autossuficiente)
- Para compilar a partir do código: .NET 10 SDK

## Baixar e abrir (sem instalar nada)

1. Baixe `Lunyx.App.exe` na página de Releases deste repositório.
2. Dê dois cliques no arquivo. Se o Windows mostrar um aviso de proteção (o exe não é assinado), clique em **Mais informações → Executar assim mesmo**.
3. Na primeira tela, escolha seu objetivo: **Quero jogar melhor**, **Quero liberar espaço** ou **Só analisar meu PC**.

Nada é instalado no sistema: o Lunyx guarda histórico, backups e logs apenas em `%LOCALAPPDATA%\Lunyx`.

## Executar

Na raiz do projeto:

    .\LUNYX.bat

Ou, a partir da pasta `Lunyx.App`:

    dotnet run

## Testar

    dotnet test .\Lunyx.Tests\Lunyx.Tests.csproj -c Release

Smoke de interface (gera PNG e um dump de texto de cada página, sem exibir janelas):

    .\Lunyx.App\bin\Release\net10.0-windows\Lunyx.App.exe --ui-smoke C:\caminho\de\saida

## Publicar

    dotnet publish .\Lunyx.App\Lunyx.App.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true

O build inicial é para validação local. A compatibilidade, o comportamento de limpeza e o diagnóstico devem ser testados em Windows 10 22H2 antes de distribuir a terceiros.
