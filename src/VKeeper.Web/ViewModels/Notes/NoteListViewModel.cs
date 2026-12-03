using System.ComponentModel.DataAnnotations;
using VKeeper.Aplicacao.Categorias.ListarCategorias;
using VKeeper.Aplicacao.Comum;
using VKeeper.Aplicacao.Notas.ListarNotas;
using VKeeper.Dominio.Enums;

namespace VKeeper.Web.ViewModels.Notes;

public sealed class NoteFilterViewModel
{
    public string? SearchTerm { get; set; }

    public Guid? CategoryId { get; set; }

    public NotePriority? Priority { get; set; }

    public NoteSortBy SortBy { get; set; } = NoteSortBy.ManualOrder;

    public NoteSortBy DefaultSortBy { get; set; } = NoteSortBy.ManualOrder;

    public int Page { get; set; } = 1;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchTerm) ||
        CategoryId.HasValue ||
        Priority.HasValue ||
        SortBy != DefaultSortBy;
}

public sealed class NoteListViewModel
{
    public bool IsArchivedView { get; init; }

    public bool IsSharedView { get; init; }

    public NoteFilterViewModel Filter { get; init; } = new();

    public PagedResult<NoteListItemDto> Notes { get; init; } =
        new(Array.Empty<NoteListItemDto>(), 1, 12, 0);

    public IReadOnlyList<NoteListItemDto> SharedNotes { get; init; } =
        Array.Empty<NoteListItemDto>();

    public int SharedNotesTotalCount { get; init; }

    public IReadOnlyList<CategoryListItemDto> AvailableCategories { get; init; } =
        Array.Empty<CategoryListItemDto>();
}

public sealed class ReorderNotesViewModel
{
    [Required]
    public List<Guid> OrderedNoteIds { get; set; } = [];

    public bool IsPinnedGroup { get; set; }

    public bool IsArchivedView { get; set; }
}
