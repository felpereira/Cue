# Cue

Agente local para Windows que transcreve reuniões (microfone e áudio do sistema), sugere perguntas durante a reunião e gera um resumo em Markdown ao final. Roda offline: a rede é só o Ollama em `localhost`, mais o download opcional do modelo Whisper, que você aciona na tela de modelos.

## Pré-requisitos

- Windows 10/11 x64.
- .NET 8 SDK para compilar; .NET 8 Desktop Runtime para executar (o Host usa WinForms para a bandeja).
- Um modelo Whisper em formato ggml (`.bin`), por exemplo `ggml-base.bin`, copiado para `%LOCALAPPDATA%\Cue\models\ggml-base.bin`. O Cue não baixa nada: obtenha o arquivo uma vez, antes de ficar offline.
- [Ollama](https://ollama.com) instalado e em execução, com o modelo configurado já baixado (`ollama pull llama3.1:8b`).

## Executar

```
dotnet build Cue.sln
dotnet run --project src/Cue.Host
```

Ao iniciar a captura, o Cue testa o Ollama (servidor e modelo). Se falhar, avisa por toast e a captura segue só com transcrição.

Um ícone cinza aparece na bandeja. Menu: **Iniciar captura**, **Parar captura**, **Sair**.

- Capturando: o ícone fica vermelho.
- A cada 7 minutos (configurável de 30 segundos a 10 minutos, em `Suggestions:IntervalSeconds`), um toast mostra até 3 perguntas sugeridas.
- Ao parar, o resumo é gravado em `Documents\Cue\<aaaa-mm-dd_HHmm>.md` com as seções Contexto, Decisões, Ações, Dúvidas em aberto, Termos explicados e Perguntas sugeridas.

Dados e logs ficam em `%LOCALAPPDATA%\Cue` (`cue.db`, `logs\`).

## Configuração

`src/Cue.Host/appsettings.json`: endpoint e modelo do LLM (somente host loopback; qualquer outro é rejeitado), caminho do modelo Whisper, intervalo das sugestões, pasta dos resumos e caminhos do banco e dos logs.

## Melhoria de cada fala

A fala transcrita pelo Whisper aparece na hora, com o texto original. Quando a fala seguinte chega (as duas fontes juntas, na ordem de chegada), o Ollama corrige a anterior usando como contexto a fala antes dela, já corrigida, e a fala depois dela, e o texto corrigido substitui o original na janela e no banco. Ao parar a captura, a última fala é corrigida sem fala seguinte. Antes de gerar perguntas, o Cue melhora a fala que ainda aguarda e espera, por até 60 segundos, para usar só falas melhoradas. Se o Ollama falhar, a fala fica com o texto original, marcada como não melhorada, e não entra nas sugestões. O prompt é o `melhoria.md`.

## Mostrar a fala original e a melhorada

`LiveWindow:Display` no `appsettings.json` define o que a janela de transcrição ao vivo mostra: `Both` (padrão) exibe o texto original na hora e, quando a melhoria termina, o texto melhorado logo abaixo, para comparar; `ImprovedOnly` exibe cada fala só depois de melhorada, com o texto melhorado. Em `ImprovedOnly`, uma fala que o Ollama não conseguiu melhorar não aparece na janela (continua no banco e no resumo). O original só aparece se a janela viu a fala antes da melhoria: o banco guarda só o texto atual.

## Atalhos da bandeja e modelos

O menu da bandeja tem **Abrir pasta dos resumos** (`Output:Directory`) e **Abrir pasta dos prompts** (`Prompts:Directory`), que abrem a pasta no Explorer, e **Configurar modelos...**, onde se escolhe o Whisper e o LLM. A escolha fica em `%LOCALAPPDATA%\Cue\models.json`, vale depois de Sair e abrir o Cue de novo, e tem precedência sobre `Whisper:ModelPath` e `Llm:Model`. Sem escolha salva, vale o `appsettings.json`.

| Perfil | Whisper (arquivo em `Models:Directory`) | LLM (Ollama) | RAM estimada |
| --- | --- | --- | --- |
| Simples | `ggml-base.bin` | `llama3.2:3b` | 0,5 + 3 GB |
| Médio | `ggml-small.bin` | `llama3.1:8b` | 1 + 6,5 GB |
| Avançado | `ggml-large-v3-turbo.bin` | `qwen2.5:14b` | 3 + 10,5 GB |

Qualquer combinação cabe em 16 GB livres (pior caso: 13,5 GB). Na tela, **Baixar** e **Testar** ficam em cada seção. Baixar o Whisper é a única conexão externa do Cue: só acontece quando você clica (com confirmação), só em `https://huggingface.co`. Baixar o LLM pede ao Ollama (em localhost) que faça o `pull`. Testar confere se o arquivo do Whisper carrega e se o Ollama está online com o modelo baixado. As estimativas de RAM são aproximadas, não medidas.

## Configurações gerais

O menu da bandeja tem **Configurações gerais...**: desmarque **Gerar perguntas durante a reunião** para só gravar e transcrever (o resumo ao final continua) e defina o tempo entre as perguntas, de 30 a 600 segundos. A escolha fica em `%LOCALAPPDATA%\Cue\general.json`, vale na hora (inclusive numa reunião em andamento) e tem precedência sobre `Suggestions:IntervalSeconds`.

## Contexto da reunião

Um contexto é um arquivo `.md` que explica ao LLM que tipo de conversa é: quem fala, o assunto e o vocabulário. O Cue o junta a **todos** os prompts (melhoria das falas, perguntas e resumo), então a correção das falas acerta mais siglas e termos. Escolha no menu da bandeja, em **Contexto da reunião** (ou **Nenhum**). A troca vale na hora e fica guardada em `general.json`.

Os arquivos ficam em `%LOCALAPPDATA%\Cue\contexts`. Vêm dois prontos, criados só na primeira execução e nunca sobrescritos: `entrevista-de-emprego.md` e `reuniao-tecnica-arquitetura.md`. Para criar outro, use **Novo contexto...** no mesmo menu (abre um modelo para preencher) ou salve qualquer `.md` na pasta (**Abrir pasta dos contextos**). O título no menu é a primeira linha `# ...` do arquivo; texto dentro de `<!-- -->` é ignorado. O contexto escolhido aparece na faixa de opções da janela ao vivo.

**Dica para o Whisper:** se o contexto tiver uma linha `Vocabulário para transcrição: termo1, termo2, ...` (até uns 500 caracteres), esses termos vão ao Whisper como texto inicial, para nomes e siglas saírem com a grafia certa já na transcrição. É uma dica, não uma garantia, e vale a partir da próxima fala depois de trocar o contexto. Sem a linha, o Whisper roda sem dica.

## Prompts editáveis

Os prompts de perguntas, de resumo e de notas parciais ficam em `%LOCALAPPDATA%\Cue\prompts` (`perguntas.md`, `resumo.md`, `notas-parciais.md`, `melhoria.md`). O Cue cria os arquivos com o texto padrão na primeira execução e nunca os sobrescreve. Edite quando quiser: o arquivo é lido a cada uso. Texto dentro de `<!-- -->` é ignorado. Se o arquivo ficar vazio, vale o texto padrão. Mantenha o formato JSON pedido no início de cada arquivo, ou as perguntas e o resumo não saem como esperado.

## Degradação

Modelo Whisper ausente, falha de áudio, LLM indisponível ou erro de disco não derrubam o processo: o Cue registra em log e continua. Sem LLM, o arquivo final traz só a transcrição com o aviso "Resumo indisponível: LLM offline".

## Testes

```
dotnet test Cue.sln
```
