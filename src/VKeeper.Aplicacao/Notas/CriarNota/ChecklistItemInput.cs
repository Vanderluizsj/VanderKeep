namespace VKeeper.Aplicacao.Notas.CriarNota;

public sealed record ChecklistItemInput(
    string Text,
    bool IsChecked = false);
