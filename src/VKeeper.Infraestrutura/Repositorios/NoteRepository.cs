using Microsoft.EntityFrameworkCore;
using VKeeper.Dominio.Entidades;
using VKeeper.Dominio.Enums;
using VKeeper.Dominio.Interfaces;
using VKeeper.Infraestrutura.Persistencia;

namespace VKeeper.Infraestrutura.Repositorios;

public sealed class NoteRepository : INoteRepository
{
    private readonly VKeeperDbContext _dbContext;

    public NoteRepository(VKeeperDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Note?> GetByIdAsync(
        Guid id,
        Guid userId,
        bool includeCategories = true,
        bool includeDeleted = false,
        bool asNoTracking = false,
        bool includeChecklistItems = false,
        bool includeCollaborators = false,
        CancellationToken cancellationToken = default)
    {
        var query = BuildNoteIncludeQuery(asNoTracking, includeCategories, includeChecklistItems, includeCollaborators)
            .Where(n => n.Id == id && n.UserId == userId);

        if (!includeDeleted)
        {
            query = query.Where(n => !n.IsDeleted);
        }

        return query.FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Note?> GetAccessibleByIdAsync(
        Guid id,
        Guid userId,
        bool includeCategories = true,
        bool includeChecklistItems = false,
        bool includeCollaborators = false,
        bool asNoTracking = false,
        CancellationToken cancellationToken = default)
    {
        return BuildNoteIncludeQuery(asNoTracking, includeCategories, includeChecklistItems, includeCollaborators)
            .Where(n => n.Id == id && !n.IsDeleted &&
                (n.UserId == userId || n.Collaborators.Any(c => c.UserId == userId)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Note>> GetByIdsAsync(
        IReadOnlyCollection<Guid> ids,
        Guid userId,
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return Array.Empty<Note>();
        }

        IQueryable<Note> query = _dbContext.Notes
            .Where(n => n.UserId == userId && ids.Contains(n.Id));

        if (!includeDeleted)
        {
            query = query.Where(n => !n.IsDeleted);
        }

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Note>> ListGroupForReorderAsync(
        Guid userId,
        bool isArchived,
        bool isPinned,
        CancellationToken cancellationToken = default)
    {
        IQueryable<Note> query = _dbContext.Notes
            .Where(n => n.UserId == userId && !n.IsDeleted && n.IsArchived == isArchived);

        if (!isArchived)
        {
            query = query.Where(n => n.IsPinned == isPinned);
        }

        return await query
            .OrderBy(n => n.SortOrder)
            .ThenByDescending(n => n.UpdatedAtUtc)
            .ThenByDescending(n => n.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<Note> Items, int TotalCount)> ListPagedAsync(
        NoteQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var pageNumber = Math.Max(1, filter.PageNumber);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        IQueryable<Note> query = _dbContext.Notes
            .AsNoTracking()
            .Where(n => n.UserId == filter.UserId && n.IsDeleted == filter.IsDeleted);

        if (!filter.IsDeleted && filter.IsArchived.HasValue)
        {
            query = query.Where(n => n.IsArchived == filter.IsArchived.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
        {
            var term = filter.SearchTerm.Trim();
            query = query.Where(n =>
                n.Title.Contains(term) ||
                (n.Description != null && n.Description.Contains(term)) ||
                n.ChecklistItems.Any(ci => ci.Text.Contains(term)));
        }

        if (filter.CategoryId.HasValue)
        {
            var categoryId = filter.CategoryId.Value;
            query = query.Where(n => n.NoteCategories.Any(nc => nc.CategoryId == categoryId));
        }

        if (filter.Priority.HasValue)
        {
            var priority = filter.Priority.Value;
            query = query.Where(n => n.Priority == priority);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return (Array.Empty<Note>(), 0);
        }

        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        var effectivePage = Math.Min(pageNumber, totalPages);

        IOrderedQueryable<Note> orderedQuery = ApplyOrdering(query, filter);

        IQueryable<Note> pageQuery = orderedQuery
            .Skip((effectivePage - 1) * pageSize)
            .Take(pageSize)
            .Include(n => n.NoteCategories)
            .ThenInclude(nc => nc.Category)
            .Include(n => n.ChecklistItems);

        if (!filter.IsDeleted)
        {
            pageQuery = pageQuery.Include(n => n.Collaborators);
        }

        var items = await pageQuery
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<(IReadOnlyList<Note> Items, int TotalCount)> ListSharedPagedAsync(
        SharedNoteQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var pageNumber = Math.Max(1, filter.PageNumber);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        IQueryable<Note> query = _dbContext.Notes
            .AsNoTracking()
            .Where(n => !n.IsDeleted &&
                n.UserId != filter.UserId &&
                n.Collaborators.Any(c => c.UserId == filter.UserId));

        if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
        {
            var term = filter.SearchTerm.Trim();
            query = query.Where(n =>
                n.Title.Contains(term) ||
                (n.Description != null && n.Description.Contains(term)) ||
                n.ChecklistItems.Any(ci => ci.Text.Contains(term)));
        }

        if (filter.Priority.HasValue)
        {
            var priority = filter.Priority.Value;
            query = query.Where(n => n.Priority == priority);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return (Array.Empty<Note>(), 0);
        }

        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        var effectivePage = Math.Min(pageNumber, totalPages);

        IOrderedQueryable<Note> orderedQuery = filter.SortBy switch
        {
            NoteSortBy.CreatedAtDesc => query.OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id),
            NoteSortBy.PriorityDesc => query.OrderByDescending(n => n.Priority).ThenByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id),
            NoteSortBy.TitleAsc => query.OrderBy(n => n.Title).ThenByDescending(n => n.Id),
            _ => query.OrderByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id)
        };

        var items = await orderedQuery
            .Skip((effectivePage - 1) * pageSize)
            .Take(pageSize)
            .Include(n => n.ChecklistItems)
            .Include(n => n.Collaborators)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public Task<int> CountSharedWithUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Notes
            .AsNoTracking()
            .CountAsync(
                n => !n.IsDeleted &&
                    n.UserId != userId &&
                    n.Collaborators.Any(c => c.UserId == userId),
                cancellationToken);
    }

    public async Task<NoteCollaborator?> GetCollaboratorByTokenAsync(
        string invitationToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(invitationToken))
        {
            return null;
        }

        var normalizedToken = invitationToken.Trim();
        var collaborator = await _dbContext.NoteCollaborators
            .Include(c => c.Note)
            .FirstOrDefaultAsync(
                c => c.InvitationToken == normalizedToken && !c.Note.IsDeleted,
                cancellationToken);

        // Enforce strict case-sensitive match for Base64Url tokens regardless of SQL Server CI collation.
        if (collaborator is null || !string.Equals(collaborator.InvitationToken, normalizedToken, StringComparison.Ordinal))
        {
            return null;
        }

        return collaborator;
    }

    public async Task<IReadOnlyList<NoteCollaborator>> ListPendingCollaborationsByEmailAsync(
        string normalizedEmail,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return Array.Empty<NoteCollaborator>();
        }

        return await _dbContext.NoteCollaborators
            .Include(c => c.Note)
            .Where(c => c.UserId == null && c.NormalizedEmail == normalizedEmail)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Note>> ListDeletedByUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Notes
            .Where(n => n.UserId == userId && n.IsDeleted)
            .ToListAsync(cancellationToken);
    }

    public Task AddAsync(Note note, CancellationToken cancellationToken = default)
    {
        return _dbContext.Notes.AddAsync(note, cancellationToken).AsTask();
    }

    public void Remove(Note note)
    {
        _dbContext.Notes.Remove(note);
    }

    public void RemoveRange(IEnumerable<Note> notes)
    {
        _dbContext.Notes.RemoveRange(notes);
    }

    private IQueryable<Note> BuildNoteIncludeQuery(
        bool asNoTracking,
        bool includeCategories,
        bool includeChecklistItems,
        bool includeCollaborators)
    {
        IQueryable<Note> query = _dbContext.Notes;

        if (asNoTracking)
        {
            query = query.AsNoTracking();
        }

        var includeCount = 0;

        if (includeCategories)
        {
            query = query
                .Include(n => n.NoteCategories)
                .ThenInclude(nc => nc.Category);
            includeCount++;
        }

        if (includeChecklistItems)
        {
            query = query.Include(n => n.ChecklistItems);
            includeCount++;
        }

        if (includeCollaborators)
        {
            query = query.Include(n => n.Collaborators);
            includeCount++;
        }

        if (includeCount >= 2)
        {
            query = query.AsSplitQuery();
        }

        return query;
    }

    private static IOrderedQueryable<Note> ApplyOrdering(IQueryable<Note> query, NoteQueryFilter filter)
    {
        if (filter.IsDeleted)
        {
            return query
                .OrderByDescending(n => n.DeletedAtUtc)
                .ThenByDescending(n => n.UpdatedAtUtc)
                .ThenByDescending(n => n.Id);
        }

        var prioritizePinned = filter.IsArchived == false;
        if (prioritizePinned)
        {
            var pinnedFirst = query.OrderByDescending(n => n.IsPinned);
            return filter.SortBy switch
            {
                NoteSortBy.ManualOrder => pinnedFirst.ThenBy(n => n.SortOrder).ThenByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id),
                NoteSortBy.CreatedAtDesc => pinnedFirst.ThenByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id),
                NoteSortBy.PriorityDesc => pinnedFirst.ThenByDescending(n => n.Priority).ThenByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id),
                NoteSortBy.TitleAsc => pinnedFirst.ThenBy(n => n.Title).ThenByDescending(n => n.Id),
                _ => pinnedFirst.ThenByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id)
            };
        }

        return filter.SortBy switch
        {
            NoteSortBy.ManualOrder => query.OrderBy(n => n.SortOrder).ThenByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id),
            NoteSortBy.CreatedAtDesc => query.OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id),
            NoteSortBy.PriorityDesc => query.OrderByDescending(n => n.Priority).ThenByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id),
            NoteSortBy.TitleAsc => query.OrderBy(n => n.Title).ThenByDescending(n => n.Id),
            _ => query.OrderByDescending(n => n.UpdatedAtUtc).ThenByDescending(n => n.Id)
        };
    }
}
