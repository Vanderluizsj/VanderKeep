using VKeeper.Dominio.Entidades;

namespace VKeeper.Dominio.Interfaces;

public interface INoteRepository
{
    Task<Note?> GetByIdAsync(
        Guid id,
        Guid userId,
        bool includeCategories = true,
        bool includeDeleted = false,
        bool asNoTracking = false,
        bool includeChecklistItems = false,
        bool includeCollaborators = false,
        CancellationToken cancellationToken = default);

    Task<Note?> GetAccessibleByIdAsync(
        Guid id,
        Guid userId,
        bool includeCategories = true,
        bool includeChecklistItems = false,
        bool includeCollaborators = false,
        bool asNoTracking = false,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Note>> GetByIdsAsync(
        IReadOnlyCollection<Guid> ids,
        Guid userId,
        bool includeDeleted = false,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Note>> ListGroupForReorderAsync(
        Guid userId,
        bool isArchived,
        bool isPinned,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Note> Items, int TotalCount)> ListPagedAsync(
        NoteQueryFilter filter,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Note> Items, int TotalCount)> ListSharedPagedAsync(
        SharedNoteQueryFilter filter,
        CancellationToken cancellationToken = default);

    Task<int> CountSharedWithUserAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<NoteCollaborator?> GetCollaboratorByTokenAsync(
        string invitationToken,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NoteCollaborator>> ListPendingCollaborationsByEmailAsync(
        string normalizedEmail,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Note>> ListDeletedByUserAsync(Guid userId, CancellationToken cancellationToken = default);

    Task AddAsync(Note note, CancellationToken cancellationToken = default);

    void Remove(Note note);

    void RemoveRange(IEnumerable<Note> notes);
}
