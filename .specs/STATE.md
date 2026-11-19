# Project State

## Decisions

### AD-001
- **Decision**: Application define todos os ports (incluindo `INotifier` e `ISummaryFileWriter`) e depende só de Domain; Infrastructure os implementa; Host faz a composição.
- **Reason**: Briefing exige Application dependendo só de Domain e testes sem I/O real.
- **Trade-off**: Dois ports além dos cinco do briefing (`INotifier`, `ISummaryFileWriter`).
- **Scope**: todos os projetos Cue.*
- **Date**: 2026-11-19
- **Status**: active

### AD-002
- **Decision**: Todo cliente de LLM valida o host do endpoint como loopback na construção e recusa qualquer outro.
- **Reason**: Briefing: zero rede em runtime além de loopback.
- **Trade-off**: Ollama remoto/LAN impossível sem mudar o código.
- **Scope**: Cue.Infrastructure (ILlmClient)
- **Date**: 2026-11-19
- **Status**: active

## Handoff

- **Feature**: .specs/features/cue-assistant
- **Phase / Task**: Design aguardando revisão
- **Completed**: Specify (aprovado)
- **Next step**: usuário revisa design.md; só então Tasks
- **Blockers**: none
- **Uncommitted files**: all (no git repo)
- **Branch**: none
