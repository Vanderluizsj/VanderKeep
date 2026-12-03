using VKeeper.Dominio.Comum;
using VKeeper.Dominio.Enums;
using VKeeper.Dominio.Excecoes;

namespace VKeeper.Dominio.Entidades;

public sealed class Note : BaseEntity
{
    public const int MaxTitleLength = 150;
    public const int MaxDescriptionLength = 5000;
    public const int MaxChecklistItems = 100;
    public const int MaxCollaborators = 20;

    private readonly List<NoteCategory> _noteCategories = [];
    private readonly List<NoteChecklistItem> _checklistItems = [];
    private readonly List<NoteCollaborator> _collaborators = [];

    private Note()
    {
    }

    public Note(
        Guid userId,
        string title,
        string? description,
        NotePriority priority,
        DateTime utcNow,
        NoteColor color = NoteColor.Default,
        NoteBackgroundPattern backgroundPattern = NoteBackgroundPattern.None,
        NoteType type = NoteType.Text)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("Note owner identifier cannot be empty.");
        }

        if (!Enum.IsDefined(type))
        {
            throw new DomainException("Invalid note type.");
        }

        UserId = userId;
        Type = type;
        ApplyDetails(title, description, priority);
        ApplyAppearance(color, backgroundPattern);
        IsPinned = false;
        IsArchived = false;
        IsDeleted = false;
        DeletedAtUtc = null;
        SetCreatedAudit(utcNow);
    }

    public Guid UserId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public NoteType Type { get; private set; } = NoteType.Text;

    public NotePriority Priority { get; private set; } = NotePriority.Medium;

    public NoteColor Color { get; private set; } = NoteColor.Default;

    public NoteBackgroundPattern BackgroundPattern { get; private set; } = NoteBackgroundPattern.None;

    public int SortOrder { get; private set; }

    public bool IsPinned { get; private set; }

    public bool IsArchived { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTime? DeletedAtUtc { get; private set; }

    public IReadOnlyCollection<NoteCategory> NoteCategories => _noteCategories.AsReadOnly();

    public IReadOnlyCollection<NoteChecklistItem> ChecklistItems => _checklistItems.AsReadOnly();

    public IReadOnlyCollection<NoteCollaborator> Collaborators => _collaborators.AsReadOnly();

    public bool IsOwner(Guid userId) => userId != Guid.Empty && UserId == userId;

    public bool IsCollaborator(Guid userId) => userId != Guid.Empty && _collaborators.Any(c => c.UserId == userId);

    public bool CanAccess(Guid userId) => !IsDeleted && (IsOwner(userId) || IsCollaborator(userId));

    public NoteCollaborator AddCollaborator(
        string email,
        Guid? existingUserId,
        Guid invitedByUserId,
        DateTime utcNow)
    {
        EnsureNotDeleted("Cannot add collaborators to a note in the trash.");

        if (invitedByUserId != UserId)
        {
            throw new DomainException("Only the note owner can add collaborators.");
        }

        if (existingUserId.HasValue && existingUserId.Value == UserId)
        {
            throw new DomainException("Note owner cannot be added as a collaborator.");
        }

        if (_collaborators.Count >= MaxCollaborators)
        {
            throw new DomainException($"A note cannot have more than {MaxCollaborators} collaborators.");
        }

        var normalizedEmail = NoteCollaborator.NormalizeEmail(email);
        if (_collaborators.Any(c => c.NormalizedEmail == normalizedEmail))
        {
            throw new DomainException("This email is already a collaborator on this note.");
        }

        var collaborator = new NoteCollaborator(Id, email, existingUserId, invitedByUserId, utcNow);
        _collaborators.Add(collaborator);
        return collaborator;
    }

    public bool RemoveCollaborator(Guid collaboratorId)
    {
        EnsureNotDeleted("Cannot remove collaborators from a note in the trash.");

        if (collaboratorId == Guid.Empty)
        {
            return false;
        }

        var removed = _collaborators.RemoveAll(c => c.Id == collaboratorId);
        return removed > 0;
    }

    public bool RemoveCollaboratorByUser(Guid userId)
    {
        EnsureNotDeleted("Cannot leave a note that is in the trash.");

        if (userId == Guid.Empty)
        {
            return false;
        }

        var removed = _collaborators.RemoveAll(c => c.UserId == userId);
        return removed > 0;
    }

    public void UpdateDetails(string title, string? description, NotePriority priority, DateTime utcNow)
    {
        EnsureNotDeleted("Cannot edit a note that is in the trash.");
        ApplyDetails(title, description, priority);
        SetUpdatedAudit(utcNow);
    }

    public void UpdateAppearance(NoteColor color, NoteBackgroundPattern backgroundPattern, DateTime utcNow)
    {
        EnsureNotDeleted("Cannot change appearance of a note that is in the trash.");
        ValidateAppearance(color, backgroundPattern);

        if (Color == color && BackgroundPattern == backgroundPattern)
        {
            return;
        }

        Color = color;
        BackgroundPattern = backgroundPattern;
        SetUpdatedAudit(utcNow);
    }

    public void UpdateSortOrder(int sortOrder)
    {
        EnsureNotDeleted("Cannot reorder a note that is in the trash.");

        if (sortOrder < 0)
        {
            throw new DomainException("Note sort order cannot be negative.");
        }

        SortOrder = sortOrder;
    }

    public void UpdateType(NoteType type, DateTime utcNow)
    {
        EnsureNotDeleted("Cannot change type of a note that is in the trash.");

        if (!Enum.IsDefined(type))
        {
            throw new DomainException("Invalid note type.");
        }

        if (Type == type)
        {
            return;
        }

        Type = type;
        if (type == NoteType.Text && _checklistItems.Count > 0)
        {
            _checklistItems.Clear();
        }

        SetUpdatedAudit(utcNow);
    }

    public void ReplaceChecklistItems(IEnumerable<(string Text, bool IsChecked)> items, DateTime utcNow)
    {
        EnsureNotDeleted("Cannot update checklist items of a note that is in the trash.");
        if (Type != NoteType.Checklist)
        {
            throw new DomainException("Checklist items can only be modified on checklist notes.");
        }

        ArgumentNullException.ThrowIfNull(items);

        var normalized = new List<(string Text, bool IsChecked)>();
        foreach (var (text, isChecked) in items)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            normalized.Add((text.Trim(), isChecked));
        }

        if (normalized.Count > MaxChecklistItems)
        {
            throw new DomainException($"A note cannot contain more than {MaxChecklistItems} checklist items.");
        }

        _checklistItems.Clear();
        for (var i = 0; i < normalized.Count; i++)
        {
            _checklistItems.Add(new NoteChecklistItem(Id, normalized[i].Text, normalized[i].IsChecked, i, utcNow));
        }

        SetUpdatedAudit(utcNow);
    }

    public bool ToggleChecklistItem(Guid itemId, bool isChecked, DateTime utcNow)
    {
        EnsureNotDeleted("Cannot toggle checklist items of a note that is in the trash.");

        if (itemId == Guid.Empty)
        {
            return false;
        }

        var item = _checklistItems.FirstOrDefault(i => i.Id == itemId);
        if (item is null)
        {
            return false;
        }

        if (item.IsChecked == isChecked)
        {
            return true;
        }

        item.SetChecked(isChecked, utcNow);
        SetUpdatedAudit(utcNow);
        return true;
    }

    public void UpdateCategories(IEnumerable<Guid> categoryIds, DateTime utcNow)
    {
        EnsureNotDeleted("Cannot update categories of a note that is in the trash.");
        ArgumentNullException.ThrowIfNull(categoryIds);

        var desiredIds = new HashSet<Guid>();
        foreach (var categoryId in categoryIds)
        {
            if (categoryId == Guid.Empty)
            {
                throw new DomainException("Category identifier cannot be empty.");
            }

            desiredIds.Add(categoryId);
        }

        _noteCategories.RemoveAll(nc => !desiredIds.Contains(nc.CategoryId));

        foreach (var categoryId in desiredIds)
        {
            if (_noteCategories.All(nc => nc.CategoryId != categoryId))
            {
                _noteCategories.Add(new NoteCategory(Id, categoryId));
            }
        }

        SetUpdatedAudit(utcNow);
    }

    public void Pin(DateTime utcNow)
    {
        EnsureNotDeleted("Cannot pin a note that is in the trash.");

        if (IsArchived)
        {
            throw new DomainException("Cannot pin an archived note.");
        }

        if (IsPinned)
        {
            return;
        }

        IsPinned = true;
        SetUpdatedAudit(utcNow);
    }

    public void Unpin(DateTime utcNow)
    {
        EnsureNotDeleted("Cannot unpin a note that is in the trash.");

        if (!IsPinned)
        {
            return;
        }

        IsPinned = false;
        SetUpdatedAudit(utcNow);
    }

    public void Archive(DateTime utcNow)
    {
        EnsureNotDeleted("Cannot archive a note that is in the trash.");

        if (IsArchived && !IsPinned)
        {
            return;
        }

        IsArchived = true;
        IsPinned = false;
        SetUpdatedAudit(utcNow);
    }

    public void Unarchive(DateTime utcNow)
    {
        EnsureNotDeleted("Cannot unarchive a note that is in the trash.");

        if (!IsArchived)
        {
            return;
        }

        IsArchived = false;
        SetUpdatedAudit(utcNow);
    }

    public void MoveToTrash(DateTime utcNow)
    {
        if (IsDeleted)
        {
            throw new DomainException("Note is already in the trash.");
        }

        IsDeleted = true;
        DeletedAtUtc = utcNow;
        IsPinned = false;
        IsArchived = false;
        SetUpdatedAudit(utcNow);
    }

    public void Restore(DateTime utcNow)
    {
        if (!IsDeleted)
        {
            throw new DomainException("Note is not in the trash.");
        }

        IsDeleted = false;
        DeletedAtUtc = null;
        IsArchived = false;
        IsPinned = false;
        SetUpdatedAudit(utcNow);
    }

    private void EnsureNotDeleted(string message)
    {
        if (IsDeleted)
        {
            throw new DomainException(message);
        }
    }

    private void ApplyDetails(string title, string? description, NotePriority priority)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainException("Note title is required.");
        }

        var trimmedTitle = title.Trim();
        if (trimmedTitle.Length > MaxTitleLength)
        {
            throw new DomainException($"Note title cannot exceed {MaxTitleLength} characters.");
        }

        string? normalizedDescription = null;
        if (!string.IsNullOrWhiteSpace(description))
        {
            normalizedDescription = description.Trim();
            if (normalizedDescription.Length > MaxDescriptionLength)
            {
                throw new DomainException($"Note description cannot exceed {MaxDescriptionLength} characters.");
            }
        }

        if (!Enum.IsDefined(priority))
        {
            throw new DomainException("Invalid note priority.");
        }

        Title = trimmedTitle;
        Description = normalizedDescription;
        Priority = priority;
    }

    private void ApplyAppearance(NoteColor color, NoteBackgroundPattern backgroundPattern)
    {
        ValidateAppearance(color, backgroundPattern);
        Color = color;
        BackgroundPattern = backgroundPattern;
    }

    private static void ValidateAppearance(NoteColor color, NoteBackgroundPattern backgroundPattern)
    {
        if (!Enum.IsDefined(color))
        {
            throw new DomainException("Invalid note color.");
        }

        if (!Enum.IsDefined(backgroundPattern))
        {
            throw new DomainException("Invalid note background pattern.");
        }
    }
}
