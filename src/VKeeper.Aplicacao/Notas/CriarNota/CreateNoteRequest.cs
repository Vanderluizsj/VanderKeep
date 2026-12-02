using VKeeper.Dominio.Enums;

namespace VKeeper.Aplicacao.Notas.CriarNota;

public sealed record CreateNoteRequest(
    string Title,
    string? Description,
    NotePriority Priority,
    IReadOnlyCollection<Guid>? CategoryIds,
    NoteColor Color = NoteColor.Default,
    NoteBackgroundPattern BackgroundPattern = NoteBackgroundPattern.None,
    NoteType Type = NoteType.Text,
    IReadOnlyList<ChecklistItemInput>? ChecklistItems = null);
