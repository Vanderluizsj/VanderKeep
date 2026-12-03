using FluentValidation;
using VKeeper.Aplicacao.Comum;
using VKeeper.Dominio.Entidades;
using VKeeper.Dominio.Excecoes;
using VKeeper.Dominio.Interfaces;

namespace VKeeper.Aplicacao.Notas.Colaboradores;

public sealed class NoteCollaboratorService : INoteCollaboratorService
{
    private const string UnauthenticatedMessage = "Usuário não autenticado.";
    private const string NoteNotFoundMessage = "Nota não encontrada.";
    private const string DuplicateCollaboratorMessage = "Este e-mail já é colaborador desta nota.";

    private readonly INoteRepository _noteRepository;
    private readonly IUserLookupService _userLookupService;
    private readonly IEmailService _emailService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IValidator<AddCollaboratorRequest> _addValidator;

    public NoteCollaboratorService(
        INoteRepository noteRepository,
        IUserLookupService userLookupService,
        IEmailService emailService,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUserService,
        IDateTimeProvider dateTimeProvider,
        IValidator<AddCollaboratorRequest> addValidator)
    {
        _noteRepository = noteRepository;
        _userLookupService = userLookupService;
        _emailService = emailService;
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _dateTimeProvider = dateTimeProvider;
        _addValidator = addValidator;
    }

    public async Task<Result<AddCollaboratorResponse>> AddCollaboratorAsync(
        AddCollaboratorRequest request,
        Func<string, string?> buildInviteUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(buildInviteUrl);

        if (!TryGetUserId(out var userId))
        {
            return Result<AddCollaboratorResponse>.Forbidden(UnauthenticatedMessage);
        }

        var validation = await _addValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<AddCollaboratorResponse>.ValidationFailure(validation.Errors.Select(e => e.ErrorMessage));
        }

        var note = await _noteRepository.GetByIdAsync(
            request.NoteId,
            userId,
            includeCategories: false,
            includeDeleted: false,
            asNoTracking: false,
            includeChecklistItems: false,
            includeCollaborators: true,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result<AddCollaboratorResponse>.NotFound(NoteNotFoundMessage);
        }

        var normalizedEmail = NoteCollaborator.NormalizeEmail(request.Email);
        var owner = await _userLookupService.FindByIdAsync(userId, cancellationToken);
        if (owner is not null && NoteCollaborator.NormalizeEmail(owner.Email) == normalizedEmail)
        {
            return Result<AddCollaboratorResponse>.ValidationFailure(
                new[] { "Você já é o proprietário desta nota." });
        }

        if (note.Collaborators.Any(c => c.NormalizedEmail == normalizedEmail))
        {
            return Result<AddCollaboratorResponse>.Conflict(DuplicateCollaboratorMessage);
        }

        if (note.Collaborators.Count >= Note.MaxCollaborators)
        {
            return Result<AddCollaboratorResponse>.ValidationFailure(
                new[] { $"Uma nota pode ter no máximo {Note.MaxCollaborators} colaboradores." });
        }

        var existingRecipient = await _userLookupService.FindByEmailAsync(request.Email, cancellationToken);
        if (existingRecipient is not null && existingRecipient.Id == userId)
        {
            return Result<AddCollaboratorResponse>.ValidationFailure(
                new[] { "Você já é o proprietário desta nota." });
        }

        var now = _dateTimeProvider.UtcNow;
        var collaborator = note.AddCollaborator(
            request.Email,
            existingRecipient?.Id,
            userId,
            now);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return Result<AddCollaboratorResponse>.Conflict(DuplicateCollaboratorMessage);
        }

        var emailSent = false;
        var inviteUrl = buildInviteUrl(collaborator.InvitationToken);
        if (!string.IsNullOrWhiteSpace(inviteUrl))
        {
            try
            {
                await _emailService.SendCollaboratorInvitationAsync(
                    collaborator.Email,
                    existingRecipient?.DisplayName,
                    owner?.DisplayName ?? "Um usuário do VKeeper",
                    note.Title,
                    inviteUrl,
                    recipientHasAccount: existingRecipient is not null,
                    cancellationToken: cancellationToken);

                emailSent = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                emailSent = false;
            }
        }

        return Result<AddCollaboratorResponse>.Success(
            new AddCollaboratorResponse(
                collaborator.Id,
                emailSent,
                existingRecipient is not null));
    }

    public async Task<Result> RemoveCollaboratorAsync(
        Guid noteId,
        Guid collaboratorId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (noteId == Guid.Empty || collaboratorId == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            noteId,
            userId,
            includeCategories: false,
            includeDeleted: false,
            asNoTracking: false,
            includeChecklistItems: false,
            includeCollaborators: true,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var removed = note.RemoveCollaborator(collaboratorId);
        if (!removed)
        {
            return Result.NotFound("Colaborador não encontrado nesta nota.");
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> LeaveSharedNoteAsync(
        Guid noteId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (noteId == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetAccessibleByIdAsync(
            noteId,
            userId,
            includeCategories: false,
            includeChecklistItems: false,
            includeCollaborators: true,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        if (note.IsOwner(userId))
        {
            return Result.ValidationFailure(new[] { "O proprietário não pode sair da própria nota." });
        }

        var removed = note.RemoveCollaboratorByUser(userId);
        if (!removed)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<int> LinkPendingInvitationsAsync(
        Guid userId,
        string email,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(email))
        {
            return 0;
        }

        var normalizedEmail = NoteCollaborator.NormalizeEmail(email);
        var pendingInvitations = await _noteRepository.ListPendingCollaborationsByEmailAsync(
            normalizedEmail,
            cancellationToken);

        if (pendingInvitations.Count == 0)
        {
            return 0;
        }

        var now = _dateTimeProvider.UtcNow;
        var anyLinked = false;
        var visibleLinkedCount = 0;

        foreach (var invitation in pendingInvitations)
        {
            if (invitation.Note is not null && invitation.Note.UserId == userId)
            {
                continue;
            }

            invitation.LinkUser(userId, now);
            anyLinked = true;

            if (invitation.Note is null || !invitation.Note.IsDeleted)
            {
                visibleLinkedCount++;
            }
        }

        if (anyLinked)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return visibleLinkedCount;
    }

    public async Task<Result<ResolveInvitationDto>> ResolveInvitationAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Trim().Length > NoteCollaborator.MaxTokenLength)
        {
            return Result<ResolveInvitationDto>.Success(new ResolveInvitationDto(InvitationResolutionStatus.NotFound));
        }

        var collaborator = await _noteRepository.GetCollaboratorByTokenAsync(token.Trim(), cancellationToken);
        if (collaborator is null || collaborator.Note is null || collaborator.Note.IsDeleted)
        {
            return Result<ResolveInvitationDto>.Success(new ResolveInvitationDto(InvitationResolutionStatus.NotFound));
        }

        if (TryGetUserId(out var currentUserId))
        {
            var currentUser = await _userLookupService.FindByIdAsync(currentUserId, cancellationToken);
            if (currentUser is null)
            {
                return Result<ResolveInvitationDto>.Success(new ResolveInvitationDto(InvitationResolutionStatus.NotFound));
            }

            if (collaborator.Note.UserId == currentUserId ||
                collaborator.UserId == currentUserId)
            {
                return Result<ResolveInvitationDto>.Success(
                    new ResolveInvitationDto(InvitationResolutionStatus.ReadyToOpen, collaborator.NoteId));
            }

            if (NoteCollaborator.NormalizeEmail(currentUser.Email) == collaborator.NormalizedEmail)
            {
                if (!collaborator.UserId.HasValue)
                {
                    collaborator.LinkUser(currentUserId, _dateTimeProvider.UtcNow);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                }

                return Result<ResolveInvitationDto>.Success(
                    new ResolveInvitationDto(InvitationResolutionStatus.ReadyToOpen, collaborator.NoteId));
            }

            return Result<ResolveInvitationDto>.Success(
                new ResolveInvitationDto(
                    InvitationResolutionStatus.WrongAccount,
                    collaborator.NoteId,
                    collaborator.Email,
                    currentUser.Email));
        }

        // For anonymous visitors, never mutate the database on GET (linking happens safely on login/register).
        if (collaborator.UserId.HasValue)
        {
            return Result<ResolveInvitationDto>.Success(
                new ResolveInvitationDto(InvitationResolutionStatus.RequiresLogin, collaborator.NoteId));
        }

        var existingUser = await _userLookupService.FindByEmailAsync(collaborator.Email, cancellationToken);
        if (existingUser is not null)
        {
            return Result<ResolveInvitationDto>.Success(
                new ResolveInvitationDto(InvitationResolutionStatus.RequiresLogin, collaborator.NoteId));
        }

        return Result<ResolveInvitationDto>.Success(
            new ResolveInvitationDto(
                InvitationResolutionStatus.RequiresRegistration,
                collaborator.NoteId,
                collaborator.Email));
    }

    private bool TryGetUserId(out Guid userId)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            userId = Guid.Empty;
            return false;
        }

        userId = _currentUserService.UserId.Value;
        return userId != Guid.Empty;
    }
}
