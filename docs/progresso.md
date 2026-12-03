# VKeeper — Registro de Progresso

> Documento oficial de acompanhamento de progresso conforme `docs/PROCESS.md`.

---

## Status geral

- **Status do MVP:** **Todas as fases do MVP (Fases 0 a 6) concluídas e aprovadas em auditoria técnica independente!**
- **Build e Testes (Release):** **0 avisos, 0 erros** — **187/187 testes aprovados** (`84` unitários + `103` de integração contra SQL Server real `VKeeperDb_Test`).
- **Repositório remoto:** `origin` configurado em `https://github.com/Vanderluizsj/VanderKeep.git` com pipeline unificado CI/CD em `.github/workflows/main_vkeeper.yml` (Azure App Service `vkeeper` + Azure SQL via OIDC e EF Core Migration Bundle — `ADR-15` aprovada).

---

## Fases concluídas

### Fase 0 — Descoberta, Planejamento e Arquitetura (Concluída em 2026-11-26)
- Requisitos, regras de negócio, Clean Architecture por feature, convenção `ADR-16`, persistência SQL Server + CI futuro e roadmap consolidados em `docs/planejamento-de-produto.md`, `docs/decisoes-tecnicas.md` e `docs/progresso.md`.

### Fase 1 — Fundação da Solução e Infraestrutura Base (Concluída em 2026-11-26)
- Solução em `.NET 10.0` (pacotes Microsoft `10.0.15`, FluentValidation `12.2.0`, xUnit `2.9.3`) estruturada nos 6 projetos da Clean Architecture, com CSRF global, tratamento de erros HTTP, layout Bootstrap 5 em `pt-BR` e testes base.

### Fase 2 — Domínio e Persistência Core (Concluída em 2026-11-27)
- Entidades `Note`, `Category`, `NoteCategory`, enums `NotePriority` e `NoteSortBy`, repositórios isolados por `UserId`, Fluent API (`ADR-13`), rebrand completo para **`VKeeper`** (`ADR-18`), proteção de `appsettings.Development.json` no `.gitignore` (`ADR-19`) e aplicação real da migration `InitialCreate` no banco **`VKeeperDb`**.

### Fase 3 — Autenticação, Contas e Segurança (Concluída em 2026-11-27)
- `ApplicationUser` com UUID v7 (`ADR-06`), `VKeeperUserClaimsPrincipalFactory`, endurecimento de cookies (Identity, Antiforgery e TempData), `AccountController` + views MVC em Bootstrap (`Register`, `Login`, `ChangePassword`, `Logout` anti-CSRF, `AccessDenied`), e suíte de integração contra o banco isolado **`VKeeperDb_Test`**.

### Fase 4 — Casos de Uso e MVC de Categorias (Concluída em 2026-11-27)
- `CategoryService`, FluentValidation, `CategoriesController` e views MVC em Bootstrap 5 (`Index`, `Create`, `Edit`, `Delete` com preservação das notas), cobertura unitária e testes de integração anti-IDOR contra `VKeeperDb_Test`.

### Fase 5 — Casos de Uso e MVC de Notas e Lixeira (Concluída em 2026-11-27)
- `NoteService`, `NotesController`, `TrashController`, relacionamento N:N com validação de propriedade (`RN03`), Pin, Arquivamento, Lixeira (mover, restaurar, excluir permanentemente, esvaziar), busca textual, filtros combinados, ordenação, paginação de 12 itens com clamp de página fora do limite, redirecionamento autenticado direto para `/Notes` e cobertura completa unitária + integração anti-IDOR.

### Fase 6 — Polimento de UX, Hardening, Workflow CI e Fechamento do MVP (Concluída em 2026-11-27)
- **Hardening de segurança e robustez:**
  - `SecurityHeadersMiddleware` adicionando `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy` e `Content-Security-Policy`.
  - Tratamento de concorrência TOCTOU no índice único `UX_Categories_UserId_NormalizedTitle`: `UniqueConstraintViolationException` (em `VKeeper.Dominio`), tradução de `SqlException` (`2601`/`2627`) em `UnitOfWork`, tratamento para `Result.Conflict` em `CategoryService` e validação real contra SQL Server em `CategoriesIntegrationTests`.
  - Uniformização de `id == Guid.Empty` (`404 NotFound`) em `CategoriesController` e `CategoryService`.
  - Prevenção progressiva de double-submit em `wwwroot/js/site.js` com guarda `event.defaultPrevented`, controle de reentrada e restauração compatível com *bfcache* (`pageshow`).
- **Polimento visual e acessibilidade:**
  - Remoção de `<script type="importmap"></script>` vazio e de atributos `style="..."` inline (substituídos por `.note-description`, `.note-card`, `.note-card-actions` em `wwwroot/css/site.css`).
  - Adição de `aria-current="page"` nos links ativos da navbar e da paginação.
- **CI/CD e Documentação de portfólio:**
  - Workflow inicial `.github/workflows/ci.yml` evoluído e consolidado em `.github/workflows/main_vkeeper.yml` (CI com *service container* SQL Server 2022 Express + CD para Azure App Service `vkeeper` e Azure SQL via OIDC e `efbundle`, com `EnableRetryOnFailure` validado em `128/128` testes em Release).
  - `README.md` completo na raiz do repositório com visão do produto, arquitetura, segurança, instruções de setup local, testes e CI/CD Azure.

---

## Evoluções pós-MVP

### Melhoria de UX #1 — Recuperação de senha ("Esqueci minha senha") (Concluída em 2026-12-02)
- Fluxo completo MVC (PRG) em `AccountController` (`ForgotPassword`, `ForgotPasswordConfirmation`, `ResetPassword`) com link direto na tela `Login`, pré-preenchimento progressivo do e-mail digitado no Login via `sessionStorage` (sem PII em query string) e exibição do e-mail mascarado (`EmailMasker`, ex.: `van*****@gmail.com`) na confirmação.
- Segurança OWASP: anti-enumeração de contas, link com `userId` + token `Base64Url` (sem e-mail na URL), `Email:PublicBaseUrl` + `AllowedHosts` via `defaultHostName` real da Azure contra *Password Reset Poisoning*, rate limiting nativo por IP (`ForgotPasswordPolicy`: 5 req/min), validade reduzida para 1 hora (`DataProtectionTokenProviderOptions`), `Cache-Control: no-store` e `Referrer-Policy: no-referrer` em `ResetPassword`, limpeza automática de *lockout* exclusivamente após redefinição bem-sucedida e tradução de `InvalidToken` em `IdentityErrorTranslator`.
- Infraestrutura de e-mail e observabilidade (`ADR-20`): contrato `IEmailService` em `VKeeper.Aplicacao.Comum`, implementação `SmtpEmailService` com `MailKit 5.0.0` em `VKeeper.Infraestrutura` (HTML + texto plano escapados, sanitização CRLF, validação de URI `http`/`https` e `FromAddress`), fallback automático para log restrito ao ambiente `Development`, `AddAzureWebAppDiagnostics()` para Fluxo de Logs no Azure App Service Windows e suporte validado a secrets `EMAIL_*` no pipeline `.github/workflows/main_vkeeper.yml`.
- Cobertura automatizada: `FakeEmailService`, `SmtpEmailServiceTests` (em `Infraestrutura/`), `EmailMaskerTests`, `IdentityErrorTranslatorTests` (`InvalidToken`) e testes ponta a ponta + segurança em `AccountIntegrationTests`.

### Melhoria de UX #2 (Entrega 1 pós-MVP) — Layout otimizado + Cores e Fundos nas notas (Concluída em 2026-12-02)
- **Domínio e Persistência (`ADR-21`):** enums `NoteColor` (10 cores suaves) e `NoteBackgroundPattern` (6 padrões sutis em CSS/SVG compatíveis com CSP), métodos `UpdateAppearance` em `Note`, mapeamento Fluent API com valores padrão seguros e migration `20261202170824_AddNoteAppearance` aplicada em `VKeeperDb`.
- **Aplicação e Web:** propagação em `CreateNote`/`UpdateNote`/DTOs + `UpdateAppearanceAsync` com proteção CSRF e anti-IDOR; novo layout mantendo a identidade visual do VKeeper (topbar `bg-dark` com pesquisa global, sidebar colapsável/offcanvas via `SidebarViewComponent` com categorias e contadores, criação rápida inline `"Criar uma nota rápida..."`, grid responsivo até 4 colunas com seções `FIXADAS` e `OUTRAS`, preview ao vivo em `Create`/`Edit` e paleta rápida nos cards e detalhes).

### Melhoria de UX #3 (Entrega 2 pós-MVP) — Arrastar e soltar / Reordenação manual (Concluída em 2026-12-02)
- **Domínio e Persistência (`ADR-22`):** `NoteSortBy.ManualOrder`, propriedade `SortOrder` (default `0`) e `UpdateSortOrder(int)` em `Note` (preservando `UpdatedAtUtc`), `INoteRepository.GetByIdsAsync`, ordenação `SortOrder ASC, UpdatedAtUtc DESC` e migration aditiva `20261202173722_AddNoteSortOrder` aplicada em `VKeeperDb`.
- **Aplicação e Web:** caso de uso `ReorderNotes` (`ReorderNotesRequest`, `ReorderNotesValidator`, `NoteService.ReorderAsync`), `POST /Notes/Reorder` com proteção anti-CSRF via header `RequestVerificationToken` (`Program.cs`) e validação estrita de propriedade/grupo (`Fixadas` vs `Outras`, ativas vs arquivadas), e Drag & Drop HTML5 nativo + reordenação por teclado na alça `⋮⋮` com reversão automática em caso de erro (`site.js`).

### Melhoria de UX #4 (Entrega 3 pós-MVP) — Notas tipo Lista / Checklist + Ajustes de Navbar (Concluída em 2026-12-02)
- **Polimentos de Navbar:** alinhamento do bloco de usuário (`Olá`, `Alterar senha`, `Sair`) à extrema direita (`ms-auto`) e substituição do ícone da marca por monograma **"V"** autoral do VKeeper (e ícone de documento em `Notas` na sidebar).
- **Domínio e Persistência (`ADR-23`):** `NoteType` (`Text`/`Checklist`), entidade `NoteChecklistItem` (máx. 100 itens / 250 chars), métodos `UpdateType`, `ReplaceChecklistItems` e `ToggleChecklistItem` em `Note`, `NoteChecklistItemConfiguration` (`Cascade` para `Notes`, índice `(NoteId, SortOrder)`), busca textual incluindo itens de checklist e migration aditiva `20261202200013_AddNoteChecklist` aplicada em `VKeeperDb`.
- **Aplicação e Web:** suporte completo a `Checklist` em `Create`/`Edit` (`_NoteChecklistEditor.cshtml` com atalho `Enter` para adicionar itens), atalhos `"Nova lista"`, prévia clicável nos cards (`_NoteCard.cshtml`), visão completa com contador em `Details.cshtml`, prévia somente leitura na `Lixeira` e endpoint `POST /Notes/ToggleChecklistItem` protegido por CSRF (`RequestVerificationToken`), `401` JSON e anti-IDOR.

### Melhoria de UX #5 (Entrega 4 pós-MVP) — Colaboradores por e-mail / Compartilhamento de notas (Concluída em 2026-12-03)
- **Domínio e Persistência (`ADR-24`):** entidade `NoteCollaborator` (máx. 20 colaboradores/nota, token opaco de 256 bits `Base64Url`, suporte a convite pendente sem conta), métodos de acesso e gestão em `Note`, `NoteCollaboratorConfiguration` (`Cascade` para `Notes`, `Restrict` para `AspNetUsers`, índices únicos `(NoteId, NormalizedEmail)` e `InvitationToken` + índices filtrados) e migration aditiva `20261203115510_AddNoteCollaborators` aplicada em `VKeeperDb`.
- **Aplicação e E-mail:** `INoteCollaboratorService`/`NoteCollaboratorService` (`AddCollaborator`, `RemoveCollaborator`, `LeaveSharedNote`, `LinkPendingInvitations`, `ResolveInvitation`), `IUserLookupService`/`UserLookupService` (sem Identity na Aplicação), `IEmailService.SendCollaboratorInvitationAsync` em `SmtpEmailService` e permissões granulares Owner vs Collaborator em `NoteService`.
- **Web, UX e Segurança:** `PublicUrlBuilder`, `InvitesController` (`/Invites/Open/{token}` sem PII na URL, `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, tela `WrongAccount` com `EmailMasker` e `SwitchAccount` anti-CSRF), pré-preenchimento via `TempData` e vínculo automático em `AccountController.Register`/`Login`, seção `Compartilhadas comigo` no `/Notes`, visão dedicada `/Notes/Shared` com contador na sidebar, painel de colaboradores em `Details.cshtml`, proteção de categorias em `Edit.cshtml` e rate limiting (`CollaboratorInvitePolicy` 10/min por usuário + `InviteOpenPolicy` 20/min por IP) com `UseRateLimiter()` após `UseAuthentication()`/`UseAuthorization()`.

---

## Testes executados

### Validação mais recente — Entrega 4 pós-MVP (2026-12-03)
- `dotnet build VKeeper.sln --no-restore --configuration Release`: **Êxito (0 avisos, 0 erros)**.
- `VKeeper.TestesUnitarios`: **84/84 aprovados** (`BaseEntityTests`, `ResultTests`, `PagedResultTests`, `CategoryTests`, `NoteCategoryTests`, `NoteTests`, `CategoryServiceTests`, `NoteServiceTests`, `NoteCollaboratorServiceTests`).
- `VKeeper.TestesIntegracao`: **103/103 aprovados** contra o SQL Server real **`VKeeperDb_Test`** (`SmokeTests`, `IdentityErrorTranslatorTests`, `CurrentUserServiceTests`, `EmailMaskerTests`, `SmtpEmailServiceTests`, `AccountIntegrationTests`, `CategoriesIntegrationTests`, `NotesAndTrashIntegrationTests`, `NoteCollaboratorsIntegrationTests`).
- **Total consolidado:** **187/187 testes aprovados**.

### Validação final do MVP — Fase 6 (2026-11-27)
- `dotnet build VKeeper.sln --no-restore --configuration Release`: **Êxito (0 avisos, 0 erros)**.
- `VKeeper.TestesUnitarios`: **72/72 aprovados** (`298 ms`) — `BaseEntityTests`, `ResultTests`, `PagedResultTests`, `CategoryTests`, `NoteCategoryTests`, `NoteTests`, `CategoryServiceTests` (incluindo fronteira de 50 chars, `Guid.Empty`, títulos inválidos e `UniqueConstraintViolationException`) e `NoteServiceTests`.
- `VKeeper.TestesIntegracao`: **56/56 aprovados** contra o SQL Server real **`VKeeperDb_Test`** — `SmokeTests` (incluindo headers HTTP/CSP), `IdentityErrorTranslatorTests`, `CurrentUserServiceTests`, `AccountIntegrationTests`, `CategoriesIntegrationTests` (incluindo tradução real de `SqlException 2601/2627` em `UnitOfWork`, conflito em `Edit`, `Guid.Empty`, estado vazio e anti-IDOR) e `NotesAndTrashIntegrationTests`.
- **Total consolidado:** **128/128 testes aprovados**.

---

## Revisões realizadas

- **Fase 1 (2026-11-26):** Rodada 1 Reprovado -> Rodada 2 **Aprovado**.
- **Fase 2 (2026-11-27):** Aprovado com ressalvas -> refinamentos + migration `InitialCreate` aplicada em `VKeeperDb`.
- **Fase 3 (2026-11-27):** Rodada 1 Aprovado com ressalvas -> Rodada 2 **Aprovado**.
- **Fase 4 (2026-11-27):** Rodada 1 **Aprovado**.
- **Fase 5 (2026-11-27):** Rodada 1 Aprovado com ressalvas -> Rodada 2 **Aprovado**.
- **Fase 6 (2026-11-27):** Rodada 1 Aprovado com ressalvas (2 Médios: `bfcache`/reentrada em `site.js` e teste real de `UnitOfWork` contra SQL Server; 2 Baixos: `cancel-in-progress` no `ci.yml` e `aria-current="page"`) -> Rodada 2 **Aprovado** com zero achados remanescentes.
- **Pipeline CI/CD Azure (2026-11-27):** Rodada 1 Aprovado com ressalvas (trava `refs/heads/main`, `working-directory: ./efbundle`, alinhamento documental) -> Rodada 2 **Aprovado**.
- **Melhoria de UX #1 — Esqueci minha senha (2026-12-02):** Rodada 1 Aprovado com ressalvas (1 Alto: `PublicBaseUrl`/`AllowedHosts`; 3 Médios: rate limiting, validação de secrets SMTP no workflow e cobertura de testes; 4 Baixos) -> Rodada 2 **Aprovado** com zero achados remanescentes (`149/149` testes em Release). Evolução incremental (Opção A + `EmailMasker` + Azure diagnostics) **Aprovada** em auditoria independente (`162/162` testes em Release).
- **Melhoria de UX #2 — Entrega 1 Layout otimizado + Cores e Fundos (2026-12-02):** Rodada 1 Aprovado com ressalvas (5 Médios: `ModelState` em `UpdateAppearance`, invocação única da `SidebarViewComponent`, stacking context/consolidação de forms da paleta, acessibilidade WCAG e guarda de `SelectedCategoryIds`; 4 Baixos) -> Rodada 2 **Aprovado** com zero achados remanescentes (`165/165` testes em Release).
- **Melhoria de UX #3 — Entrega 2 Arrastar e soltar / Drag & Drop (2026-12-02):** Rodada 1 Aprovado com ressalvas (1 Alto: salto/colisão de `SortOrder = 0` em paginação/filtros; 4 Médios: `401`/redirect no `fetch`, serialização de requisições, cancelamento com `Escape` e cobertura de testes; 2 Baixos) -> Rodada 2 **Aprovado** com zero achados remanescentes (`170/170` testes em Release).
- **Melhoria de UX #4 — Entrega 3 Notas tipo Lista / Checklist + Ajustes de Navbar (2026-12-02):** Rodada 1 Reprovado (1 Crítico: `[Required]` implícito em `ChecklistItemFormViewModel.Text` bloqueando POST real de notas texto com linha oculta vazia; 4 Médios: badge duplicado em `Details`, link dentro de `role="button"`, guarda de `NoteType` em `ReplaceChecklistItems`/validators e cobertura de integração realista/anti-XSS; 5 Baixos) -> Rodada 2 **Aprovado** com zero achados remanescentes (`174/174` testes em Release).
- **Melhoria de UX #5 — Entrega 4 Colaboradores por e-mail / Compartilhamento de notas (2026-12-03):** Rodada 1 Aprovado com ressalvas (4 Médios: retorno `200` em `Edit` POST inválido para nota inacessível, log de exceções SMTP, validação estrita de e-mail RFC 5322 e cobertura de integração para `RemoveCollaborator`/`SwitchAccount`/arquivadas/mascaramento; 5 Baixos) -> Rodada 2 **Aprovado** com zero achados remanescentes (`187/187` testes em Release).

---

## Pendências conhecidas (pós-MVP)

1. **Validação da 1ª execução do pipeline CI/CD no GitHub Actions:** acompanhar a execução verde de `.github/workflows/main_vkeeper.yml` (testes, `efbundle` no Azure SQL e deploy no Azure App Service `vkeeper`) após o `git push`.
2. **Rodada de ajustes de UX com o solicitante:** conforme sinalizado pelo solicitante, ajustes visuais/UX pós-testes manuais serão coletados após a publicação inicial.
