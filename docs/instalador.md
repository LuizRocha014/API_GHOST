# Instalador para Windows (servidor na estética)

Um único `AgendaEstetica-Setup-<versão>.exe` deixa o computador da estética pronto. Ao final:

- o banco está criado;
- a API roda como serviço do Windows;
- o app web, o monitor e o backup diário estão funcionando;
- o ícone perto do relógio mostra se a API está no ar.

Para atualizar, rode o instalador da versão nova.

## Gerar o instalador

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1                  # usa os builds do app que já existem
powershell -ExecutionPolicy Bypass -File installer\build.ps1 -CompilarApps    # gera web, Windows e APK antes (Flutter)
```

O `build.ps1` faz tudo:

1. Publica a API em `win-x64` com o .NET dentro, então o computador da estética não instala o .NET.
2. Publica o ícone da bandeja (`src/Tray`, um `.exe` só).
3. Copia do repositório `agenda_estetica` o app web (servido pela API), o app do Windows e o APK.
4. Desenha o `agenda.ico` e chama o Inno Setup 6.

A versão sai do `<Version>` do `src/Api/Api.csproj` ou do `-Versao`. O resultado fica em `installer/out/`, que é
ignorado pelo git.

## O que o assistente pergunta

| Tela | O que é |
|---|---|
| Componentes | Servidor (obrigatório), ícone da bandeja, app do Windows, APK do celular |
| Tarefas | Liberar a porta no firewall, ícone ao entrar no Windows, atalhos na área de trabalho |
| Banco de dados | SQL Server Express deste computador (instala se não houver) ou outro SQL Server (servidor, banco, login SQL opcional) |
| Sua estética | Nome, filial, nome e login do dono, senha (mesma regra da API: 8+ caracteres, letras e números) |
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
      (atrasado), e ele religa em 5 s, 15 s e 60 s se cair.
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
  /EMPRESA="Brilho Total" /FILIAL=Matriz /NOME="Fulano" /LOGIN=dono /SENHA=SuaSenha123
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

## Ícone da bandeja (`src/Tray`)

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
- reiniciar, parar ou iniciar a API (pede administrador).

A porta e as pastas vêm do `appsettings.Production.json` em `..\api`.

## Desinstalar

O desinstalador pergunta se apaga o banco. O padrão é **não**; os `.bak` nunca são apagados. Em seguida, ele:

1. para o serviço;
2. tira o acesso do serviço ao banco (`Api.exe desinstalar`) e, se pedido, apaga o banco;
3. apaga o serviço, as regras de firewall e o `appsettings.Production.json`.
