namespace VKeeper.Aplicacao.Notas.ReordenarNotas;

public sealed record ReorderNotesRequest(
    IReadOnlyList<Guid> OrderedNoteIds,
    bool IsPinnedGroup,
    bool IsArchivedView = false);
