# Cue Assistant Specification

**Approved**: 2026-11-19 - user: "Spec aprovada. Avance para a fase Design e pare no gate de revisão antes de Tasks." / "então pode Approved"
**Revised**: 2026-11-19 - user: "baixe para o minimo, possa colocar a cada 30 seguindos" (intervalo de sugestões: 30 s a 10 min, em segundos)
**Revised**: 2026-11-19 - user: "adicione um teste na LLM antes de iniciar a transcrição" (teste do Ollama ao iniciar; falha avisa e a captura segue; confere servidor e modelo)
**Revised**: 2026-11-19 - user: "Agora eu gostaria que vc transformasse todos os prompts em arquivo.MD que eu possa editar a qualquer momento antes de iniciar" (prompts de perguntas, resumo e notas parciais em arquivos .md editáveis)
**Revised**: 2026-11-19 - user: "cada frase, transcrita antes de consolidar ela. preciso que a frase seja melhorada pela IA. pq a transcrição tem problemas de escrita então precisa ser melhorada. e as frases para as perguntas só devem ser utilizadas se foram melhoradas"; schema: "Nova coluna na tabela de falas"; falha: "Salvar o texto original, marcado"; momento: "Só depois de melhorada"
**Revised**: 2026-11-19 - user: "Percebi que o modelo está perdendo contexto ao melhorar as frases, então proponho um processamento com atraso de uma frase. A frase 1 é recebida sem melhoria e só é refinada depois que a frase 2 estiver disponível [...] Na hora de gerar as perguntas, o sistema usa somente as frases já melhoradas"; respostas: "Salva e exibida crua, depois trocada", "Ordem de chegada, as duas juntas", "A N-1 já melhorada e a N+1" (substitui a regra "só depois de melhorada")

## Problem Statement

Em reuniões, termos técnicos não explicados, premissas ocultas e decisões sem responsável passam despercebidos, e o resumo depende de anotações manuais. O Cue é um agente local para Windows que transcreve a reunião e sugere perguntas pertinentes em tempo real, e gera um resumo em Markdown ao final. Tudo roda offline na máquina do usuário.

## Goals

- [ ] Capturar microfone (Me) e áudio do sistema (System) e produzir transcrição local rotulada por origem.
- [ ] Exibir até 3 sugestões de pergunta em intervalo configurável de 30 segundos a 10 minutos durante a reunião (padrão 7 minutos), geradas por LLM local.
- [ ] Gerar, ao parar a captura, um resumo Markdown com 5 seções fixas e persisti-lo em SQLite.
- [ ] Operar sem nenhuma chamada de rede além de loopback.

## Out of Scope

| Feature | Reason |
| ------- | ------ |
| Download automático de modelos Whisper ou Ollama | Zero rede em runtime; o usuário instala os modelos |
| Diarização além de Me/System | Fora do briefing |
| Detecção automática de início/fim de reunião | Início e fim são manuais pela bandeja |
| Interface além de bandeja e toast | Fora do briefing |
| Ocultação de processo, evasão de antivírus/EDR | Proibido pelo briefing |
| Telemetria, sincronização, nuvem | Proibido pelo briefing |
| Edição, busca ou exclusão de reuniões salvas | Fora do briefing |
| Gravação do áudio bruto em disco | Só texto é persistido |

---

## Assumptions & Open Questions

| Assumption / decision | Chosen default | Rationale | Confirmed? |
| --------------------- | -------------- | --------- | ---------- |
| Modelos Whisper | Arquivo `.bin` ggml colocado pelo usuário em `%LOCALAPPDATA%\Cue\models` | Offline estrito | n |
| Nome do modelo Ollama | Configurável em `appsettings.json`, padrão `llama3.1:8b` | Ollama é externo ao Cue | n |
| Endpoint Ollama | `http://localhost:11434`, configurável, só loopback aceito | Briefing | y |
| Início/fim da captura | Itens "Iniciar captura" e "Parar captura" no menu da bandeja | Resposta Q4: "Iniciar e parar" | y |
| Ícone de captura ativa | Ícone distinto (vermelho) enquanto captura; neutro quando parado | Briefing exige indicação | y |
| Intervalo de sugestões | 7 min (420 s), configurável de 30 s a 10 min em `Suggestions:IntervalSeconds` | Resposta do usuário: "3 perguntas a cada 5-10 min"; depois: "baixe para o minimo, possa colocar a cada 30 seguindos" | y |
| Exibição das perguntas | Toast do Windows, até 3 por toast (Q2 confirmado: "Até 3 por toast") | Pacote de toast permitido no briefing | y (Q2 e Q3: "A seria boom. Otimo") |
| Local do resumo | `%USERPROFILE%\Documents\Cue\<yyyy-MM-dd_HHmm>.md` e linha em SQLite | Resposta Q5: arquivo MD | y |
| Banco SQLite | `%LOCALAPPDATA%\Cue\cue.db`, schema novo; a coluna `improved` de `segments` é acrescentada por `ALTER TABLE` em bancos criados antes dela | Sem schema prévio | n |
| Retenção | Dados ficam até o usuário apagar o arquivo manualmente | Sem exclusão no escopo | n |
| Log | `Microsoft.Extensions.Logging` com arquivo em `%LOCALAPPDATA%\Cue\logs` | Degradação exige log | n |
| Idioma | Whisper fixo em `pt` (pt-BR); perguntas e resumo em português | Resposta Q1: "Fixo pt-br" | y |

**Open questions:** none - all resolved or logged above.

---

## User Stories

### P1: Transcrever a reunião ⭐ MVP

**User Story**: Como participante de reunião, quero que o Cue transcreva meu microfone e o áudio do sistema para ter o texto da conversa.

**Why P1**: Sem transcrição não há perguntas nem resumo.

**Acceptance Criteria**:

1. WHEN o usuário escolhe "Iniciar captura" na bandeja THEN o sistema SHALL abrir uma sessão de reunião e capturar o microfone padrão e o loopback do dispositivo de saída padrão.
2. WHILE a captura está ativa o sistema SHALL exibir na bandeja o ícone de captura ativa.
3. WHILE a captura está ativa o sistema SHALL converter ambos os fluxos para PCM 16 kHz mono 16 bits antes de transcrever.
4. WHEN o transcritor devolve um trecho de fala THEN o sistema SHALL persistir um segmento com texto, origem (Me ou System) e instante de início.
5. WHEN o usuário escolhe "Parar captura" THEN o sistema SHALL encerrar a captura, restaurar o ícone neutro e fechar a sessão.
6. IF o arquivo do modelo Whisper não existe THEN o sistema SHALL registrar erro no log, avisar por toast "Modelo de transcrição ausente" e permanecer em execução sem capturar.
7. IF um dos dispositivos de áudio falha ou é removido durante a captura THEN o sistema SHALL registrar o erro no log e continuar capturando o outro fluxo.
8. WHEN o transcritor devolve um trecho de fala THEN o sistema SHALL persistir e exibir de imediato o texto original, marcado como não melhorado.
9. WHEN o trecho seguinte é transcrito (na ordem de chegada, com as duas fontes juntas) THEN o sistema SHALL enviar ao LLM local, com o prompt de melhoria, o trecho anterior já melhorado e o seguinte como contexto e o trecho a corrigir, e SHALL substituir o texto persistido e exibido desse trecho pelo texto devolvido, marcando-o como melhorado.
10. WHEN a captura é parada THEN o sistema SHALL melhorar o último trecho, sem trecho seguinte, antes de gerar o resumo.
11. IF o LLM está indisponível, excede 20 segundos ou devolve texto vazio ao melhorar um trecho THEN o sistema SHALL registrar aviso no log e manter o texto original marcado como não melhorado.

**Independent Test**: Falar ao microfone e tocar um áudio no sistema; conferir segmentos Me e System no SQLite.

---

### P1: Sugerir perguntas durante a reunião ⭐ MVP

**User Story**: Como participante, quero sugestões de perguntas pertinentes para esclarecer jargões, premissas e decisões sem responsável.

**Why P1**: É o diferencial do produto.

**Acceptance Criteria**:

1. WHILE a captura está ativa, WHEN passa o intervalo de sugestão (padrão 7 minutos) desde a última análise e existem segmentos novos THEN o sistema SHALL enviar ao LLM local os segmentos desse intervalo e solicitar até 3 perguntas.
2. WHERE o intervalo de sugestão é configurado em `appsettings.json` o sistema SHALL aceitar valores de 30 a 600 segundos em `Suggestions:IntervalSeconds` e, IF o valor está fora dessa faixa THEN SHALL usar 420 segundos (7 minutos) e registrar aviso no log.
3. WHEN o LLM devolve sugestões THEN o sistema SHALL exibir no máximo 3 perguntas em um único toast, descartando as excedentes.
4. The system SHALL limitar cada sugestão às categorias jargão não explicado, premissa oculta e decisão sem responsável.
5. WHEN o sistema exibe um toast de perguntas THEN o sistema SHALL persistir cada pergunta no SQLite com o instante de exibição, antes de exibir o toast.
6. WHEN uma pergunta é igual (ignorando caixa e pontuação) a uma já exibida na sessão THEN o sistema SHALL descartá-la.
7. IF o Ollama está indisponível ou excede 30 segundos THEN o sistema SHALL registrar no log, não exibir sugestões naquele ciclo e continuar capturando e transcrevendo.
8. The system SHALL rejeitar, antes de qualquer conexão, endpoint de LLM cujo host não seja loopback (`localhost`, `127.0.0.1`, `::1`).
9. WHEN o usuário escolhe "Iniciar captura" THEN o sistema SHALL, antes de abrir qualquer fonte de áudio, testar o Ollama (o servidor responde e o modelo configurado está baixado) e, IF o teste falha THEN SHALL registrar aviso no log, avisar por toast o motivo e iniciar a captura mesmo assim, sem perguntas e resumo.
10. The system SHALL usar para a sugestão de perguntas somente segmentos marcados como melhorados; um segmento não melhorado nunca é enviado ao LLM para sugestões.
11. WHEN o intervalo de sugestão passa e há um trecho aguardando o seguinte para ser melhorado THEN o sistema SHALL melhorá-lo sem trecho seguinte e aguardar a conclusão, por até 60 segundos, antes de enviar os trechos ao LLM; IF a espera excede o limite THEN SHALL usar só os trechos já melhorados e registrar aviso.

**Independent Test**: Com transcrição contendo "verticalizadas" sem definição, ver toast com a pergunta "O que são verticalizadas?".

---

### P1: Resumo em Markdown ao final ⭐ MVP

**User Story**: Como participante, quero um resumo estruturado ao parar a captura.

**Why P1**: Entrega o valor final da reunião.

**Acceptance Criteria**:

1. WHEN a captura é parada THEN o sistema SHALL gerar via LLM um Markdown com as seções, nesta ordem, `## Contexto`, `## Decisões`, `## Ações`, `## Dúvidas em aberto`, `## Termos explicados`.
2. WHEN o resumo é gerado THEN o sistema SHALL acrescentar ao final do arquivo uma seção `## Perguntas sugeridas` com todas as perguntas exibidas na sessão, em ordem de exibição.
3. WHEN o resumo é gerado THEN o sistema SHALL gravá-lo no arquivo do local definido e persistir a reunião, segmentos, perguntas e resumo no SQLite.
4. WHEN o resumo é gravado THEN o sistema SHALL avisar por toast o caminho do arquivo.
5. IF o LLM está indisponível ao parar THEN o sistema SHALL registrar no log, manter transcrição e perguntas persistidas e gravar um arquivo `.md` contendo apenas a transcrição com o aviso "Resumo indisponível: LLM offline".
6. IF a gravação do arquivo ou do SQLite falha THEN o sistema SHALL registrar o erro no log e continuar em execução.

**Independent Test**: Capturar 2 minutos, parar, abrir o `.md` e ver as 5 seções.

---

### P1: Operar como serviço de bandeja offline ⭐ MVP

**User Story**: Como usuário, quero que o Cue rode discretamente e sem rede.

**Why P1**: Restrições de privacidade do briefing.

**Acceptance Criteria**:

1. The system SHALL executar como Worker Service .NET 8 com ícone de bandeja e menu "Iniciar captura", "Parar captura", "Sair".
2. The system SHALL não realizar nenhuma conexão de rede exceto para o endpoint loopback do LLM.
3. The system SHALL não enviar telemetria.
4. IF qualquer exceção ocorre em captura, transcrição, LLM ou persistência THEN o sistema SHALL registrar no log e manter o processo vivo.
5. WHEN o usuário escolhe "Sair" durante uma captura THEN o sistema SHALL parar a captura e gerar o resumo antes de encerrar.
6. The system SHALL ler os prompts de perguntas, de resumo, de notas parciais e de melhoria da transcrição de arquivos `.md` (`perguntas.md`, `resumo.md`, `notas-parciais.md`, `melhoria.md`) na pasta `Prompts:Directory` (padrão `%LOCALAPPDATA%\Cue\prompts`), relendo o arquivo a cada uso, de modo que uma edição vale a partir do próximo ciclo ou resumo.
7. IF um arquivo de prompt não existe THEN o sistema SHALL criá-lo com o texto padrão, sem nunca sobrescrever um arquivo existente; IF o arquivo está vazio ou ilegível THEN SHALL usar o texto padrão e registrar aviso no log; texto dentro de comentários HTML (`<!-- -->`) SHALL ser ignorado.

**Independent Test**: Executar sem internet e completar um ciclo iniciar → parar.

---

## Edge Cases

- IF a captura é iniciada com uma sessão já ativa THEN o sistema SHALL ignorar o pedido e manter a sessão.
- WHEN a captura é parada sem nenhum segmento transcrito THEN o sistema SHALL não gerar resumo e registrar "sessão vazia" no log.
- IF o microfone está mudo/sem fala THEN o sistema SHALL não persistir segmentos vazios.

---

## Requirement Traceability

| Requirement ID | Story | Phase | Status |
| -------------- | ----- | ----- | ------ |
| CUE-01 | P1: Transcrever a reunião | Design | Pending |
| CUE-02 | P1: Sugerir perguntas | Design | Pending |
| CUE-03 | P1: Resumo em Markdown | Design | Pending |
| CUE-04 | P1: Serviço de bandeja offline | Design | Pending |

**Coverage:** 4 total, 0 mapped to tasks, 4 unmapped ⚠️

---

## Sources

- Briefing do usuário (prompt de abertura do projeto) - restrições, stack, portas e seções do resumo.

---

## Success Criteria

- [ ] Em máquina sem internet, um ciclo iniciar → parar gera transcrição, perguntas e resumo.
- [ ] `dotnet build` e `dotnet test` passam sem warnings de nullable.
- [ ] Nenhuma chamada de rede não-loopback em runtime.
