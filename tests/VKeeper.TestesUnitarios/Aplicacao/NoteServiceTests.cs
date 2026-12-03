using VKeeper.Aplicacao.Comum;
using VKeeper.Aplicacao.Notas;
using VKeeper.Aplicacao.Notas.AtualizarNota;
using VKeeper.Aplicacao.Notas.CriarNota;
using VKeeper.Aplicacao.Notas.ListarNotas;
using VKeeper.Aplicacao.Notas.Lixeira;
using VKeeper.Aplicacao.Notas.ReordenarNotas;
using VKeeper.Dominio.Entidades;
using VKeeper.Dominio.Enums;
using VKeeper.Dominio.Interfaces;

namespace VKeeper.TestesUnitarios.Aplicacao;

public sealed class NoteServiceTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 11, 27, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task CreateAsync_WithOwnedCategories_ShouldPersistNoteAndAssociations()
    {
        var userId = Guid.CreateVersion7();
        var (service, noteRepo, categoryRepo, uow) = CreateSut(userId);
        var cat1 = new Category(userId, "Trabalho", FixedUtcNow);
        var cat2 = new Category(userId, "Estudos", FixedUtcNow);
        categoryRepo.Categories.AddRange([cat1, cat2]);

        var result = await service.CreateAsync(new CreateNoteRequest(
            "  Arquitetura  ",
            "  Revisar Clean Architecture  ",
            NotePriority.High,
            new[] { cat1.Id, cat2.Id, cat1.Id }));

        Assert.True(result.IsSuccess);
        Assert.Equal(7, result.Value.Version);
        Assert.Equal(1, uow.SaveCalls);

        var saved = Assert.Single(noteRepo.Notes);
        Assert.Equal("Arquitetura", saved.Title);
        Assert.Equal("Revisar Clean Architecture", saved.Description);
        Assert.Equal(NotePriority.High, saved.Priority);
        Assert.Equal(2, saved.NoteCategories.Count);
    }

    [Fact]
    public async Task CreateAsync_WithCategoryOwnedByAnotherUser_ShouldRejectWithValidationFailure()
    {
        var userA = Guid.CreateVersion7();
        var userB = Guid.CreateVersion7();
        var (service, noteRepo, categoryRepo, uow) = CreateSut(userA);
        var catOfB = new Category(userB, "Privada de B", FixedUtcNow);
        categoryRepo.Categories.Add(catOfB);

        var result = await service.CreateAsync(new CreateNoteRequest(
            "Nota de A",
            null,
            NotePriority.Medium,
            new[] { catOfB.Id }));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Empty(noteRepo.Notes);
        Assert.Equal(0, uow.SaveCalls);
    }

    [Fact]
    public async Task CreateAsync_WhenUnauthenticatedOrInvalidInput_ShouldFailWithoutSaving()
    {
        var (anonService, _, _, anonUow) = CreateSut(userId: null);
        var anonResult = await anonService.CreateAsync(new CreateNoteRequest("Título", null, NotePriority.Medium, null));
        Assert.Equal(ErrorType.Forbidden, anonResult.ErrorType);
        Assert.Equal(0, anonUow.SaveCalls);

        var (authService, _, _, authUow) = CreateSut(Guid.CreateVersion7());
        var invalidResult = await authService.CreateAsync(new CreateNoteRequest("   ", null, (NotePriority)99, null));
        Assert.Equal(ErrorType.Validation, invalidResult.ErrorType);
        Assert.Equal(0, authUow.SaveCalls);
    }

    [Fact]
    public async Task UpdateAsync_ShouldUpdateDetailsAndCategoriesAndRejectForeignCategory()
    {
        var userA = Guid.CreateVersion7();
        var userB = Guid.CreateVersion7();
        var (service, noteRepo, categoryRepo, uow) = CreateSut(userA);
        var catA = new Category(userA, "A", FixedUtcNow);
        var catB = new Category(userB, "B", FixedUtcNow);
        categoryRepo.Categories.AddRange([catA, catB]);

        var note = new Note(userA, "Original", "Desc", NotePriority.Low, FixedUtcNow.AddHours(-1));
        noteRepo.Notes.Add(note);

        // Foreign category must be rejected.
        var foreignAttempt = await service.UpdateAsync(new UpdateNoteRequest(
            note.Id, "Atualizada", "Nova", NotePriority.High, new[] { catB.Id }));
        Assert.Equal(ErrorType.Validation, foreignAttempt.ErrorType);
        Assert.Equal("Original", note.Title);
        Assert.Equal(0, uow.SaveCalls);

        // Valid update must succeed.
        var validUpdate = await service.UpdateAsync(new UpdateNoteRequest(
            note.Id, "Atualizada", "Nova", NotePriority.High, new[] { catA.Id }));
        Assert.True(validUpdate.IsSuccess);
        Assert.Equal("Atualizada", note.Title);
        Assert.Equal(NotePriority.High, note.Priority);
        Assert.Single(note.NoteCategories);
        Assert.Equal(1, uow.SaveCalls);
    }

    [Fact]
    public async Task UpdateAsync_WhenNoteInTrashOrEmptyIdOrForeignOwner_ShouldReturnNotFound()
    {
        var userA = Guid.CreateVersion7();
        var userB = Guid.CreateVersion7();
        var (service, noteRepo, _, uow) = CreateSut(userA);

        var trashedNote = new Note(userA, "Na Lixeira", null, NotePriority.Medium, FixedUtcNow);
        trashedNote.MoveToTrash(FixedUtcNow);
        var foreignNote = new Note(userB, "De B", null, NotePriority.Medium, FixedUtcNow);
        noteRepo.Notes.AddRange([trashedNote, foreignNote]);

        var trashResult = await service.UpdateAsync(new UpdateNoteRequest(trashedNote.Id, "X", null, NotePriority.Low, null));
        var foreignResult = await service.UpdateAsync(new UpdateNoteRequest(foreignNote.Id, "X", null, NotePriority.Low, null));
        var emptyResult = await service.UpdateAsync(new UpdateNoteRequest(Guid.Empty, "X", null, NotePriority.Low, null));

        Assert.Equal(ErrorType.NotFound, trashResult.ErrorType);
        Assert.Equal(ErrorType.NotFound, foreignResult.ErrorType);
        Assert.Equal(ErrorType.NotFound, emptyResult.ErrorType);
        Assert.Equal(0, uow.SaveCalls);
    }

    [Fact]
    public async Task PinArchiveTrashRestoreAndDeletePermanently_ShouldEnforceStateMachine()
    {
        var userId = Guid.CreateVersion7();
        var (service, noteRepo, _, uow) = CreateSut(userId);
        var note = new Note(userId, "Ciclo de vida", null, NotePriority.Medium, FixedUtcNow);
        noteRepo.Notes.Add(note);

        // Active -> Pin -> Archive (clears pin).
        Assert.True((await service.PinAsync(note.Id)).IsSuccess);
        Assert.True(note.IsPinned);

        Assert.True((await service.ArchiveAsync(note.Id)).IsSuccess);
        Assert.True(note.IsArchived);
        Assert.False(note.IsPinned);

        // Pin on archived must return ValidationFailure.
        var pinArchived = await service.PinAsync(note.Id);
        Assert.Equal(ErrorType.Validation, pinArchived.ErrorType);

        // Cannot permanently delete a note that is not in the trash (RN07).
        Assert.Equal(ErrorType.NotFound, (await service.DeletePermanentlyAsync(note.Id)).ErrorType);

        // MoveToTrash -> Restore -> MoveToTrash -> DeletePermanently.
        Assert.True((await service.MoveToTrashAsync(note.Id)).IsSuccess);
        Assert.True(note.IsDeleted);
        Assert.False(note.IsArchived);

        Assert.True((await service.RestoreAsync(note.Id)).IsSuccess);
        Assert.False(note.IsDeleted);
        Assert.False(note.IsArchived);

        Assert.True((await service.MoveToTrashAsync(note.Id)).IsSuccess);
        Assert.True((await service.DeletePermanentlyAsync(note.Id)).IsSuccess);
        Assert.Empty(noteRepo.Notes);
        Assert.True(uow.SaveCalls >= 6);
    }

    [Fact]
    public async Task EmptyTrashAsync_ShouldRemoveOnlyAuthenticatedUsersDeletedNotes()
    {
        var userA = Guid.CreateVersion7();
        var userB = Guid.CreateVersion7();
        var (service, noteRepo, _, uow) = CreateSut(userA);

        var activeA = new Note(userA, "Ativa A", null, NotePriority.Medium, FixedUtcNow);
        var trashA1 = new Note(userA, "Lixo A1", null, NotePriority.Low, FixedUtcNow);
        trashA1.MoveToTrash(FixedUtcNow);
        var trashA2 = new Note(userA, "Lixo A2", null, NotePriority.High, FixedUtcNow);
        trashA2.MoveToTrash(FixedUtcNow);
        var trashB = new Note(userB, "Lixo B", null, NotePriority.Medium, FixedUtcNow);
        trashB.MoveToTrash(FixedUtcNow);

        noteRepo.Notes.AddRange([activeA, trashA1, trashA2, trashB]);

        var result = await service.EmptyTrashAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value);
        Assert.Equal(1, uow.SaveCalls);
        Assert.Equal(2, noteRepo.Notes.Count);
        Assert.Contains(noteRepo.Notes, n => n.Id == activeA.Id);
        Assert.Contains(noteRepo.Notes, n => n.Id == trashB.Id);
    }

    [Fact]
    public async Task ListAsyncAndListTrashAsync_ShouldTruncateLongPreviewAndReturnPagedResult()
    {
        var userId = Guid.CreateVersion7();
        var (service, noteRepo, _, _) = CreateSut(userId);
        var longDesc = new string('x', 220);
        var active = new Note(userId, "Nota longa", longDesc, NotePriority.Medium, FixedUtcNow);
        var trashed = new Note(userId, "Nota na lixeira", "Resumo", NotePriority.Low, FixedUtcNow);
        trashed.MoveToTrash(FixedUtcNow);
        noteRepo.Notes.AddRange([active, trashed]);

        var activeResult = await service.ListAsync(new ListNotesQuery(IsArchived: false));
        var trashResult = await service.ListTrashAsync(new ListTrashQuery());

        Assert.True(activeResult.IsSuccess);
        var activeItem = Assert.Single(activeResult.Value.Items);
        Assert.NotNull(activeItem.DescriptionPreview);
        Assert.EndsWith("...", activeItem.DescriptionPreview);
        Assert.True(activeItem.DescriptionPreview!.Length <= 183);

        Assert.True(trashResult.IsSuccess);
        var trashItem = Assert.Single(trashResult.Value.Items);
        Assert.Equal(trashed.Id, trashItem.Id);
    }

    [Fact]
    public async Task CreateUpdateAndUpdateAppearance_ShouldPersistAndValidateColorAndPattern()
    {
        var userId = Guid.CreateVersion7();
        var (service, noteRepo, _, uow) = CreateSut(userId);

        var invalidCreate = await service.CreateAsync(new CreateNoteRequest(
            "Nota",
            null,
            NotePriority.Medium,
            null,
            (NoteColor)999,
            NoteBackgroundPattern.None));
        Assert.True(invalidCreate.IsFailure);
        Assert.Equal(ErrorType.Validation, invalidCreate.ErrorType);

        var created = await service.CreateAsync(new CreateNoteRequest(
            "Nota Estilizada",
            "Conteúdo",
            NotePriority.High,
            null,
            NoteColor.Sand,
            NoteBackgroundPattern.Grid));
        Assert.True(created.IsSuccess);

        var note = Assert.Single(noteRepo.Notes);
        Assert.Equal(NoteColor.Sand, note.Color);
        Assert.Equal(NoteBackgroundPattern.Grid, note.BackgroundPattern);

        var appearanceInvalid = await service.UpdateAppearanceAsync(note.Id, NoteColor.Default, (NoteBackgroundPattern)999);
        Assert.True(appearanceInvalid.IsFailure);
        Assert.Equal(ErrorType.Validation, appearanceInvalid.ErrorType);

        var appearanceNotFound = await service.UpdateAppearanceAsync(Guid.CreateVersion7(), NoteColor.Lavender, NoteBackgroundPattern.Waves);
        Assert.True(appearanceNotFound.IsFailure);
        Assert.Equal(ErrorType.NotFound, appearanceNotFound.ErrorType);

        var appearanceOk = await service.UpdateAppearanceAsync(note.Id, NoteColor.Lavender, NoteBackgroundPattern.Waves);
        Assert.True(appearanceOk.IsSuccess);
        Assert.Equal(NoteColor.Lavender, note.Color);
        Assert.Equal(NoteBackgroundPattern.Waves, note.BackgroundPattern);

        var invalidUpdate = await service.UpdateAsync(new UpdateNoteRequest(
            note.Id,
            "Nota Estilizada",
            "Conteúdo",
            NotePriority.High,
            null,
            (NoteColor)999,
            NoteBackgroundPattern.None));
        Assert.True(invalidUpdate.IsFailure);
        Assert.Equal(ErrorType.Validation, invalidUpdate.ErrorType);

        var updateOk = await service.UpdateAsync(new UpdateNoteRequest(
            note.Id,
            "Nota Atualizada",
            "Novo conteúdo",
            NotePriority.Low,
            null,
            NoteColor.Coral,
            NoteBackgroundPattern.Lines));
        Assert.True(updateOk.IsSuccess);
        Assert.Equal(NoteColor.Coral, note.Color);
        Assert.Equal(NoteBackgroundPattern.Lines, note.BackgroundPattern);
        Assert.Equal(3, uow.SaveCalls);
    }

    [Fact]
    public async Task ReorderAsync_ShouldPersistOrderValidateGroupsAndEnforceOwnership()
    {
        var userA = Guid.CreateVersion7();
        var userB = Guid.CreateVersion7();
        var (service, noteRepo, _, uow) = CreateSut(userA);

        var n1 = new Note(userA, "Nota 1", null, NotePriority.Medium, FixedUtcNow);
        var n2 = new Note(userA, "Nota 2", null, NotePriority.Medium, FixedUtcNow.AddMinutes(1));
        var pinned = new Note(userA, "Fixada", null, NotePriority.High, FixedUtcNow.AddMinutes(2));
        pinned.Pin(FixedUtcNow.AddMinutes(2));
        var otherUserNote = new Note(userB, "De B", null, NotePriority.Low, FixedUtcNow);

        noteRepo.Notes.AddRange([n1, n2, pinned, otherUserNote]);

        // Duplicate ids rejected.
        var duplicateResult = await service.ReorderAsync(new ReorderNotesRequest([n1.Id, n1.Id], IsPinnedGroup: false));
        Assert.Equal(ErrorType.Validation, duplicateResult.ErrorType);

        // Mixing pinned and unpinned rejected.
        var mixedGroupResult = await service.ReorderAsync(new ReorderNotesRequest([n1.Id, pinned.Id], IsPinnedGroup: false));
        Assert.Equal(ErrorType.Validation, mixedGroupResult.ErrorType);

        // Including another user's note returns NotFound.
        var foreignResult = await service.ReorderAsync(new ReorderNotesRequest([n1.Id, otherUserNote.Id], IsPinnedGroup: false));
        Assert.Equal(ErrorType.NotFound, foreignResult.ErrorType);

        // Valid reorder persists ascending SortOrder without mutating UpdatedAtUtc.
        var okResult = await service.ReorderAsync(new ReorderNotesRequest([n2.Id, n1.Id], IsPinnedGroup: false));
        Assert.True(okResult.IsSuccess);
        Assert.Equal(1, n2.SortOrder);
        Assert.Equal(2, n1.SortOrder);
        Assert.Equal(FixedUtcNow, n1.UpdatedAtUtc);
        Assert.Equal(1, uow.SaveCalls);

        // Additional validation boundaries: empty list, Guid.Empty, batch > 100, archived+pinned, unauthenticated, archived vs active mix.
        Assert.Equal(ErrorType.Validation, (await service.ReorderAsync(new ReorderNotesRequest([], IsPinnedGroup: false))).ErrorType);
        Assert.Equal(ErrorType.Validation, (await service.ReorderAsync(new ReorderNotesRequest([Guid.Empty], IsPinnedGroup: false))).ErrorType);
        var tooMany = Enumerable.Range(0, ReorderNotesValidator.MaxBatchSize + 1).Select(_ => Guid.CreateVersion7()).ToArray();
        Assert.Equal(ErrorType.Validation, (await service.ReorderAsync(new ReorderNotesRequest(tooMany, IsPinnedGroup: false))).ErrorType);
        Assert.Equal(ErrorType.Validation, (await service.ReorderAsync(new ReorderNotesRequest([n1.Id], IsPinnedGroup: true, IsArchivedView: true))).ErrorType);

        var (anonService, _, _, _) = CreateSut(null);
        Assert.Equal(ErrorType.Forbidden, (await anonService.ReorderAsync(new ReorderNotesRequest([n1.Id], IsPinnedGroup: false))).ErrorType);

        var archived1 = new Note(userA, "Arq 1", null, NotePriority.Low, FixedUtcNow.AddMinutes(5));
        archived1.Archive(FixedUtcNow.AddMinutes(5));
        var archived2 = new Note(userA, "Arq 2", null, NotePriority.Low, FixedUtcNow.AddMinutes(6));
        archived2.Archive(FixedUtcNow.AddMinutes(6));
        var pinned2 = new Note(userA, "Fixada 2", null, NotePriority.High, FixedUtcNow.AddMinutes(7));
        pinned2.Pin(FixedUtcNow.AddMinutes(7));
        noteRepo.Notes.AddRange([archived1, archived2, pinned2]);

        Assert.Equal(ErrorType.Validation, (await service.ReorderAsync(new ReorderNotesRequest([n1.Id, archived1.Id], IsPinnedGroup: false))).ErrorType);
        Assert.True((await service.ReorderAsync(new ReorderNotesRequest([pinned2.Id, pinned.Id], IsPinnedGroup: true))).IsSuccess);
        Assert.Equal(1, pinned2.SortOrder);
        Assert.Equal(2, pinned.SortOrder);

        Assert.True((await service.ReorderAsync(new ReorderNotesRequest([archived1.Id, archived2.Id], IsPinnedGroup: false, IsArchivedView: true))).IsSuccess);
        Assert.Equal(1, archived1.SortOrder);
        Assert.Equal(2, archived2.SortOrder);
    }

    [Fact]
    public async Task ReorderAsync_WithPaginatedGroupAndNewlyCreatedNote_ShouldPreserveGlobalOrderWithoutCollisions()
    {
        var userId = Guid.CreateVersion7();
        var (service, noteRepo, _, _) = CreateSut(userId);

        // 13 notes all starting with SortOrder = 0 (N13 newest .. N1 oldest on page 2).
        var notes = Enumerable.Range(1, 13)
            .Select(i => new Note(userId, $"Nota {i:D2}", null, NotePriority.Medium, FixedUtcNow.AddMinutes(i)))
            .ToList();
        noteRepo.Notes.AddRange(notes);

        // Page 1 currently shows N13..N2; swap first two (N12 before N13).
        var page1Reordered = new List<Guid> { notes[11].Id, notes[12].Id };
        page1Reordered.AddRange(notes.Skip(1).Take(10).Reverse().Select(n => n.Id));

        var result = await service.ReorderAsync(new ReorderNotesRequest(page1Reordered, IsPinnedGroup: false));
        Assert.True(result.IsSuccess);

        // Oldest note on page 2 (N1) must receive SortOrder = 13 and NEVER jump ahead of page 1!
        Assert.Equal(1, notes[11].SortOrder);
        Assert.Equal(2, notes[12].SortOrder);
        Assert.Equal(13, notes[0].SortOrder);
        Assert.Equal(13, notes.Select(n => n.SortOrder).Distinct().Count());

        // Creating a new note (SortOrder = 0) and reordering page 1 again must absorb it cleanly as 1..14.
        var newNote = new Note(userId, "Nota 14", null, NotePriority.High, FixedUtcNow.AddMinutes(20));
        noteRepo.Notes.Add(newNote);

        var secondReorder = new List<Guid> { notes[11].Id, newNote.Id };
        var secondResult = await service.ReorderAsync(new ReorderNotesRequest(secondReorder, IsPinnedGroup: false));
        Assert.True(secondResult.IsSuccess);
        Assert.Equal(1, notes[11].SortOrder);
        Assert.Equal(2, newNote.SortOrder);
        Assert.Equal(14, notes[0].SortOrder);
        Assert.Equal(14, noteRepo.Notes.Select(n => n.SortOrder).Distinct().Count());
    }

    [Fact]
    public async Task ChecklistLifecycle_CreateUpdateToggleAndValidation_ShouldWorkCorrectly()
    {
        var userId = Guid.CreateVersion7();
        var (service, noteRepo, _, _) = CreateSut(userId);

        // Validation: item text exceeding 250 chars rejected only when Type == Checklist; null items ignored safely.
        var tooLongItem = new ChecklistItemInput(new string('a', NoteChecklistItem.MaxTextLength + 1));
        var invalidCreate = await service.CreateAsync(new CreateNoteRequest(
            "Lista",
            null,
            NotePriority.Medium,
            null,
            Type: NoteType.Checklist,
            ChecklistItems: [tooLongItem]));
        Assert.Equal(ErrorType.Validation, invalidCreate.ErrorType);

        var textNoteIgnoringHiddenChecklist = await service.CreateAsync(new CreateNoteRequest(
            "Nota Texto com Hidden Checklist",
            "Descrição válida",
            NotePriority.Medium,
            null,
            Type: NoteType.Text,
            ChecklistItems: [tooLongItem, null!]));
        Assert.True(textNoteIgnoringHiddenChecklist.IsSuccess);
        noteRepo.Notes.Clear();

        // Create checklist note (tolerating null/blank rows safely).
        var created = await service.CreateAsync(new CreateNoteRequest(
            "Compras",
            new string('d', Note.MaxDescriptionLength + 10),
            NotePriority.High,
            null,
            Type: NoteType.Checklist,
            ChecklistItems: [null!, new ChecklistItemInput("   "), new ChecklistItemInput("Leite"), new ChecklistItemInput("Café", true)]));
        Assert.True(created.IsSuccess);

        var note = Assert.Single(noteRepo.Notes);
        Assert.Equal(NoteType.Checklist, note.Type);
        Assert.Null(note.Description);
        Assert.Equal(2, note.ChecklistItems.Count);
        var leite = note.ChecklistItems.Single(i => i.Text == "Leite");

        // Toggle item works for owner; fails for unknown item or non-checklist note.
        var toggleOk = await service.ToggleChecklistItemAsync(note.Id, leite.Id, true);
        Assert.True(toggleOk.IsSuccess);
        Assert.True(leite.IsChecked);

        var toggleMissing = await service.ToggleChecklistItemAsync(note.Id, Guid.CreateVersion7(), false);
        Assert.Equal(ErrorType.NotFound, toggleMissing.ErrorType);

        var (anonService, _, _, _) = CreateSut(null);
        Assert.Equal(ErrorType.Forbidden, (await anonService.ToggleChecklistItemAsync(note.Id, leite.Id, false)).ErrorType);

        // Update checklist replaces items cleanly; converting to Text clears items and rejects toggle.
        var updated = await service.UpdateAsync(new UpdateNoteRequest(
            note.Id,
            "Compras da semana",
            null,
            NotePriority.Medium,
            null,
            Type: NoteType.Checklist,
            ChecklistItems: [new ChecklistItemInput("Arroz")]));
        Assert.True(updated.IsSuccess);
        Assert.Single(note.ChecklistItems);

        var converted = await service.UpdateAsync(new UpdateNoteRequest(
            note.Id,
            "Texto agora",
            "Descrição livre",
            NotePriority.Medium,
            null,
            Type: NoteType.Text));
        Assert.True(converted.IsSuccess);
        Assert.Equal(NoteType.Text, note.Type);
        Assert.Empty(note.ChecklistItems);

        var toggleTextNote = await service.ToggleChecklistItemAsync(note.Id, leite.Id, true);
        Assert.Equal(ErrorType.Validation, toggleTextNote.ErrorType);
    }

    [Fact]
    public async Task Collaborator_ShouldViewEditToggleAndUpdateAppearance_WithoutAlteringCategoriesOrOwnerActions()
    {
        var ownerId = Guid.CreateVersion7();
        var collaboratorId = Guid.CreateVersion7();
        var ownerCategory = new Category(ownerId, "Privada do Dono", FixedUtcNow);
        var collabCategory = new Category(collaboratorId, "Categoria do Colaborador", FixedUtcNow);

        var note = new Note(
            ownerId,
            "Lista da Viagem",
            null,
            NotePriority.Medium,
            FixedUtcNow,
            NoteColor.Sky,
            NoteBackgroundPattern.Dots,
            NoteType.Checklist);
        note.ReplaceChecklistItems([("Passaporte", false)], FixedUtcNow);
        note.UpdateCategories([ownerCategory.Id], FixedUtcNow);
        note.AddCollaborator("colab@vkeeper.local", collaboratorId, ownerId, FixedUtcNow);
        var itemId = note.ChecklistItems.Single().Id;

        var (service, noteRepo, categoryRepo, uow, userLookup) = CreateSutWithLookup(collaboratorId);
        noteRepo.Notes.Add(note);
        categoryRepo.Categories.AddRange([ownerCategory, collabCategory]);
        userLookup.Users[ownerId] = new UserSummaryDto(ownerId, "dono@vkeeper.local", "Dono Teste");
        userLookup.Users[collaboratorId] = new UserSummaryDto(collaboratorId, "colab@vkeeper.local", "Colab Teste");

        // Shared listing & count.
        var sharedList = await service.ListSharedAsync(new ListSharedNotesQuery());
        Assert.True(sharedList.IsSuccess);
        var sharedItem = Assert.Single(sharedList.Value.Items);
        Assert.False(sharedItem.IsOwner);
        Assert.Equal("Dono Teste", sharedItem.OwnerDisplayName);
        Assert.Empty(sharedItem.Categories);

        var sharedCount = await service.CountSharedAsync();
        Assert.True(sharedCount.IsSuccess);
        Assert.Equal(1, sharedCount.Value);

        // Details hides owner's categories.
        var details = await service.GetByIdAsync(note.Id);
        Assert.True(details.IsSuccess);
        Assert.False(details.Value.IsOwner);
        Assert.Equal("Dono Teste", details.Value.OwnerDisplayName);
        Assert.Empty(details.Value.Categories);

        // Collaborator toggles checklist item and updates appearance.
        var toggle = await service.ToggleChecklistItemAsync(note.Id, itemId, true);
        Assert.True(toggle.IsSuccess);
        Assert.True(note.ChecklistItems.Single().IsChecked);

        var appearance = await service.UpdateAppearanceAsync(note.Id, NoteColor.Mint, NoteBackgroundPattern.Grid);
        Assert.True(appearance.IsSuccess);
        Assert.Equal(NoteColor.Mint, note.Color);

        // Collaborator updates content even if forged CategoryIds are sent -> owner's categories remain untouched.
        var update = await service.UpdateAsync(new UpdateNoteRequest(
            note.Id,
            "Lista Editada pelo Colab",
            null,
            NotePriority.High,
            new[] { collabCategory.Id },
            NoteColor.Sand,
            NoteBackgroundPattern.None,
            NoteType.Checklist,
            [new ChecklistItemInput("Passaporte", true), new ChecklistItemInput("Seguro", false)]));
        Assert.True(update.IsSuccess);
        Assert.Equal("Lista Editada pelo Colab", note.Title);
        Assert.Equal(2, note.ChecklistItems.Count);
        Assert.Equal(ownerCategory.Id, Assert.Single(note.NoteCategories).CategoryId);

        // Owner-only operations must return NotFound for collaborator.
        Assert.Equal(ErrorType.NotFound, (await service.PinAsync(note.Id)).ErrorType);
        Assert.Equal(ErrorType.NotFound, (await service.ArchiveAsync(note.Id)).ErrorType);
        Assert.Equal(ErrorType.NotFound, (await service.MoveToTrashAsync(note.Id)).ErrorType);
        Assert.Equal(3, uow.SaveCalls);
    }

    private static (NoteService Service, FakeNoteRepository NoteRepo, FakeCategoryRepository CategoryRepo, FakeUnitOfWork Uow)
        CreateSut(Guid? userId)
    {
        var (service, noteRepo, categoryRepo, uow, _) = CreateSutWithLookup(userId);
        return (service, noteRepo, categoryRepo, uow);
    }

    private static (NoteService Service, FakeNoteRepository NoteRepo, FakeCategoryRepository CategoryRepo, FakeUnitOfWork Uow, FakeUserLookupService UserLookup)
        CreateSutWithLookup(Guid? userId)
    {
        var noteRepo = new FakeNoteRepository();
        var categoryRepo = new FakeCategoryRepository();
        var userLookup = new FakeUserLookupService();
        var uow = new FakeUnitOfWork();

        var service = new NoteService(
            noteRepo,
            categoryRepo,
            userLookup,
            uow,
            new FakeCurrentUserService(userId),
            new FakeDateTimeProvider(FixedUtcNow),
            new CreateNoteValidator(),
            new UpdateNoteValidator(),
            new ReorderNotesValidator());

        return (service, noteRepo, categoryRepo, uow, userLookup);
    }

    private sealed class FakeUserLookupService : IUserLookupService
    {
        public Dictionary<Guid, UserSummaryDto> Users { get; } = [];

        public Task<UserSummaryDto?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
        {
            var normalized = NoteCollaborator.NormalizeEmail(email);
            var match = Users.Values.FirstOrDefault(u => NoteCollaborator.NormalizeEmail(u.Email) == normalized);
            return Task.FromResult(match);
        }

        public Task<UserSummaryDto?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Users.TryGetValue(userId, out var user) ? user : null);

        public Task<IReadOnlyDictionary<Guid, UserSummaryDto>> GetByIdsAsync(
            IReadOnlyCollection<Guid> userIds,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<Guid, UserSummaryDto> result = userIds
                .Distinct()
                .Where(Users.ContainsKey)
                .ToDictionary(id => id, id => Users[id]);
            return Task.FromResult(result);
        }
    }

    private sealed class FakeCurrentUserService(Guid? userId) : ICurrentUserService
    {
        public Guid? UserId => userId;
        public bool IsAuthenticated => userId.HasValue;
    }

    private sealed class FakeDateTimeProvider(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow => utcNow;
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveCalls { get; private set; }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            return Task.FromResult(1);
        }
    }

    private sealed class FakeNoteRepository : INoteRepository
    {
        public List<Note> Notes { get; } = [];

        public Task<Note?> GetByIdAsync(
            Guid id,
            Guid userId,
            bool includeCategories = true,
            bool includeDeleted = false,
            bool asNoTracking = false,
            bool includeChecklistItems = false,
            bool includeCollaborators = false,
            CancellationToken cancellationToken = default)
        {
            var note = Notes.FirstOrDefault(n =>
                n.Id == id &&
                n.UserId == userId &&
                (includeDeleted || !n.IsDeleted));
            return Task.FromResult(note);
        }

        public Task<Note?> GetAccessibleByIdAsync(
            Guid id,
            Guid userId,
            bool includeCategories = true,
            bool includeChecklistItems = false,
            bool includeCollaborators = false,
            bool asNoTracking = false,
            CancellationToken cancellationToken = default)
        {
            var note = Notes.FirstOrDefault(n =>
                n.Id == id &&
                !n.IsDeleted &&
                (n.UserId == userId || n.Collaborators.Any(c => c.UserId == userId)));
            return Task.FromResult(note);
        }

        public Task<IReadOnlyList<Note>> GetByIdsAsync(
            IReadOnlyCollection<Guid> ids,
            Guid userId,
            bool includeDeleted = false,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<Note> matched = Notes
                .Where(n => n.UserId == userId && ids.Contains(n.Id) && (includeDeleted || !n.IsDeleted))
                .ToArray();
            return Task.FromResult(matched);
        }

        public Task<IReadOnlyList<Note>> ListGroupForReorderAsync(
            Guid userId,
            bool isArchived,
            bool isPinned,
            CancellationToken cancellationToken = default)
        {
            var query = Notes.Where(n => n.UserId == userId && !n.IsDeleted && n.IsArchived == isArchived);
            if (!isArchived)
            {
                query = query.Where(n => n.IsPinned == isPinned);
            }

            IReadOnlyList<Note> ordered = query
                .OrderBy(n => n.SortOrder)
                .ThenByDescending(n => n.UpdatedAtUtc)
                .ThenByDescending(n => n.Id)
                .ToArray();
            return Task.FromResult(ordered);
        }

        public Task<(IReadOnlyList<Note> Items, int TotalCount)> ListPagedAsync(
            NoteQueryFilter filter,
            CancellationToken cancellationToken = default)
        {
            var query = Notes.Where(n => n.UserId == filter.UserId && n.IsDeleted == filter.IsDeleted);
            if (!filter.IsDeleted && filter.IsArchived.HasValue)
            {
                query = query.Where(n => n.IsArchived == filter.IsArchived.Value);
            }

            var list = query.ToList();
            IReadOnlyList<Note> page = list
                .Skip((Math.Max(1, filter.PageNumber) - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .ToArray();

            return Task.FromResult((page, list.Count));
        }

        public Task<(IReadOnlyList<Note> Items, int TotalCount)> ListSharedPagedAsync(
            SharedNoteQueryFilter filter,
            CancellationToken cancellationToken = default)
        {
            var query = Notes.Where(n =>
                !n.IsDeleted &&
                n.UserId != filter.UserId &&
                n.Collaborators.Any(c => c.UserId == filter.UserId));
            var list = query.ToList();
            IReadOnlyList<Note> page = list
                .Skip((Math.Max(1, filter.PageNumber) - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .ToArray();
            return Task.FromResult((page, list.Count));
        }

        public Task<int> CountSharedWithUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Notes.Count(n => !n.IsDeleted && n.UserId != userId && n.Collaborators.Any(c => c.UserId == userId)));

        public Task<NoteCollaborator?> GetCollaboratorByTokenAsync(string invitationToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(Notes.Where(n => !n.IsDeleted).SelectMany(n => n.Collaborators).FirstOrDefault(c => c.InvitationToken == invitationToken));

        public Task<IReadOnlyList<NoteCollaborator>> ListPendingCollaborationsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<NoteCollaborator> pending = Notes
                .SelectMany(n => n.Collaborators)
                .Where(c => c.UserId is null && c.NormalizedEmail == normalizedEmail)
                .ToArray();
            return Task.FromResult(pending);
        }

        public Task<IReadOnlyList<Note>> ListDeletedByUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<Note> deleted = Notes.Where(n => n.UserId == userId && n.IsDeleted).ToArray();
            return Task.FromResult(deleted);
        }

        public Task AddAsync(Note note, CancellationToken cancellationToken = default)
        {
            Notes.Add(note);
            return Task.CompletedTask;
        }

        public void Remove(Note note) => Notes.Remove(note);

        public void RemoveRange(IEnumerable<Note> notes)
        {
            foreach (var note in notes.ToList())
            {
                Notes.Remove(note);
            }
        }
    }

    private sealed class FakeCategoryRepository : ICategoryRepository
    {
        public List<Category> Categories { get; } = [];

        public Task<Category?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Categories.FirstOrDefault(c => c.Id == id && c.UserId == userId));

        public Task<CategorySummary?> GetSummaryByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<CategorySummary?>(null);

        public Task<IReadOnlyList<Category>> GetByIdsAsync(
            IEnumerable<Guid> ids,
            Guid userId,
            CancellationToken cancellationToken = default)
        {
            var set = ids.ToHashSet();
            IReadOnlyList<Category> result = Categories.Where(c => c.UserId == userId && set.Contains(c.Id)).ToArray();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<Category>> ListByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Category>>(Categories.Where(c => c.UserId == userId).ToArray());

        public Task<IReadOnlyList<CategorySummary>> ListWithNoteCountByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CategorySummary>>(Array.Empty<CategorySummary>());

        public Task<bool> ExistsByNormalizedTitleAsync(Guid userId, string normalizedTitle, Guid? excludeCategoryId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task AddAsync(Category category, CancellationToken cancellationToken = default)
        {
            Categories.Add(category);
            return Task.CompletedTask;
        }

        public void Remove(Category category) => Categories.Remove(category);
    }
}
