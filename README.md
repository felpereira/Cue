# Cue

Agente local para Windows que transcreve reuniões (microfone e áudio do sistema), sugere perguntas durante a reunião e gera um resumo em Markdown ao final. Roda 100% offline: a única conexão de rede permitida é o Ollama em `localhost`.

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

## Prompts editáveis

Os prompts de perguntas, de resumo e de notas parciais ficam em `%LOCALAPPDATA%\Cue\prompts` (`perguntas.md`, `resumo.md`, `notas-parciais.md`, `melhoria.md`). O Cue cria os arquivos com o texto padrão na primeira execução e nunca os sobrescreve. Edite quando quiser: o arquivo é lido a cada uso. Texto dentro de `<!-- -->` é ignorado. Se o arquivo ficar vazio, vale o texto padrão. Mantenha o formato JSON pedido no início de cada arquivo, ou as perguntas e o resumo não saem como esperado.

## Degradação

Modelo Whisper ausente, falha de áudio, LLM indisponível ou erro de disco não derrubam o processo: o Cue registra em log e continua. Sem LLM, o arquivo final traz só a transcrição com o aviso "Resumo indisponível: LLM offline".

## Testes

```
dotnet test Cue.sln
```
