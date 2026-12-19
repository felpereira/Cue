# Cue: instalar e iniciar

Guia para instalar o Cue, iniciá-lo e fazê-lo subir sozinho depois de reiniciar o PC.

Os comandos são para o PowerShell. Eles vêm do README e do que se sabe do Windows, do .NET e do Ollama. Os passos de download e de inicialização automática ainda não foram testados nesta máquina.

## 1. Instalar (uma vez)

### 1.1 .NET 8

- Para compilar: **.NET 8 SDK**.
- Para executar: **.NET 8 Desktop Runtime** (o Cue usa WinForms na bandeja).

```powershell
winget install Microsoft.DotNet.SDK.8
winget install Microsoft.DotNet.DesktopRuntime.8
dotnet --list-runtimes
```

### 1.2 Modelo Whisper (transcrição)

```powershell
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\Cue\models"
Invoke-WebRequest -Uri "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin" -OutFile "$env:LOCALAPPDATA\Cue\models\ggml-base.bin"
```

- O arquivo tem cerca de 140 MB.
- O Cue não baixa nada sozinho: faça isto com internet, antes de ficar offline.
- Para mais precisão em português, use `ggml-small.bin` (cerca de 470 MB) e troque `Whisper:ModelPath` no `appsettings.json`.

### 1.3 Ollama (perguntas e resumo)

```powershell
winget install Ollama.Ollama
ollama pull llama3.1:8b
```

- O download do modelo tem cerca de 4,7 GB.
- Teste: `ollama run llama3.1:8b "diga oi"`.
- Sem o Ollama, o Cue ainda transcreve. O resumo sai só com a transcrição e o aviso "Resumo indisponível: LLM offline".

### 1.4 Compilar e publicar o Cue

Na pasta do projeto (`c:\Repo\Cue`):

```powershell
dotnet build Cue.sln --nologo
dotnet publish src/Cue.Host -c Release -o C:\Cue\app
```

O executável fica em `C:\Cue\app\Cue.Host.exe`. Você pode usar outra pasta de destino, mas lembre dela nos passos abaixo.

## 2. Iniciar manualmente

Duas opções:

- **Pelo executável publicado:**
  ```powershell
  Start-Process C:\Cue\app\Cue.Host.exe
  ```
- **Pelo código-fonte, para testar:**
  ```powershell
  dotnet run --project src/Cue.Host
  ```

Antes, confirme que o Ollama está rodando:

```powershell
Invoke-RestMethod http://localhost:11434/api/tags
```

Se der erro de conexão, abra o **Ollama** pelo menu Iniciar.

### Usar

1. Um **ícone cinza** aparece na bandeja, perto do relógio. Pode estar escondido na seta `^`.
2. Clique com o botão direito e escolha **Iniciar captura**. O ícone fica **vermelho** enquanto grava.
3. A cada 7 minutos (configurável de 30 segundos a 10 minutos, em `Suggestions:IntervalSeconds`), um toast mostra até 3 perguntas sugeridas.
4. Escolha **Parar captura** ao fim da reunião. O resumo é gravado em `Documents\Cue\<aaaa-mm-dd_HHmm>.md`.
5. **Sair** fecha o Cue. Se houver captura ativa, ela é encerrada e o resumo gerado antes de fechar.

### Modo pergunta (responder na hora)

1. Escolha o seu currículo em **Currículo**, no menu da bandeja (um arquivo de **Abrir pasta dos contextos** com as seções `## Respostas prontas` e `## Currículo` preenchidas; veja o `meu-curriculo.md`). A janela mostra no rodapé qual está valendo.
2. Escolha **Modo pergunta**. A captura começa junto e uma janela fica sempre no topo, sem tomar o foco. Espere o "Pronto": na primeira vez os modelos levam de segundos a mais de um minuto.
3. Quando a outra pessoa perguntar, a resposta aparece ali para você ler em voz alta. A linha **Ouvindo** mostra o que foi entendido, e **Responder agora** força a resposta quando o Cue não reconheceu a pergunta.
4. Fechar a janela desliga o modo. Veja o README, seção "Modo pergunta", para o que ele faz e não faz (por exemplo, ele não inventa experiência que não esteja no currículo).

## 3. Iniciar depois de reiniciar o PC

O Cue não tem opção própria de iniciar com o Windows. O jeito mais simples é um atalho na pasta Inicializar do seu usuário. Isso não precisa de administrador.

### 3.1 Criar o atalho

```powershell
$startup = [Environment]::GetFolderPath('Startup')
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut("$startup\Cue.lnk")
$link.TargetPath = "C:\Cue\app\Cue.Host.exe"
$link.WorkingDirectory = "C:\Cue\app"
$link.Save()
```

No próximo login, o Cue sobe sozinho e o ícone cinza aparece na bandeja.

### 3.2 O Ollama também precisa subir

O instalador do Ollama costuma configurar a inicialização com o Windows. Confira em **Configurações > Aplicativos > Inicialização**, ou no Gerenciador de Tarefas, aba **Inicializar**, e veja se o Ollama está **Habilitado**.

Se o Ollama subir depois do Cue, não há problema. O Cue tenta o LLM a cada ciclo e se recupera quando ele fica disponível.

### 3.3 Remover a inicialização automática

```powershell
Remove-Item "$([Environment]::GetFolderPath('Startup'))\Cue.lnk"
```

### 3.4 Observações

- A captura **não** começa sozinha ao ligar o PC. Você sempre inicia pelo menu da bandeja. Isso é intencional: o ícone vermelho é o aviso de que algo está gravando.
- Depois de mudar o `appsettings.json` ou o código, rode `dotnet publish` de novo e reinicie o Cue (**Sair** e abrir de novo).

## Editar os prompts

Os textos que o Cue manda ao Ollama ficam em arquivos `.md` em `%LOCALAPPDATA%\Cue\prompts`:

| Arquivo | Para quê |
| --- | --- |
| `perguntas.md` | Sugestão de perguntas durante a reunião |
| `resumo.md` | Resumo final em Markdown |
| `notas-parciais.md` | Notas de cada parte, só em reuniões longas |
| `melhoria.md` | Correção da escrita de cada fala, logo depois da transcrição |
| `resposta.md` | Estilo da resposta do modo pergunta (as regras fixas ficam no código) |

O Cue cria os arquivos na primeira execução e nunca os sobrescreve. Edite com qualquer editor: o arquivo é lido a cada uso, então vale a partir do próximo ciclo ou resumo. Texto dentro de `<!-- -->` é ignorado, e arquivo vazio volta ao texto padrão. Para voltar ao padrão, apague o arquivo.

## 4. Se algo não funcionar

| Sintoma | O que fazer |
| --- | --- |
| Nada aparece na bandeja | Abra `%LOCALAPPDATA%\Cue\logs` e leia o log mais recente. Veja também a seta `^` da bandeja. |
| Log diz "Whisper model not found" | O arquivo não está em `%LOCALAPPDATA%\Cue\models\ggml-base.bin`. Refaça o passo 1.2. |
| Não saem perguntas nem resumo | O Ollama não está rodando ou o modelo não foi baixado. Rode `ollama list`. |
| Erro de runtime ao abrir o `.exe` | Instale o .NET 8 Desktop Runtime (passo 1.1). |

## 5. Onde ficam os dados

| O quê | Onde |
| --- | --- |
| Resumos em Markdown | `%USERPROFILE%\Documents\Cue\` |
| Banco SQLite | `%LOCALAPPDATA%\Cue\cue.db` |
| Logs | `%LOCALAPPDATA%\Cue\logs\` |
| Modelo Whisper | `%LOCALAPPDATA%\Cue\models\` |
| Configuração | `appsettings.json`, ao lado do `Cue.Host.exe` |

Todos os caminhos podem ser trocados no `appsettings.json`.
