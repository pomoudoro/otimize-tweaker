# LUNYX — PC Performance Optimizer

![Release](https://img.shields.io/github/v/release/pomoudoro/otimize-tweaker?style=flat-square&color=72E0C1)
![CI](https://img.shields.io/github/actions/workflow/status/pomoudoro/otimize-tweaker/build-test.yml?style=flat-square&label=build%20%2B%20testes)
![Windows](https://img.shields.io/badge/Windows-10%2022H2%20%2F%2011-0078D6?style=flat-square)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square)
![Downloads](https://img.shields.io/github/downloads/pomoudoro/otimize-tweaker/total?style=flat-square&color=72E0C1)

> **O tweaker que prova o que fez — e desfaz o que não prestou.**
>
> Diagnóstico, limpeza, modo jogo temporário e benchmark A/B para Windows 10 22H2, com backup
> verificado de **cada** alteração antes de aplicar. Nada é aplicado sem confirmação sua.

| 🛡️ Seguro e reversível | 📊 Mensurável | 🔒 Local e privado |
|---|---|---|
| Backup com SHA-256 antes de escrever qualquer valor | Benchmark A/B em rodadas alternadas, com delta contra o ruído | Nenhum dado sai do PC; só a checagem manual de updates usa a rede |
| Restauração individual com detecção de conflito | FPS médio, 1% low, 0,1% low e frametime (PresentMon) | Histórico, backups e logs ficam só em `%LOCALAPPDATA%\Lunyx` |
| Modo resgate por linha de comando se a interface travar | Relatório HTML único para comparar antes/depois | Sem conta, sem instalação, sem serviços residentes |

---

## 📑 Índice

- [🚀 Baixar e abrir em 2 minutos](#-baixar-e-abrir-em-2-minutos)
- [🎮 Para quem joga](#-para-quem-joga)
- [✅ O que o Lunyx faz](#-o-que-o-lunyx-faz)
- [🛡️ Segurança e reversibilidade](#️-segurança-e-reversibilidade)
- [📊 Benchmark A/B](#-benchmark-ab)
- [🧹 Limpeza e espaço em disco](#-limpeza-e-espaço-em-disco)
- [🗂️ Onde o Lunyx guarda as coisas](#️-onde-o-lunyx-guarda-as-coisas)
- [❓ Perguntas frequentes](#-perguntas-frequentes)
- [🛠️ Para desenvolvedores](#️-para-desenvolvedores)
- [🚧 Estado e requisitos](#-estado-e-requisitos)

---

## 🚀 Baixar e abrir em 2 minutos

Não precisa instalar nada nem ter o .NET separado: a release é um **exe único autossuficiente**.

1. Baixe **`Lunyx.App.exe`** na [página de Releases](https://github.com/pomoudoro/otimize-tweaker/releases/latest).
2. Dê **dois cliques** no arquivo.
   > [!NOTE]
   > O exe não é assinado digitalmente. Se o Windows mostrar um aviso azul, clique em
   > **Mais informações → Executar assim mesmo**.
3. Na primeira tela, escolha seu objetivo:
   - 🎮 **Quero jogar melhor** → vai direto para o modo jogo
   - 🧹 **Quero liberar espaço** → abre o assistente de otimização
   - 🔍 **Só analisar meu PC** → diagnóstico somente leitura

> [!TIP]
> Nada fica instalado no sistema. Para “desinstalar”, apague o exe e a pasta
> `%LOCALAPPDATA%\Lunyx` (histórico e backups). Suas configurações do Windows só mudam
> se você confirmar — e as reversíveis voltam pelo histórico ou pelo modo resgate.

---

## 🎮 Para quem joga

### Modo jogo em 3 passos

```text
1. Escolha o perfil        →  Competitivo · Equilibrado · Áudio/produção
2. Clique em               →  "Iniciar modo jogo" e confirme a prévia
3. Abra seu jogo           →  ao sair, "Encerrar e restaurar" e tudo volta ao normal
```

O modo jogo é **temporário**:

- ✅ Aplica os ajustes marcados (energia, captura, rede, timer…) só durante a sessão
- ✅ Salva o valor original de cada item **antes** de alterar
- ✅ Restaura tudo ao encerrar — inclusive se o app fechar no meio (recuperação na próxima abertura)
- ✅ Nunca sobrescreve uma mudança feita por outro programa: isso vira **Conflito**, para você decidir

### Perfis por intenção

| Perfil | Para quem | O que muda |
|---|---|---|
| 🎮 **Competitivo** | Máximo desempenho | Tudo marcado, incluindo Ultimate Performance e timer 0,5 ms |
| 🌿 **Equilibrado** | Menos calor e ruído | Sem Ultimate Performance e sem timer |
| 🎧 **Áudio/produção** | Quem produz/grava áudio | Protege DPC: sem reserva multimídia zerada, sem elevação da task Games e sem timer |

### Ligar sozinho quando o jogo abrir

Cadastre o executável uma vez (detecção automática acha jogos de **Steam, Epic, GOG e Riot/Valorant**) e ligue o modo automático: o Lunyx inicia a sessão e eleva a prioridade do jogo ao abrir — e restaura tudo ao fechar.

> [!IMPORTANT]
> O Lunyx **não lê memória nem injeta nada no jogo**. Ele só ajusta configurações do Windows
> (registro, energia, serviços, rede) e a prioridade do processo. Mesmo assim, anti-cheats
> variam: o modo automático é opcional e a sessão manual funciona em qualquer jogo.

### Honestidade sobre FPS e input lag

Tweaks de sistema não transformam GPU-bound em outra categoria de placa. O ganho real e
esperado é em **consistência**: frametimes mais estáveis, 1%/0,1% lows maiores e menos
travadinhas — além de poucos ms de latência em cenários CPU-bound. Por isso cada tweak tem
um rótulo de evidência na tela:

- ✅ **COMPROVADO** — overhead real removido (ex.: captura do Game DVR)
- 🎯 **SITUACIONAL** — ajuda em alguns PCs/jogos (ex.: timer 0,5 ms, Ultimate Performance)
- 🔸 **BAIXO IMPACTO** — efeito pequeno na maioria dos casos
- ⚠️ **EVIDÊNCIA FRACA** — placebo provável no Windows atual, mantido por compatibilidade

E o benchmark A/B abaixo mostra o número **da sua máquina**, não o de um vídeo qualquer.
Ele repete rodadas alternadas e publica o ruído entre elas: quando o delta fica dentro do
ruído, o veredito diz isso em vez de vender ganho.

---

## ✅ O que o Lunyx faz

### 🔍 Diagnóstico (somente leitura — não altera nada)

- [x] Windows/build, CPU, GPU, RAM, disco, plano de energia, inicialização e processos
- [x] Monitor: taxa atual × máxima do painel e resolução nativa (alerta quando o monitor está em 60 Hz)
- [x] RAM: quantidade, canais (single/dual) e XMP/EXPO — os culpados comuns de stutter e 1% low
- [x] Tipo do disco do sistema e do jogo (HDD × SSD)
- [x] Apps conhecidos em segundo plano (navegadores, sync e atualizadores) com opção de suspender na sessão
- [x] Veredito em linguagem simples (“pouco espaço”, “muitos programas ao ligar”…) + detalhes técnicos
- [x] Aviso sobre o fim do suporte padrão do Windows 10
- [x] Snapshot do sistema com comparação entre capturas

### 🎮 Modo jogo e perfil por jogo

- [x] Ultimate Performance temporário (restaura o plano original ao encerrar)
- [x] Game DVR/captura off, fullscreen exclusivo respeitado, Game Mode on
- [x] MMCSS, Nagle off nas interfaces ativas e timer de 0,5 ms na sessão
- [x] Presets Competitivo / Equilibrado / Áudio-produção e seleção item a item
- [x] Suspensão opcional de navegadores/sync/atualizadores detectados durante a sessão (retoma ao encerrar)
- [x] Perfil permanente por executável: GPU dedicada + fullscreen exclusivo restauráveis
- [x] Modo automático: abre o jogo → inicia a sessão; fecha → restaura tudo
- [x] Detecção de jogos instalados (Steam, Epic, GOG, Riot/Valorant)

### 🧹 Limpeza e espaço em disco

- [x] Temp, cache do Windows Update, Delivery Optimization, WER, dumps e logs — só arquivos com **mais de 24 h**
- [x] Categorias avançadas desmarcadas por padrão: caches de navegador/shader, fontes, miniaturas, Prefetch
- [x] A prévia é a lista exata que será apagada (nada criado depois do scan entra)
- [x] Arquivos duplicados vão para **quarentena** (hash revalidado antes de mover; purga só explícita)
- [x] Manutenção: Lixeira, hibernação, Reserved Storage, DISM (opção `/ResetBase`) e `Windows.old` — cada uma com confirmação própria

### 🕵️ Privacidade (perfil Gaming Clean, reversível)

- [x] Serviços de telemetria (DiagTrack, WAP Push recomendados; SysMain/WSearch/WerSvc opcionais)
- [x] Tarefas agendadas de coleta (Compatibility Appraiser, DmClient, WinSAT…)
- [x] Políticas: telemetria mínima, feed de atividades, Bing na busca, apps sugeridos, Delivery Optimization

### 🎛️ Sistema

- [x] HAGS on/off com backup (requer reinício)
- [x] Efeitos visuais “melhor desempenho” em lote, restaurável
- [x] Gerenciador de inicialização com backup (pasta Inicializar só é listada)
- [x] Assistente “Otimizar agora” em 4 etapas com prévia antes de executar
- [x] Glossário embutido em PT‑BR (backup, conflito, quarentena, HAGS, MMCSS, Nagle, timer, drift…), interface PerMonitorV2 com nomes de acessibilidade

### 📊 Medição e transparência

- [x] Benchmark de 60 s via PresentMon (não incluso — você indica o caminho)
- [x] **A/B automático** com delta percentual e restauração garantida ao final
- [x] Alerta de FPS travado em taxa comum (60/120/144 Hz): possível VSync ou cap antes de comparar ajustes
- [x] Histórico completo: permanentes × temporárias, filtros e verificação de divergência (drift)
- [x] Relatório HTML único (snapshot + histórico + benchmarks) para suporte/comparação
- [x] Exportação de backups em ZIP e retenção de backups antigos

---

## 🛡️ Segurança e reversibilidade

Toda alteração reversível segue o mesmo fluxo:

```text
valor atual ──► backup + manifesto SHA-256 ──► aplica ──► verifica
                                                        │
              restaura só se o estado atual ────────────┘
              for o que o Lunyx aplicou
              (diferente = Conflito, nada é sobrescrito)
```

- **Backup antes de escrever**, com executor de restauração próprio por tipo (registro, serviço,
  tarefa, plano de energia, timer, prioridade de processo).
- **Sem botão de “restaurar tudo”**: cada reversão usa o backup daquela entrada.
- **Modo resgate** se a interface ficar inutilizável: `.\LUNYX-RESCUE.bat` restaura os ajustes
  temporários pendentes sem abrir a janela principal.
- A **limpeza de arquivos é permanente/irreversível** — e marcada como tal antes de acontecer.
- Timer resolution é recurso global do sistema: ao restaurar, o Lunyx apenas libera o pedido dele,
  sem mexer no pedido de outros programas.
- **Vulnerabilidades**: relato privado conforme o [SECURITY.md](SECURITY.md); não abra issue
  pública com detalhes exploráveis.

---

## 📊 Benchmark A/B

O botão **A/B com/sem sessão (15 s × 6)** mede o mesmo jogo na mesma cena em **3 rodadas
alternadas**: sem sessão → com sessão, depois com sessão → sem sessão, e de novo sem → com.
A ordem alterna de propósito, para que aquecimento e variação de fundo não favoreçam sempre
o mesmo lado.

```text
Sem sessão (mediana):   142,0 FPS · 1% low 110,0 · 0,1% low 88,0
Com sessão (mediana):   148,5 FPS · 1% low 121,0 · 0,1% low 97,0
Delta:                  FPS +4,6% · 1% low +10,0% · 0,1% low +10,2%
Ruído entre repetições: ±1,8% no FPS médio
Veredito:               Delta acima do ruído: ganho consistente nas repetições.   ← exemplo ilustrativo
```

- O valor publicado é a **mediana** de cada lado, não a média de uma medição solta.
- O **ruído** é a maior variação entre repetições do FPS médio, em % da mediana.
- Delta menor ou igual ao ruído recebe o veredito **“dentro do ruído”** — e o Lunyx não chama isso de ganho.
- Exige sessão limpa (sem pendência) e o **PresentMon** da Microsoft instalado (não é baixado).
- A sessão é encerrada/restaurada ao final de **cada rodada**, mesmo se a medição falhar.
- Os resultados ficam salvos e entram no relatório HTML.

---

## 🗂️ Onde o Lunyx guarda as coisas

| Coisa | Caminho |
|---|---|
| Histórico (ledger) | `%LOCALAPPDATA%\Lunyx\Data\change-ledger.json` |
| Backups por alteração | `%LOCALAPPDATA%\Lunyx\Backups\<id>\` (+ `manifest.json` com SHA-256) |
| Journal da sessão ativa | `%LOCALAPPDATA%\Lunyx\Data\active-session.json` |
| Quarentena de duplicados | `%LOCALAPPDATA%\Lunyx\Quarantine\` |
| Benchmarks | `%LOCALAPPDATA%\Lunyx\Data\benchmarks.json` / `benchmark-comparisons.json` |
| Configurações | `%LOCALAPPDATA%\Lunyx\Data\settings.json` |
| Logs | `%LOCALAPPDATA%\Lunyx\Logs\` |

> [!NOTE]
> O ledger é gravado por substituição atômica com versão de schema. Se o arquivo corromper,
> uma cópia `.corrupt-<data-hora>` é preservada para você recuperar manualmente.

---

## ❓ Perguntas frequentes

**Precisa de administrador?**
Alguns ajustes sim (energia Ultimate, chaves HKLM, serviços). Sem elevação, esses itens
ficam marcados como **ADMIN** e o botão “Reabrir como administrador” aparece onde importa.

**Funciona no Windows 11?**
O manifesto declara suporte a Windows 10/11, mas a validação de campo foi feita no
**Windows 10 Pro 22H2 (build 19045)**. No Windows 11, use com a mesma cautela: tudo o que
é reversível tem backup, e o modo jogo restaura ao encerrar.

**Quanto de FPS vou ganhar?**
Depende do gargalo. Em PC já limpo e limitado pela GPU, o FPS médio muda pouco — o ganho
aparece em **1% low, frametime e stutter**. Se o A/B mostrar ~0% no seu jogo, o Lunyx
mostra ~0% (e você desmarca os itens).

**Meu monitor é de 144 Hz, mas o jogo fica em 60. Por quê?**
A análise compara a taxa atual com a máxima do painel e o benchmark avisa quando o FPS
encosta numa taxa comum (60/120/144). Confira, nesta ordem: taxa de atualização no Windows,
VSync/cap dentro do jogo, cap no driver e o cabo/porta usado. O Lunyx não altera esses
ajustes sozinho — ele mostra onde olhar. **VRR/G-Sync/FreeSync não é detectado**: essa
configuração vive no driver da GPU, não no Windows, então confirme no painel da NVIDIA/AMD.

**Meu anti-cheat (Vanguard etc.) pode reclamar?**
O Lunyx não lê memória, não injeta código e não toca em arquivos do jogo — só em
configurações do Windows e na prioridade do processo. Ainda assim, cada anti-cheat tem
regras próprias; o modo automático é opcional e desligável a qualquer momento.

**Preciso do PresentMon?**
Só para benchmark/A-B. Todo o resto (modo jogo, limpeza, privacidade) funciona sem ele.

**Como atualizo?**
Baixe o exe novo da página de Releases e substitua o antigo. O botão
**Verificar atualizações** (barra lateral) avisa quando sai versão nova — ele só consulta
o GitHub quando você clica.

**Como desinstalo?**
Não há instalador: apague `Lunyx.App.exe` e, se quiser, a pasta `%LOCALAPPDATA%\Lunyx`.
Ajustes temporários pendentes podem ser restaurados antes pelo modo resgate.

---

## 🛠️ Para desenvolvedores

```text
Lunyx.App/                     Aplicativo WPF (.NET 10, net10.0-windows)
  MainWindow.xaml.cs           shell, navegação e ciclo de vida
  MainWindow.Gaming.cs         sessão, watcher, benchmark e perfil por jogo
  MainWindow.System.cs         HAGS, efeitos visuais, inicialização e processos
  MainWindow.Items.cs          view models das listas
  DisplayAuditService.cs       taxa de atualização/resolução atual × máxima
  HardwareAuditService.cs      RAM (canais/XMP) e tipo de disco via WMI
  BackgroundAppAuditService.cs apps de segundo plano e tweaks de suspensão
  ProcessSuspensionExecutor.cs suspende/retoma processo com backup
Lunyx.Tests/                   Testes xUnit (110)
.github/                       CI (build+testes) e release do exe único por tag v*
```

Fluxo por tipo de mudança:

```text
IChangeExecutor (Preview/Apply/ReadCurrentState/RestoreFromBackup + backup verificado)
        │
ChangeLedger ──► ChangeEntry (escopo, reversibilidade, estados, Original/Applied)
BackupService ──► pasta por entrada com manifest.json (SHA-256 de cada arquivo)
```

Comandos:

| Ação | Comando |
|---|---|
| Rodar pelo `.bat` | `.\LUNYX.bat` |
| Resgate sem interface | `.\LUNYX-RESCUE.bat` ou `Lunyx.App.exe --rescue` |
| Build Release | `dotnet build .\Lunyx.App\Lunyx.App.csproj -c Release` |
| Testes | `dotnet test .\Lunyx.Tests\Lunyx.Tests.csproj -c Release` |
| Smoke de interface (PNG + texto) | `Lunyx.App.exe --ui-smoke C:\caminho\de\saida` |
| Publicar exe único | `dotnet publish .\Lunyx.App\Lunyx.App.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true` |

- CI roda build + testes em runner Windows a cada push/pull request (`.github/workflows/build-test.yml`).
- Push de tag `v*` publica a Release com o exe autossuficiente (`.github/workflows/release.yml`).
- O exe é comprimido no publish (`EnableCompressionInSingleFile`); a assinatura entra no CI quando os secrets `SIGNING_CERT_BASE64` e `SIGNING_CERT_PASSWORD` existem.
- Dados de teste ficam isolados via `LUNYX_DATA_ROOT`; nunca rode testes contra dados reais.
- Altere valores de sistema apenas por executores com backup — nada de escrita direta fora do fluxo acima.

---

## 🚧 Estado e requisitos

- ✅ Validado em **Windows 10 Pro 22H2 (build 19045)**, x64
- ✅ Release `v1.0.0` com exe único (sem runtime separado)
- ✅ 110 testes automatizados + CI verde
- 📄 Licença **MIT** — veja [LICENSE](LICENSE); o repositório é público.
- 🔐 Assinatura opcional no CI: configure `SIGNING_CERT_BASE64` e `SIGNING_CERT_PASSWORD` para publicar sem o aviso do SmartScreen.

<p align="center"><i>LUNYX • local-first • nenhuma telemetria • tudo reversível</i></p>
