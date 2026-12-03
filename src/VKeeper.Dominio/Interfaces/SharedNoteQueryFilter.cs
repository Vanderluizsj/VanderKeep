using VKeeper.Dominio.Enums;

namespace VKeeper.Dominio.Interfaces;

public sealed record SharedNoteQueryFilter(
    Guid UserId,
    string? SearchTerm = null,
    NotePriority? Priority = null,
    NoteSortBy SortBy = NoteSortBy.UpdatedAtDesc,
    int PageNumber = 1,
    int PageSize = 12);
