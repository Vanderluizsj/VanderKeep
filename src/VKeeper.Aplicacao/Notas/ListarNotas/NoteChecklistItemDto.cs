namespace VKeeper.Aplicacao.Notas.ListarNotas;

public sealed record NoteChecklistItemDto(
    Guid Id,
    string Text,
    bool IsChecked,
    int SortOrder);
