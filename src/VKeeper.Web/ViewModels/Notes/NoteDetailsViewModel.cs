using VKeeper.Aplicacao.Notas.Colaboradores;
using VKeeper.Aplicacao.Notas.ListarNotas;
using VKeeper.Dominio.Enums;

namespace VKeeper.Web.ViewModels.Notes;

public sealed class NoteDetailsViewModel
{
    public Guid Id { get; init; }

    public string Title { get; init; } = string.Empty;

    public string? Description { get; init; }

    public NoteType Type { get; init; } = NoteType.Text;

    public NotePriority Priority { get; init; }

    public NoteColor Color { get; init; } = NoteColor.Default;

    public NoteBackgroundPattern BackgroundPattern { get; init; } = NoteBackgroundPattern.None;

    public bool IsPinned { get; init; }

    public bool IsArchived { get; init; }

    public bool IsOwner { get; init; } = true;

    public string? OwnerDisplayName { get; init; }

    public DateTime CreatedAtUtc { get; init; }

    public DateTime UpdatedAtUtc { get; init; }

    public IReadOnlyList<NoteCategoryBadgeDto> Categories { get; init; } =
        Array.Empty<NoteCategoryBadgeDto>();

    public IReadOnlyList<NoteChecklistItemDto> ChecklistItems { get; init; } =
        Array.Empty<NoteChecklistItemDto>();

    public IReadOnlyList<NoteCollaboratorDto> Collaborators { get; init; } =
        Array.Empty<NoteCollaboratorDto>();
}
