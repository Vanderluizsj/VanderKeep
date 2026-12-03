using VKeeper.Aplicacao.Comum;
using VKeeper.Aplicacao.Notas.Colaboradores;
using VKeeper.Dominio.Entidades;
using VKeeper.Dominio.Enums;
using VKeeper.Dominio.Excecoes;
using VKeeper.Dominio.Interfaces;

namespace VKeeper.TestesUnitarios.Aplicacao;

public sealed class NoteCollaboratorServiceTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AddCollaboratorAsync_ForExistingAndPendingUsers_ShouldPersistAndNotify()
    {
        var ownerId = Guid.CreateVersion7();
        var existingId = Guid.CreateVersion7();
        var (service, noteRepo, userLookup, emailService, uow) = CreateSut(ownerId);
        userLookup.Users[ownerId] = new UserSummaryDto(ownerId, "dono@vkeeper.local", "Dono");
        userLookup.Users[existingId] = new UserSummaryDto(existingId, "existente@vkeeper.local", "Existente");

        var note = new Note(ownerId, "Compras da semana", null, NotePriority.Medium, FixedUtcNow);
        noteRepo.Notes.Add(note);

        // Existing user -> linked immediately.
        var existingResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "existente@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");

        Assert.True(existingResult.IsSuccess);
        Assert.True(existingResult.Value.EmailSent);
        Assert.True(existingResult.Value.RecipientHasAccount);
        var collab1 = Assert.Single(note.Collaborators);
        Assert.Equal(existingId, collab1.UserId);
        Assert.False(collab1.IsPending);

        // Unregistered user -> pending invite.
        var pendingResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "novo@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");

        Assert.True(pendingResult.IsSuccess);
        Assert.True(pendingResult.Value.EmailSent);
        Assert.False(pendingResult.Value.RecipientHasAccount);
        Assert.Equal(2, note.Collaborators.Count);
        Assert.True(note.Collaborators.Single(c => c.Email == "novo@vkeeper.local").IsPending);
        Assert.Equal(2, emailService.Invitations.Count);
        Assert.Equal(2, uow.SaveCalls);
    }

    [Fact]
    public async Task AddCollaboratorAsync_WhenSelfDuplicateLimitOrSmtpFailure_ShouldHandleGracefully()
    {
        var ownerId = Guid.CreateVersion7();
        var (service, noteRepo, userLookup, emailService, uow) = CreateSut(ownerId);
        userLookup.Users[ownerId] = new UserSummaryDto(ownerId, "dono@vkeeper.local", "Dono");

        var note = new Note(ownerId, "Projeto", null, NotePriority.High, FixedUtcNow);
        noteRepo.Notes.Add(note);

        // Self-invite and RFC 5322 malformed emails rejected.
        var selfResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "DONO@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");
        Assert.Equal(ErrorType.Validation, selfResult.ErrorType);

        var commaResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "a,b@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");
        Assert.Equal(ErrorType.Validation, commaResult.ErrorType);

        var semicolonResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "a;b@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");
        Assert.Equal(ErrorType.Validation, semicolonResult.ErrorType);

        // SMTP failure still persists collaborator and returns EmailSent = false.
        emailService.FailNext = true;
        var smtpFailResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "amigo@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");
        Assert.True(smtpFailResult.IsSuccess);
        Assert.False(smtpFailResult.Value.EmailSent);
        Assert.Single(note.Collaborators);

        // Duplicate rejected with Conflict.
        var dupResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "AMIGO@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");
        Assert.Equal(ErrorType.Conflict, dupResult.ErrorType);

        // TOCTOU UniqueConstraintViolationException translated to Conflict.
        uow.ThrowUniqueViolationNext = true;
        var toctouResult = await service.AddCollaboratorAsync(
            new AddCollaboratorRequest(note.Id, "corrida@vkeeper.local"),
            token => $"https://vkeeper.local/Invites/Open/{token}");
        Assert.Equal(ErrorType.Conflict, toctouResult.ErrorType);
    }

    [Fact]
    public async Task RemoveLeaveLinkAndResolveInvitation_ShouldEnforceAllTransitions()
    {
        var ownerId = Guid.CreateVersion7();
        var invitedUserId = Guid.CreateVersion7();
        var otherUserId = Guid.CreateVersion7();
        var note = new Note(ownerId, "Roteiro", null, NotePriority.Medium, FixedUtcNow);
        var collab = note.AddCollaborator("convidado@vkeeper.local", null, ownerId, FixedUtcNow);
        AttachNoteNavigation(collab, note);

        // 1. Anonymous visitor without account -> RequiresRegistration.
        var (anonService, anonRepo, anonLookup, _, _) = CreateSut(userId: null);
        anonRepo.Notes.Add(note);
        var reqReg = await anonService.ResolveInvitationAsync(collab.InvitationToken);
        Assert.True(reqReg.IsSuccess);
        Assert.Equal(InvitationResolutionStatus.RequiresRegistration, reqReg.Value.Status);
        Assert.Equal("convidado@vkeeper.local", reqReg.Value.InvitedEmail);

        // 2. Authenticated as wrong account -> WrongAccount.
        var (wrongService, wrongRepo, wrongLookup, _, _) = CreateSut(otherUserId);
        wrongRepo.Notes.Add(note);
        wrongLookup.Users[otherUserId] = new UserSummaryDto(otherUserId, "outro@vkeeper.local", "Outro");
        var wrongAcc = await wrongService.ResolveInvitationAsync(collab.InvitationToken);
        Assert.Equal(InvitationResolutionStatus.WrongAccount, wrongAcc.Value.Status);

        // 3. Anonymous visitor once account exists -> RequiresLogin WITHOUT mutating DB on anonymous GET (B2).
        anonLookup.Users[invitedUserId] = new UserSummaryDto(invitedUserId, "convidado@vkeeper.local", "Convidado");
        var reqLogin = await anonService.ResolveInvitationAsync(collab.InvitationToken);
        Assert.Equal(InvitationResolutionStatus.RequiresLogin, reqLogin.Value.Status);
        Assert.Null(collab.UserId);

        // 4. Authenticated collaborator opens invite -> links pending invite and ReadyToOpen.
        var (collabService, collabRepo, collabLookup, _, _) = CreateSut(invitedUserId);
        collabRepo.Notes.Add(note);
        collabLookup.Users[invitedUserId] = new UserSummaryDto(invitedUserId, "convidado@vkeeper.local", "Convidado");
        var ready = await collabService.ResolveInvitationAsync(collab.InvitationToken);
        Assert.Equal(InvitationResolutionStatus.ReadyToOpen, ready.Value.Status);
        Assert.Equal(note.Id, ready.Value.NoteId);
        Assert.Equal(invitedUserId, collab.UserId);

        // 5. Owner cannot leave own note; collaborator can leave.
        var (ownerService, ownerRepo, _, _, _) = CreateSut(ownerId);
        ownerRepo.Notes.Add(note);
        Assert.Equal(ErrorType.Validation, (await ownerService.LeaveSharedNoteAsync(note.Id)).ErrorType);
        Assert.True((await collabService.LeaveSharedNoteAsync(note.Id)).IsSuccess);
        Assert.Empty(note.Collaborators);

        // 6. LinkPendingInvitationsAsync links matching pending invitations.
        var pending2 = note.AddCollaborator("novo@vkeeper.local", null, ownerId, FixedUtcNow);
        AttachNoteNavigation(pending2, note);
        var linkedCount = await ownerService.LinkPendingInvitationsAsync(otherUserId, "NOVO@vkeeper.local");
        Assert.Equal(1, linkedCount);
        Assert.Equal(otherUserId, pending2.UserId);

        // 7. Owner removes collaborator.
        Assert.True((await ownerService.RemoveCollaboratorAsync(note.Id, pending2.Id)).IsSuccess);
        Assert.Empty(note.Collaborators);
    }

    private static void AttachNoteNavigation(NoteCollaborator collaborator, Note note)
    {
        var prop = typeof(NoteCollaborator).GetProperty(nameof(NoteCollaborator.Note))!;
        prop.SetValue(collaborator, note);
    }

    private static (
        NoteCollaboratorService Service,
        FakeNoteRepository NoteRepo,
        FakeUserLookupService UserLookup,
        FakeEmailService EmailService,
        FakeUnitOfWork Uow) CreateSut(Guid? userId)
    {
        var noteRepo = new FakeNoteRepository();
        var userLookup = new FakeUserLookupService();
        var emailService = new FakeEmailService();
        var uow = new FakeUnitOfWork();

        var service = new NoteCollaboratorService(
            noteRepo,
            userLookup,
            emailService,
            uow,
            new FakeCurrentUserService(userId),
            new FakeDateTimeProvider(FixedUtcNow),
            new AddCollaboratorValidator());

        return (service, noteRepo, userLookup, emailService, uow);
    }

    private sealed class FakeCurrentUserService(Guid? userId) : ICurrentUserService
    {
        public Guid? UserId => userId;
        public bool IsAuthenticated => userId.HasValue;
    }

    private sealed class FakeDateTimeProvider(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow => utcNow;
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveCalls { get; private set; }
        public bool ThrowUniqueViolationNext { get; set; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (ThrowUniqueViolationNext)
            {
                ThrowUniqueViolationNext = false;
                throw new UniqueConstraintViolationException("Duplicate collaborator.", new InvalidOperationException("2601"));
            }

            SaveCalls++;
            return Task.FromResult(1);
        }
    }

    private sealed class FakeEmailService : IEmailService
    {
        public bool FailNext { get; set; }
        public List<(string Email, string Url, bool HasAccount)> Invitations { get; } = [];

        public Task SendPasswordResetAsync(string recipientEmail, string recipientName, string resetUrl, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task SendCollaboratorInvitationAsync(
            string recipientEmail,
            string? recipientName,
            string inviterName,
            string noteTitle,
            string inviteUrl,
            bool recipientHasAccount,
            CancellationToken cancellationToken = default)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("SMTP down");
            }

            Invitations.Add((recipientEmail, inviteUrl, recipientHasAccount));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUserLookupService : IUserLookupService
    {
        public Dictionary<Guid, UserSummaryDto> Users { get; } = [];

        public Task<UserSummaryDto?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
        {
            var normalized = NoteCollaborator.NormalizeEmail(email);
            return Task.FromResult(Users.Values.FirstOrDefault(u => NoteCollaborator.NormalizeEmail(u.Email) == normalized));
        }

        public Task<UserSummaryDto?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Users.TryGetValue(userId, out var user) ? user : null);

        public Task<IReadOnlyDictionary<Guid, UserSummaryDto>> GetByIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<Guid, UserSummaryDto> map = userIds
                .Distinct()
                .Where(Users.ContainsKey)
                .ToDictionary(id => id, id => Users[id]);
            return Task.FromResult(map);
        }
    }

    private sealed class FakeNoteRepository : INoteRepository
    {
        public List<Note> Notes { get; } = [];

        public Task<Note?> GetByIdAsync(
            Guid id,
            Guid userId,
            bool includeCategories = true,
            bool includeDeleted = false,
            bool asNoTracking = false,
            bool includeChecklistItems = false,
            bool includeCollaborators = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Notes.FirstOrDefault(n => n.Id == id && n.UserId == userId && (includeDeleted || !n.IsDeleted)));

        public Task<Note?> GetAccessibleByIdAsync(
            Guid id,
            Guid userId,
            bool includeCategories = true,
            bool includeChecklistItems = false,
            bool includeCollaborators = false,
            bool asNoTracking = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Notes.FirstOrDefault(n => n.Id == id && !n.IsDeleted && (n.UserId == userId || n.Collaborators.Any(c => c.UserId == userId))));

        public Task<IReadOnlyList<Note>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, Guid userId, bool includeDeleted = false, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Note>>(Array.Empty<Note>());

        public Task<IReadOnlyList<Note>> ListGroupForReorderAsync(Guid userId, bool isArchived, bool isPinned, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Note>>(Array.Empty<Note>());

        public Task<(IReadOnlyList<Note> Items, int TotalCount)> ListPagedAsync(NoteQueryFilter filter, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<Note>, int)>((Array.Empty<Note>(), 0));

        public Task<(IReadOnlyList<Note> Items, int TotalCount)> ListSharedPagedAsync(SharedNoteQueryFilter filter, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<Note>, int)>((Array.Empty<Note>(), 0));

        public Task<int> CountSharedWithUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<NoteCollaborator?> GetCollaboratorByTokenAsync(string invitationToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(Notes.Where(n => !n.IsDeleted).SelectMany(n => n.Collaborators).FirstOrDefault(c => c.InvitationToken == invitationToken));

        public Task<IReadOnlyList<NoteCollaborator>> ListPendingCollaborationsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<NoteCollaborator> result = Notes
                .SelectMany(n => n.Collaborators)
                .Where(c => c.UserId is null && c.NormalizedEmail == normalizedEmail)
                .ToArray();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<Note>> ListDeletedByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Note>>(Array.Empty<Note>());

        public Task AddAsync(Note note, CancellationToken cancellationToken = default)
        {
            Notes.Add(note);
            return Task.CompletedTask;
        }

        public void Remove(Note note) => Notes.Remove(note);
        public void RemoveRange(IEnumerable<Note> notes) { }
    }
}
