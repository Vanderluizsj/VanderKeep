using VKeeper.Dominio.Comum;
using VKeeper.Dominio.Excecoes;

namespace VKeeper.Dominio.Entidades;

public sealed class NoteChecklistItem : BaseEntity
{
    public const int MaxTextLength = 250;

    private NoteChecklistItem()
    {
    }

    public NoteChecklistItem(
        Guid noteId,
        string text,
        bool isChecked,
        int sortOrder,
        DateTime utcNow)
    {
        if (noteId == Guid.Empty)
        {
            throw new DomainException("Checklist item note identifier cannot be empty.");
        }

        if (sortOrder < 0)
        {
            throw new DomainException("Checklist item sort order cannot be negative.");
        }

        NoteId = noteId;
        Text = NormalizeAndValidateText(text);
        IsChecked = isChecked;
        SortOrder = sortOrder;
        SetCreatedAudit(utcNow);
    }

    public Guid NoteId { get; private set; }

    public string Text { get; private set; } = string.Empty;

    public bool IsChecked { get; private set; }

    public int SortOrder { get; private set; }

    public void SetChecked(bool isChecked, DateTime utcNow)
    {
        if (IsChecked == isChecked)
        {
            return;
        }

        IsChecked = isChecked;
        SetUpdatedAudit(utcNow);
    }

    public void Update(string text, bool isChecked, int sortOrder, DateTime utcNow)
    {
        if (sortOrder < 0)
        {
            throw new DomainException("Checklist item sort order cannot be negative.");
        }

        var normalizedText = NormalizeAndValidateText(text);
        if (Text == normalizedText && IsChecked == isChecked && SortOrder == sortOrder)
        {
            return;
        }

        Text = normalizedText;
        IsChecked = isChecked;
        SortOrder = sortOrder;
        SetUpdatedAudit(utcNow);
    }

    private static string NormalizeAndValidateText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("Checklist item text is required.");
        }

        var trimmed = text.Trim();
        if (trimmed.Length > MaxTextLength)
        {
            throw new DomainException($"Checklist item text cannot exceed {MaxTextLength} characters.");
        }

        return trimmed;
    }
}
