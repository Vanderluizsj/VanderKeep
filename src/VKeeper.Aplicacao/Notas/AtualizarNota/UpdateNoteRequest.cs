using VKeeper.Aplicacao.Notas.CriarNota;
using VKeeper.Dominio.Enums;

namespace VKeeper.Aplicacao.Notas.AtualizarNota;

public sealed record UpdateNoteRequest(
    Guid Id,
    string Title,
    string? Description,
    NotePriority Priority,
    IReadOnlyCollection<Guid>? CategoryIds,
    NoteColor Color = NoteColor.Default,
    NoteBackgroundPattern BackgroundPattern = NoteBackgroundPattern.None,
    NoteType Type = NoteType.Text,
    IReadOnlyList<ChecklistItemInput>? ChecklistItems = null);
