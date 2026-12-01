# Instalador para Windows (servidor na estética)

Um único `AgendaEstetica-Setup-<versão>.exe` deixa o computador da estética pronto. Ao final:

- o banco está criado;
- a API roda como serviço do Windows;
- o app web, o monitor e o backup diário estão funcionando;
- o ícone perto do relógio mostra se a API está no ar.

Para atualizar, rode o instalador da versão nova.

## Gerar uma versão nova (ferramenta)

Dê dois cliques em **`Gerar instalador.bat`** (raiz do repositório). Ele chama o `installer/gerar-versao.ps1`, que faz
estas etapas:

1. **Confere as ferramentas:**
   - .NET SDK 10, git e Flutter (FVM);
   - Inno Setup 6 (se faltar, oferece instalar pelo winget);
   - o repositório do app ao lado (`..\agenda_estetica`);
   - avisa se há mudanças não commitadas.
2. **Pergunta o tipo de versão:**
   - **correção**: 1.0.0 → 1.0.1;
   - **novidade**: → 1.1.0;
   - **grande**: → 2.0.0;
   - **manter**: gera a mesma de novo.

   O número novo vai para o `<Version>` do `Api.csproj` e do `Tray.csproj`.
3. **Compila tudo e gera o setup** pelo `installer/build.ps1`:
   - apps Flutter web, Windows e APK, com a mesma versão (`--build-name` e, no Android, o número `1.2.3` → `10203`);
   - API self-contained e ícone da bandeja;
   - ícone do setup e o setup pelo Inno Setup.
4. **Monta `installer/out/AgendaEstetica-<versão>/`** com:
   - o setup;
   - o `Como usar.txt`;
   - o `NOVIDADES.txt`: commits da API e do app desde a tag `instalador-v*` anterior;
   - opcionalmente, o `SQLEXPR_x64_ENU.exe`, para instalar sem internet (baixado uma vez, com a assinatura conferida).
5. **Opcional:**
   - copia para `Área de trabalho\Agenda da Estetica\Versões`;
   - commit `Instalador <versão>` e tag `instalador-v<versão>`, só local. Publique com `git push --follow-tags`.

O log da execução fica em `installer/out/gerar-versao-<versão>.log`.

Sem perguntas (agendamento, CI):

```powershell
powershell -ExecutionPolicy Bypass -File installer\gerar-versao.ps1 -Tipo correcao -Apps -Commit -NaoPerguntar
# -Tipo correcao|novidade|grande|mesma  -Apps (compila o Flutter)  -Sql (mídia offline)  -AreaDeTrabalho  -Commit
```

Só o build, sem mexer na versão: `installer\build.ps1 [-CompilarApps] [-Versao 1.2.3]`.

### Prévia das telas (manual)

`ISCC /DPrevia /DStage=installer\out\stage installer\AgendaEstetica.iss` gera o `AgendaEstetica-Previa.exe`. Ele mostra
as mesmas telas sem pedir administrador e sem instalar nada; serve para fotografar as telas do manual. O ícone da bandeja
salva as quatro cores e o menu em PNG com `AgendaMonitor.exe --captura <pasta>`.

## O que o assistente pergunta

| Tela | O que é |
|---|---|
| Componentes | Servidor (obrigatório), ícone da bandeja, app do Windows, APK do celular |
| Tarefas | Liberar a porta no firewall, ícone ao entrar no Windows, atalhos na área de trabalho |
| Banco de dados | SQL Server Express deste computador (instala se não houver) ou outro SQL Server (servidor, banco, login SQL opcional) |
| Sua estética | Nome da estética e da filial |
| Login do dono | Nome, login e senha (qualquer senha; só não pode ficar vazia) |
| Rede | Porta (padrão 5000; o instalador avisa se já está em uso) |
| Backup | Pasta, segunda cópia (HD externo ou nuvem), hora e por quantos dias guardar |

Na atualização essas telas são puladas. Os valores ficam guardados em `HKLM\SOFTWARE\AgendaEstetica`.

## O que acontece na instalação

1. **Antes de copiar os arquivos** (`PrepareToInstall`):
   - para o serviço e o ícone da bandeja, no caso de atualização;
   - se escolheu o SQL Server Express e não há um, roda `scripts/instalar-sql.ps1`:
     - a mídia vem ao lado do instalador (`SQLEXPR_x64_ENU.exe`, para instalar sem internet) ou é baixada da Microsoft
       (~270 MB, com a assinatura conferida);
     - a instalação é silenciosa, com autenticação do Windows e o grupo Administradores como sysadmin;
     - liga o TCP e o SQL Browser.
2. **Depois de copiar** (`scripts/configurar.ps1`):
   1. Cria o serviço `AgendaEstetica` na conta virtual `NT SERVICE\AgendaEstetica`, sem senha. O início é automático
      (atrasado), e ele religa em 5 s, 15 s e 60 s se cair. Os usuários conectados no computador (`IU`) ganham
      permissão de ligar, desligar e reiniciar o serviço, para o painel funcionar sem o aviso de administrador.
   2. Cria as pastas em `C:\ProgramData\AgendaEstetica` (`logs` e `backups`) e dá permissão:
      - ao serviço, nas pastas;
      - ao SQL Server, na pasta de backup, porque é ele que grava o `.bak`.
   3. Roda `Api.exe instalar --arquivo respostas.json` (o arquivo tem senha e é apagado ao ler). Esse comando:
      - grava o `appsettings.Production.json`: conexão, chave nova dos logins, porta, `Web:Path`, logs e backup;
      - roda as migrações;
      - cria a empresa, a filial e o dono;
      - dá ao serviço acesso ao banco: login do Windows, `db_owner` e `dbcreator` (necessário para conferir backups).
   4. Deixa o `appsettings.Production.json` legível só por Administradores, SYSTEM e o serviço.
   5. Cria a regra de firewall (grupo `AgendaEstetica`, redes privadas e de domínio).
   6. Liga o serviço e espera o `/health` responder.

Quando o banco já existia (reinstalação), os dados e usuários ficam. O login digitado tem a senha trocada pela nova ou
é criado como dono. Assim, o login do instalador sempre funciona.

Logs: `C:\ProgramData\AgendaEstetica\instalacao.log` e `instalacao-sql.log`. O log do Inno sai com `/LOG=arquivo`.

## Instalar sem telas

```text
AgendaEstetica-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /LOG="C:\instalacao.txt"
  /EMPRESA="Brilho Total" /FILIAL=Matriz /NOME="Fulano" /LOGIN=dono /SENHA=SuaSenha
  [/PORTA=5000] [/SERVIDOR=".\SQLEXPRESS" /BANCO=AgendaEstetica /USUARIOSQL=... /SENHASQL=...]
  [/BACKUP="D:\Backups"] [/COPIA="E:\Backups"] [/HORA=02:30] [/DIAS=14]
  [/TASKS="firewall,inicio,atalhos"] [/COMPONENTS="api,bandeja,app,celular"]
```

## Monitor

`http://localhost:<porta>/monitor` é uma página embutida na API, sem nada da internet. Neste computador abre sem login;
de outro aparelho pede o login do dono. Ela usa:

| Rota | O que dá |
|---|---|
| `GET /api/monitor/status` (anônima) | Resumo para o ícone da bandeja |
| `GET /api/monitor?minutos=15` | Tudo: API, máquina, requisições por rota, histórico de 30 min, banco, serviços, movimento, backup, logs |
| `GET /api/monitor/logs` | Últimos 200 avisos e erros |
| `GET /api/monitor/log-arquivo?dia=AAAAMMDD` | Log completo do dia |
| `POST /api/monitor/backup` | Faz um backup agora |
| `GET /api/monitor/historico` | Quando a API ligou, desligou ou caiu |

O que a página mostra:

- **API:** CPU (% do total de núcleos), memória, heap e coletas do .NET, threads, thread pool, versão e se roda como
  serviço.
- **Máquina:** CPU, memória e discos (inclusive o do backup).
- **Requisições:**
  - por minuto e no total;
  - tempo de resposta (média, mediana, p95);
  - por rota e as mais lentas;
  - aparelhos conectados, contados pelas conexões de tempo real (`/mudancas`).
- **Banco:** servidor, edição, tamanho de dados e log contra o limite de 10 GB do Express, e tempo de resposta.
- **Serviços:**
  - modo do WhatsApp;
  - fila do bot;
  - falhas dos lembretes;
  - leitura de placa;
  - câmeras sem imagem.
- **Movimento:** agendamentos de hoje, clientes, carros no pátio, filiais e usuários.
- **Backup:** situação, último arquivo, histórico, botão "Fazer backup agora".
- **Avisos e erros:** os mais recentes, com o log do dia para baixar.

Configuração (`appsettings.Production.json`, gravada pelo instalador):

```json
"Logs":   { "Pasta": "C:\\ProgramData\\AgendaEstetica\\logs", "ManterDias": 30 },
"Backup": { "Ativo": true, "Pasta": "...\\backups", "CopiarPara": "", "ManterDias": 14, "Hora": "02:30" }
```

O backup usa `BACKUP DATABASE ... WITH CHECKSUM`, conferido com `RESTORE VERIFYONLY`. Ele copia para a segunda pasta e
apaga os arquivos mais velhos que o prazo. Se o computador estava desligado na hora, o backup roda alguns minutos depois
de ligar. Depois de uma falha, tenta de novo de hora em hora.

## Painel do servidor e ícone da bandeja (`src/Tray`)

`AgendaMonitor.exe --painel` (atalho **Painel do servidor**, ou dois cliques no ícone) abre uma janela com:

- **LIGADA** / **DESLIGADA** / **LIGANDO…** / **SEM RESPOSTA** em letras grandes e desde quando (ex.: "Ligada desde
  25/11/2026 às 08:37 (há 5 h 12 min)");
- porta, versão, CPU, memória, aparelhos conectados e último backup;
- botões **Ligar**, **Desligar** (pede confirmação) e **Reiniciar**, sem o aviso de administrador (ver a permissão
  `IU` acima; numa instalação antiga, cai no aviso do UAC);
- o **histórico**: quando ligou, desligou ou caiu, e quanto tempo ficou ligada cada vez.

O Windows 11 não anota mais no Visualizador de Eventos quando um serviço liga ou para, então a API grava o histórico
em `logs\historico.log` (`ServiceHistory`): "ligou" ao subir, "desligou" ao parar normalmente e, se ao subir o último
evento era "ligou", "caiu" com o horário da última batida (`historico.batida`, gravada a cada 30 s). O painel lê o
arquivo direto, então mostra o histórico mesmo com a API parada; a API também o expõe em `GET /api/monitor/historico`.
Fechar a janela só a esconde; o ícone continua vigiando.


| Cor | Situação |
|---|---|
| Verde | No ar |
| Amarelo | Atenção: falha de envio ou fila atrasada |
| Vermelho | Sem resposta por 15 s |
| Cinza | Serviço parado |

Ele avisa (balão) quando a API cai e quando volta. O menu tem:

- abrir o monitor, a agenda no navegador e o app do Windows;
- endereços para o celular (copia o primeiro);
- fazer backup agora;
- pastas de backups e logs;
- reiniciar, desligar ou ligar a agenda.

A porta e as pastas vêm do registro do instalador (`HKLM\SOFTWARE\AgendaEstetica`) e, se der para ler, do
`appsettings.Production.json` em `..\api` (ele fica só para administradores).

## Desinstalar

O desinstalador pergunta se apaga o banco. O padrão é **não**; os `.bak` nunca são apagados. Em seguida, ele:

1. para o serviço;
2. tira o acesso do serviço ao banco (`Api.exe desinstalar`) e, se pedido, apaga o banco;
3. apaga o serviço, as regras de firewall e o `appsettings.Production.json`.
