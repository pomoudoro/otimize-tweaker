# Política de segurança

## Versões suportadas

Apenas a versão mais recente publicada em [Releases](https://github.com/pomoudoro/otimize-tweaker/releases) recebe correções de segurança.

## Como reportar

Não abra issue pública com detalhes exploráveis. Use o relato privado:

- **GitHub Security Advisories**: aba *Security* → *Report a vulnerability*
  (https://github.com/pomoudoro/otimize-tweaker/security/advisories/new)

Inclua versão do Lunyx, versão do Windows, passos para reproduzir e o impacto observado.
Retorno inicial em até 7 dias; correção e divulgação coordenada depois do ajuste.

## Escopo

O Lunyx altera configurações do Windows com backup e restauração, então estes são os pontos que interessam:

- escalada indevida de privilégio ou execução de comando não intencional;
- gravação em alvo diferente do exibido ao usuário;
- restauração que sobrescreve estado de terceiros ou ignora conflito;
- manipulação insegura de caminhos (travessia, links, junctions) na limpeza, quarentena e backups;
- leitura ou envio de dados locais — o app é local-first e não tem telemetria;
- falha no modo resgate ou na recuperação após fechar o app com sessão aberta.

Fora do escopo: avisos de SmartScreen/antivírus por o executável não ser assinado, e efeitos
esperados dos ajustes que o próprio usuário confirmou (por exemplo, desligar telemetria ou
mudar plano de energia).

## Dados locais

Tudo fica em `%LOCALAPPDATA%\Lunyx` (histórico, backups, snapshots, logs). Apagar essa pasta
remove o histórico; nada é enviado para servidor algum.
