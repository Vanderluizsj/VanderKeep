using FluentValidation;
using VKeeper.Aplicacao.Comum;
using VKeeper.Aplicacao.Notas.AtualizarNota;
using VKeeper.Aplicacao.Notas.Colaboradores;
using VKeeper.Aplicacao.Notas.CriarNota;
using VKeeper.Aplicacao.Notas.ListarNotas;
using VKeeper.Aplicacao.Notas.Lixeira;
using VKeeper.Aplicacao.Notas.ObterNota;
using VKeeper.Aplicacao.Notas.ReordenarNotas;
using VKeeper.Dominio.Entidades;
using VKeeper.Dominio.Enums;
using VKeeper.Dominio.Interfaces;

namespace VKeeper.Aplicacao.Notas;

public sealed class NoteService : INoteService
{
    private const int DescriptionPreviewMaxLength = 180;
    private const string UnauthenticatedMessage = "Usuário não autenticado.";
    private const string NoteNotFoundMessage = "Nota não encontrada.";
    private const string InvalidCategoriesMessage = "Uma ou mais categorias selecionadas não existem ou não pertencem à sua conta.";

    private readonly INoteRepository _noteRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IUserLookupService _userLookupService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IValidator<CreateNoteRequest> _createValidator;
    private readonly IValidator<UpdateNoteRequest> _updateValidator;
    private readonly IValidator<ReorderNotesRequest> _reorderValidator;

    public NoteService(
        INoteRepository noteRepository,
        ICategoryRepository categoryRepository,
        IUserLookupService userLookupService,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUserService,
        IDateTimeProvider dateTimeProvider,
        IValidator<CreateNoteRequest> createValidator,
        IValidator<UpdateNoteRequest> updateValidator,
        IValidator<ReorderNotesRequest> reorderValidator)
    {
        _noteRepository = noteRepository;
        _categoryRepository = categoryRepository;
        _userLookupService = userLookupService;
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _dateTimeProvider = dateTimeProvider;
        _createValidator = createValidator;
        _updateValidator = updateValidator;
        _reorderValidator = reorderValidator;
    }

    public async Task<Result<PagedResult<NoteListItemDto>>> ListAsync(
        ListNotesQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!TryGetUserId(out var userId))
        {
            return Result<PagedResult<NoteListItemDto>>.Forbidden(UnauthenticatedMessage);
        }

        var pageNumber = Math.Max(1, query.PageNumber);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filter = new NoteQueryFilter(
            UserId: userId,
            IsDeleted: false,
            IsArchived: query.IsArchived,
            SearchTerm: query.SearchTerm,
            CategoryId: query.CategoryId,
            Priority: query.Priority,
            SortBy: query.SortBy,
            PageNumber: pageNumber,
            PageSize: pageSize);

        var (notes, totalCount) = await _noteRepository.ListPagedAsync(filter, cancellationToken);
        var effectivePage = ResolveEffectivePage(pageNumber, pageSize, totalCount);

        var items = notes
            .Select(n => new NoteListItemDto(
                n.Id,
                n.Title,
                BuildPreview(n.Description),
                n.Priority,
                n.IsPinned,
                n.IsArchived,
                n.CreatedAtUtc,
                n.UpdatedAtUtc,
                MapCategories(n),
                n.Color,
                n.BackgroundPattern,
                n.Type,
                MapChecklistItems(n),
                IsOwner: true,
                OwnerDisplayName: null,
                CollaboratorCount: n.Collaborators.Count))
            .ToArray();

        return Result<PagedResult<NoteListItemDto>>.Success(
            new PagedResult<NoteListItemDto>(items, effectivePage, pageSize, totalCount));
    }

    public async Task<Result<PagedResult<NoteListItemDto>>> ListSharedAsync(
        ListSharedNotesQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!TryGetUserId(out var userId))
        {
            return Result<PagedResult<NoteListItemDto>>.Forbidden(UnauthenticatedMessage);
        }

        var pageNumber = Math.Max(1, query.PageNumber);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filter = new SharedNoteQueryFilter(
            UserId: userId,
            SearchTerm: query.SearchTerm,
            Priority: query.Priority,
            SortBy: query.SortBy,
            PageNumber: pageNumber,
            PageSize: pageSize);

        var (notes, totalCount) = await _noteRepository.ListSharedPagedAsync(filter, cancellationToken);
        var effectivePage = ResolveEffectivePage(pageNumber, pageSize, totalCount);

        var ownerIds = notes.Select(n => n.UserId).Distinct().ToArray();
        var ownersById = ownerIds.Length > 0
            ? await _userLookupService.GetByIdsAsync(ownerIds, cancellationToken)
            : new Dictionary<Guid, UserSummaryDto>();

        var items = notes
            .Select(n =>
            {
                var ownerName = ownersById.TryGetValue(n.UserId, out var owner)
                    ? owner.DisplayName
                    : "Proprietário";

                return new NoteListItemDto(
                    n.Id,
                    n.Title,
                    BuildPreview(n.Description),
                    n.Priority,
                    IsPinned: false,
                    n.IsArchived,
                    n.CreatedAtUtc,
                    n.UpdatedAtUtc,
                    Array.Empty<NoteCategoryBadgeDto>(),
                    n.Color,
                    n.BackgroundPattern,
                    n.Type,
                    MapChecklistItems(n),
                    IsOwner: false,
                    OwnerDisplayName: ownerName,
                    CollaboratorCount: n.Collaborators.Count);
            })
            .ToArray();

        return Result<PagedResult<NoteListItemDto>>.Success(
            new PagedResult<NoteListItemDto>(items, effectivePage, pageSize, totalCount));
    }

    public async Task<Result<int>> CountSharedAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result<int>.Forbidden(UnauthenticatedMessage);
        }

        var count = await _noteRepository.CountSharedWithUserAsync(userId, cancellationToken);
        return Result<int>.Success(count);
    }

    public async Task<Result<PagedResult<TrashNoteItemDto>>> ListTrashAsync(
        ListTrashQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!TryGetUserId(out var userId))
        {
            return Result<PagedResult<TrashNoteItemDto>>.Forbidden(UnauthenticatedMessage);
        }

        var pageNumber = Math.Max(1, query.PageNumber);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filter = new NoteQueryFilter(
            UserId: userId,
            IsDeleted: true,
            IsArchived: null,
            PageNumber: pageNumber,
            PageSize: pageSize);

        var (notes, totalCount) = await _noteRepository.ListPagedAsync(filter, cancellationToken);
        var effectivePage = ResolveEffectivePage(pageNumber, pageSize, totalCount);

        var items = notes
            .Select(MapTrashItem)
            .ToArray();

        return Result<PagedResult<TrashNoteItemDto>>.Success(
            new PagedResult<TrashNoteItemDto>(items, effectivePage, pageSize, totalCount));
    }

    public async Task<Result<NoteDetailsDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result<NoteDetailsDto>.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result<NoteDetailsDto>.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetAccessibleByIdAsync(
            id,
            userId,
            includeCategories: true,
            includeChecklistItems: true,
            includeCollaborators: true,
            asNoTracking: true,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result<NoteDetailsDto>.NotFound(NoteNotFoundMessage);
        }

        var isOwner = note.IsOwner(userId);
        var relatedUserIds = new HashSet<Guid> { note.UserId };
        foreach (var collaborator in note.Collaborators)
        {
            if (collaborator.UserId.HasValue)
            {
                relatedUserIds.Add(collaborator.UserId.Value);
            }
        }

        var usersById = await _userLookupService.GetByIdsAsync(relatedUserIds, cancellationToken);
        var ownerDisplayName = usersById.TryGetValue(note.UserId, out var ownerInfo)
            ? ownerInfo.DisplayName
            : "Proprietário";

        var collaborators = note.Collaborators
            .OrderBy(c => c.IsPending)
            .ThenBy(c => c.CreatedAtUtc)
            .Select(c =>
            {
                string? displayName = null;
                if (c.UserId.HasValue && usersById.TryGetValue(c.UserId.Value, out var collabUser))
                {
                    displayName = collabUser.DisplayName;
                }

                return new NoteCollaboratorDto(
                    c.Id,
                    c.UserId,
                    isOwner ? c.Email : (c.IsPending ? MaskEmail(c.Email) : string.Empty),
                    displayName,
                    c.IsPending,
                    c.CreatedAtUtc);
            })
            .ToArray();

        return Result<NoteDetailsDto>.Success(new NoteDetailsDto(
            note.Id,
            note.Title,
            note.Description,
            note.Priority,
            IsPinned: isOwner && note.IsPinned,
            note.IsArchived,
            note.CreatedAtUtc,
            note.UpdatedAtUtc,
            isOwner ? MapCategories(note) : Array.Empty<NoteCategoryBadgeDto>(),
            note.Color,
            note.BackgroundPattern,
            note.Type,
            MapChecklistItems(note),
            IsOwner: isOwner,
            OwnerDisplayName: ownerDisplayName,
            Collaborators: collaborators));
    }

    public async Task<Result<TrashNoteItemDto>> GetTrashItemByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result<TrashNoteItemDto>.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result<TrashNoteItemDto>.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: true,
            includeDeleted: true,
            asNoTracking: true,
            includeChecklistItems: true,
            cancellationToken: cancellationToken);

        if (note is null || !note.IsDeleted)
        {
            return Result<TrashNoteItemDto>.NotFound(NoteNotFoundMessage);
        }

        return Result<TrashNoteItemDto>.Success(MapTrashItem(note));
    }

    public async Task<Result<Guid>> CreateAsync(CreateNoteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetUserId(out var userId))
        {
            return Result<Guid>.Forbidden(UnauthenticatedMessage);
        }

        var validation = await _createValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<Guid>.ValidationFailure(validation.Errors.Select(e => e.ErrorMessage));
        }

        var categoryIds = NormalizeCategoryIds(request.CategoryIds);
        if (!await ValidateOwnedCategoriesAsync(categoryIds, userId, cancellationToken))
        {
            return Result<Guid>.ValidationFailure(new[] { InvalidCategoriesMessage });
        }

        var now = _dateTimeProvider.UtcNow;
        var description = request.Type == NoteType.Checklist ? null : request.Description;
        var note = new Note(
            userId,
            request.Title,
            description,
            request.Priority,
            now,
            request.Color,
            request.BackgroundPattern,
            request.Type);

        if (request.Type == NoteType.Checklist && request.ChecklistItems is not null)
        {
            note.ReplaceChecklistItems(
                request.ChecklistItems
                    .Where(i => i is not null)
                    .Select(i => (i.Text, i.IsChecked)),
                now);
        }

        if (categoryIds.Length > 0)
        {
            note.UpdateCategories(categoryIds, now);
        }

        await _noteRepository.AddAsync(note, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<Guid>.Success(note.Id);
    }

    public async Task<Result> UpdateAsync(UpdateNoteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (request.Id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var validation = await _updateValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result.ValidationFailure(validation.Errors.Select(e => e.ErrorMessage));
        }

        var note = await _noteRepository.GetAccessibleByIdAsync(
            request.Id,
            userId,
            includeCategories: true,
            includeChecklistItems: true,
            includeCollaborators: true,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var isOwner = note.IsOwner(userId);
        Guid[] categoryIds = Array.Empty<Guid>();
        if (isOwner)
        {
            categoryIds = NormalizeCategoryIds(request.CategoryIds);
            if (!await ValidateOwnedCategoriesAsync(categoryIds, userId, cancellationToken))
            {
                return Result.ValidationFailure(new[] { InvalidCategoriesMessage });
            }
        }

        var now = _dateTimeProvider.UtcNow;
        var description = request.Type == NoteType.Checklist ? null : request.Description;
        note.UpdateDetails(request.Title, description, request.Priority, now);
        note.UpdateType(request.Type, now);
        if (request.Type == NoteType.Checklist)
        {
            note.ReplaceChecklistItems(
                (request.ChecklistItems ?? Array.Empty<ChecklistItemInput>())
                    .Where(i => i is not null)
                    .Select(i => (i.Text, i.IsChecked)),
                now);
        }

        note.UpdateAppearance(request.Color, request.BackgroundPattern, now);
        if (isOwner)
        {
            note.UpdateCategories(categoryIds, now);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public async Task<Result> UpdateAppearanceAsync(
        Guid id,
        NoteColor color,
        NoteBackgroundPattern backgroundPattern,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        if (!Enum.IsDefined(color))
        {
            return Result.ValidationFailure(new[] { "Selecione uma cor válida." });
        }

        if (!Enum.IsDefined(backgroundPattern))
        {
            return Result.ValidationFailure(new[] { "Selecione um padrão de fundo válido." });
        }

        var note = await _noteRepository.GetAccessibleByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeChecklistItems: false,
            includeCollaborators: false,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        note.UpdateAppearance(color, backgroundPattern, _dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ReorderAsync(ReorderNotesRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        var validation = await _reorderValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result.ValidationFailure(validation.Errors.Select(e => e.ErrorMessage));
        }

        var groupNotes = await _noteRepository.ListGroupForReorderAsync(
            userId,
            request.IsArchivedView,
            request.IsPinnedGroup,
            cancellationToken);

        var groupById = groupNotes.ToDictionary(n => n.Id);
        if (request.OrderedNoteIds.Any(id => !groupById.ContainsKey(id)))
        {
            var ownedNotes = await _noteRepository.GetByIdsAsync(
                request.OrderedNoteIds,
                userId,
                includeDeleted: false,
                cancellationToken);

            if (ownedNotes.Count != request.OrderedNoteIds.Count)
            {
                return Result.NotFound("Uma ou mais notas informadas não foram encontradas.");
            }

            foreach (var note in ownedNotes)
            {
                if (note.IsArchived != request.IsArchivedView)
                {
                    return Result.ValidationFailure(new[] { "Não é possível misturar notas ativas e arquivadas na mesma ordenação." });
                }

                if (!request.IsArchivedView && note.IsPinned != request.IsPinnedGroup)
                {
                    return Result.ValidationFailure(new[] { "Não é possível misturar notas fixadas e não fixadas na mesma ordenação." });
                }
            }

            return Result.NotFound("Uma ou mais notas informadas não foram encontradas.");
        }

        // Preserve exact relative slots for the reordered subset across paginated/filtered views,
        // then normalize SortOrder sequentially (1..N) across the entire group to prevent collisions.
        var requestedSet = request.OrderedNoteIds.ToHashSet();
        var targetSlots = new List<int>(request.OrderedNoteIds.Count);
        for (var i = 0; i < groupNotes.Count; i++)
        {
            if (requestedSet.Contains(groupNotes[i].Id))
            {
                targetSlots.Add(i);
            }
        }

        var finalSequence = groupNotes.ToArray();
        for (var i = 0; i < targetSlots.Count; i++)
        {
            finalSequence[targetSlots[i]] = groupById[request.OrderedNoteIds[i]];
        }

        var hasChanges = false;
        for (var i = 0; i < finalSequence.Length; i++)
        {
            var desiredOrder = i + 1;
            if (finalSequence[i].SortOrder != desiredOrder)
            {
                finalSequence[i].UpdateSortOrder(desiredOrder);
                hasChanges = true;
            }
        }

        if (hasChanges)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result<bool>> ToggleChecklistItemAsync(
        Guid noteId,
        Guid itemId,
        bool isChecked,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result<bool>.Forbidden(UnauthenticatedMessage);
        }

        if (noteId == Guid.Empty || itemId == Guid.Empty)
        {
            return Result<bool>.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetAccessibleByIdAsync(
            noteId,
            userId,
            includeCategories: false,
            includeChecklistItems: true,
            includeCollaborators: false,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result<bool>.NotFound(NoteNotFoundMessage);
        }

        if (note.Type != NoteType.Checklist)
        {
            return Result<bool>.ValidationFailure(new[] { "Esta nota não é uma lista." });
        }

        var toggled = note.ToggleChecklistItem(itemId, isChecked, _dateTimeProvider.UtcNow);
        if (!toggled)
        {
            return Result<bool>.NotFound("Item da lista não encontrado.");
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(isChecked);
    }

    public async Task<Result> PinAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeDeleted: false,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        if (note.IsArchived)
        {
            return Result.ValidationFailure(new[] { "Não é possível fixar uma nota arquivada." });
        }

        note.Pin(_dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> UnpinAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeDeleted: false,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        note.Unpin(_dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ArchiveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeDeleted: false,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        note.Archive(_dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> UnarchiveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeDeleted: false,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        note.Unarchive(_dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> MoveToTrashAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeDeleted: false,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        note.MoveToTrash(_dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> RestoreAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeDeleted: true,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null || !note.IsDeleted)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        note.Restore(_dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> DeletePermanentlyAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result.Forbidden(UnauthenticatedMessage);
        }

        if (id == Guid.Empty)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        var note = await _noteRepository.GetByIdAsync(
            id,
            userId,
            includeCategories: false,
            includeDeleted: true,
            asNoTracking: false,
            cancellationToken: cancellationToken);

        if (note is null || !note.IsDeleted)
        {
            return Result.NotFound(NoteNotFoundMessage);
        }

        _noteRepository.Remove(note);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<int>> EmptyTrashAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Result<int>.Forbidden(UnauthenticatedMessage);
        }

        var deletedNotes = await _noteRepository.ListDeletedByUserAsync(userId, cancellationToken);
        if (deletedNotes.Count == 0)
        {
            return Result<int>.Success(0);
        }

        _noteRepository.RemoveRange(deletedNotes);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<int>.Success(deletedNotes.Count);
    }

    private async Task<bool> ValidateOwnedCategoriesAsync(
        Guid[] categoryIds,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (categoryIds.Length == 0)
        {
            return true;
        }

        var ownedCategories = await _categoryRepository.GetByIdsAsync(categoryIds, userId, cancellationToken);
        return ownedCategories.Count == categoryIds.Length;
    }

    private static Guid[] NormalizeCategoryIds(IReadOnlyCollection<Guid>? categoryIds)
    {
        if (categoryIds is null || categoryIds.Count == 0)
        {
            return Array.Empty<Guid>();
        }

        return categoryIds.Distinct().ToArray();
    }

    private static IReadOnlyList<NoteCategoryBadgeDto> MapCategories(Note note)
    {
        return note.NoteCategories
            .Where(nc => nc.Category is not null)
            .OrderBy(nc => nc.Category.Title)
            .Select(nc => new NoteCategoryBadgeDto(nc.CategoryId, nc.Category.Title))
            .ToArray();
    }

    private static IReadOnlyList<NoteChecklistItemDto> MapChecklistItems(Note note)
    {
        if (note.ChecklistItems.Count == 0)
        {
            return Array.Empty<NoteChecklistItemDto>();
        }

        return note.ChecklistItems
            .OrderBy(i => i.IsChecked)
            .ThenBy(i => i.SortOrder)
            .Select(i => new NoteChecklistItemDto(i.Id, i.Text, i.IsChecked, i.SortOrder))
            .ToArray();
    }

    private static TrashNoteItemDto MapTrashItem(Note note)
    {
        return new TrashNoteItemDto(
            note.Id,
            note.Title,
            BuildPreview(note.Description),
            note.Priority,
            note.DeletedAtUtc ?? note.UpdatedAtUtc,
            note.UpdatedAtUtc,
            MapCategories(note),
            note.Color,
            note.BackgroundPattern,
            note.Type,
            MapChecklistItems(note));
    }

    private static string MaskEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return string.Empty;
        }

        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex >= trimmed.Length - 1)
        {
            return "***";
        }

        var localPart = trimmed[..atIndex];
        var domainPart = trimmed[(atIndex + 1)..];
        var visibleChars = Math.Min(3, Math.Max(1, localPart.Length - 1));
        var maskedLocal = localPart.Length == 1
            ? "*"
            : string.Concat(localPart[..visibleChars], new string('*', Math.Max(3, localPart.Length - visibleChars)));

        return $"{maskedLocal}@{domainPart}";
    }

    private static int ResolveEffectivePage(int requestedPage, int pageSize, int totalCount)
    {
        if (totalCount <= 0)
        {
            return 1;
        }

        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        return Math.Min(requestedPage, totalPages);
    }

    private static string? BuildPreview(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        return description.Length <= DescriptionPreviewMaxLength
            ? description
            : string.Concat(description.AsSpan(0, DescriptionPreviewMaxLength).TrimEnd(), "...");
    }

    private bool TryGetUserId(out Guid userId)
    {
        if (_currentUserService.IsAuthenticated &&
            _currentUserService.UserId is Guid authenticatedUserId &&
            authenticatedUserId != Guid.Empty)
        {
            userId = authenticatedUserId;
            return true;
        }

        userId = Guid.Empty;
        return false;
    }
}
