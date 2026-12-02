using VKeeper.Dominio.Enums;

namespace VKeeper.Web.Servicos;

public static class NoteAppearanceDisplay
{
    public static string GetColorLabel(NoteColor color) => color switch
    {
        NoteColor.Default => "Padrão",
        NoteColor.Coral => "Coral",
        NoteColor.Peach => "Pêssego",
        NoteColor.Sand => "Areia",
        NoteColor.Mint => "Menta",
        NoteColor.Sage => "Sálvia",
        NoteColor.Sky => "Céu",
        NoteColor.Lavender => "Lavanda",
        NoteColor.Blossom => "Rosa",
        NoteColor.Mist => "Névoa",
        _ => "Padrão"
    };

    public static string GetColorClass(NoteColor color) => color switch
    {
        NoteColor.Coral => "note-color-coral",
        NoteColor.Peach => "note-color-peach",
        NoteColor.Sand => "note-color-sand",
        NoteColor.Mint => "note-color-mint",
        NoteColor.Sage => "note-color-sage",
        NoteColor.Sky => "note-color-sky",
        NoteColor.Lavender => "note-color-lavender",
        NoteColor.Blossom => "note-color-blossom",
        NoteColor.Mist => "note-color-mist",
        _ => "note-color-default"
    };

    public static string GetPatternLabel(NoteBackgroundPattern pattern) => pattern switch
    {
        NoteBackgroundPattern.None => "Sem padrão",
        NoteBackgroundPattern.Dots => "Pontilhado",
        NoteBackgroundPattern.Grid => "Quadriculado",
        NoteBackgroundPattern.Lines => "Pautado",
        NoteBackgroundPattern.Diagonal => "Diagonal",
        NoteBackgroundPattern.Waves => "Ondas",
        _ => "Sem padrão"
    };

    public static string GetPatternClass(NoteBackgroundPattern pattern) => pattern switch
    {
        NoteBackgroundPattern.Dots => "note-pattern-dots",
        NoteBackgroundPattern.Grid => "note-pattern-grid",
        NoteBackgroundPattern.Lines => "note-pattern-lines",
        NoteBackgroundPattern.Diagonal => "note-pattern-diagonal",
        NoteBackgroundPattern.Waves => "note-pattern-waves",
        _ => "note-pattern-none"
    };

    public static string GetSurfaceClasses(NoteColor color, NoteBackgroundPattern pattern)
    {
        return $"{GetColorClass(color)} {GetPatternClass(pattern)}";
    }
}
