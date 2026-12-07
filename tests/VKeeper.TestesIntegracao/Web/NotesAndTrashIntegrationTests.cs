using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VKeeper.Dominio.Entidades;
using VKeeper.Dominio.Enums;
using VKeeper.Infraestrutura.Identity;
using VKeeper.Infraestrutura.Persistencia;
using VKeeper.TestesIntegracao.Infraestrutura;

namespace VKeeper.TestesIntegracao.Web;

[Collection(IntegrationTestCollection.Name)]
public sealed class NotesAndTrashIntegrationTests
{
    private readonly VKeeperWebApplicationFactory _factory;

    public NotesAndTrashIntegrationTests(VKeeperWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("/Notes")]
    [InlineData("/Notes/Archived")]
    [InlineData("/Notes/Create")]
    [InlineData("/Trash")]
    public async Task ProtectedNotesAndTrashRoutes_WhenAnonymous_ShouldRedirectToLogin(string url)
    {
        using var client = CreateClientNoRedirect();

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task GetHome_WhenAuthenticated_ShouldRedirectDirectlyToNotes()
    {
        using var client = CreateClientNoRedirect();
        await RegisterAndSignInAsync(client);

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Notes", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task NoteCrudAndManyToManyCategoriesFlow_ShouldPersistCorrectlyInSqlServer()
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);

        var catWorkId = await SeedCategoryAsync(userId, "Trabalho");
        var catStudyId = await SeedCategoryAsync(userId, "Estudos");
        var catHomeId = await SeedCategoryAsync(userId, "Casa");

        // 1. Create note without categories and without description.
        var createSimple = await CreateNoteAsync(client, "Nota Rápida", null, NotePriority.Low, Array.Empty<Guid>());
        Assert.Equal(HttpStatusCode.Redirect, createSimple.StatusCode);

        // 2. Create note with multiple categories.
        var createMulti = await CreateNoteAsync(
            client,
            "Planejar Sprint",
            "Revisar backlog e arquitetura",
            NotePriority.High,
            new[] { catWorkId, catStudyId });
        Assert.Equal(HttpStatusCode.Redirect, createMulti.StatusCode);

        Guid sprintNoteId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var note = await db.Notes
                .Include(n => n.NoteCategories)
                .SingleAsync(n => n.UserId == userId && n.Title == "Planejar Sprint");
            sprintNoteId = note.Id;
            Assert.Equal(2, note.NoteCategories.Count);
        }

        // 3. View details.
        var detailsHtml = await client.GetStringAsync($"/Notes/Details/{sprintNoteId}");
        Assert.Contains("Planejar Sprint", detailsHtml);
        Assert.Contains("Revisar backlog e arquitetura", detailsHtml);
        Assert.Contains("Trabalho", detailsHtml);
        Assert.Contains("Estudos", detailsHtml);

        // 4. Edit note updating title, priority and replacing categories (Estudos + Casa).
        var editResponse = await EditNoteAsync(
            client,
            sprintNoteId,
            "Sprint Atualizada",
            "Escopo refinado",
            NotePriority.Medium,
            new[] { catStudyId, catHomeId });
        Assert.Equal(HttpStatusCode.Redirect, editResponse.StatusCode);
        Assert.Equal($"/Notes/Details/{sprintNoteId}", editResponse.Headers.Location?.OriginalString);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var updated = await db.Notes
                .Include(n => n.NoteCategories)
                .SingleAsync(n => n.Id == sprintNoteId);
            Assert.Equal("Sprint Atualizada", updated.Title);
            Assert.Equal(NotePriority.Medium, updated.Priority);
            Assert.Equal(2, updated.NoteCategories.Count);
            Assert.Contains(updated.NoteCategories, nc => nc.CategoryId == catStudyId);
            Assert.Contains(updated.NoteCategories, nc => nc.CategoryId == catHomeId);
            Assert.DoesNotContain(updated.NoteCategories, nc => nc.CategoryId == catWorkId);
        }
    }

    [Fact]
    public async Task CreateOrEditNote_WithAnotherUsersCategory_ShouldBeRejectedByRN03()
    {
        using var clientA = CreateClientNoRedirect();
        var userAId = await RegisterAndSignInAsync(clientA);
        var categoryOfA = await SeedCategoryAsync(userAId, "Categoria de A");

        using var clientB = CreateClientNoRedirect();
        var userBId = await RegisterAndSignInAsync(clientB);
        var categoryOfB = await SeedCategoryAsync(userBId, "Categoria de B");

        // 1. Create with foreign category must fail.
        var createResponse = await CreateNoteAsync(
            clientA,
            "Tentativa Indevida",
            "Desc",
            NotePriority.Medium,
            new[] { categoryOfB });
        var html = await createResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
        Assert.Contains("não pertencem à sua conta", html);

        // 2. Edit an existing note attempting to attach foreign category must also fail and preserve original links.
        var validCreate = await CreateNoteAsync(clientA, "Nota Legítima", "Desc", NotePriority.Low, new[] { categoryOfA });
        Assert.Equal(HttpStatusCode.Redirect, validCreate.StatusCode);

        Guid noteAId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            Assert.False(await db.Notes.AnyAsync(n => n.UserId == userAId && n.Title == "Tentativa Indevida"));
            noteAId = await db.Notes.Where(n => n.UserId == userAId && n.Title == "Nota Legítima").Select(n => n.Id).SingleAsync();
        }

        var editForeignResponse = await EditNoteAsync(
            clientA,
            noteAId,
            "Nota Editada Indevidamente",
            "Desc",
            NotePriority.High,
            new[] { categoryOfB });
        var editForeignHtml = await editForeignResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, editForeignResponse.StatusCode);
        Assert.Contains("não pertencem à sua conta", editForeignHtml);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var noteA = await db.Notes.Include(n => n.NoteCategories).SingleAsync(n => n.Id == noteAId);
            Assert.Equal("Nota Legítima", noteA.Title);
            Assert.Single(noteA.NoteCategories);
            Assert.Equal(categoryOfA, noteA.NoteCategories.Single().CategoryId);
        }
    }

    [Fact]
    public async Task PinAndArchiveFlow_ShouldOrderPinnedFirstClearPinOnArchiveAndRestoreOnUnarchive()
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);

        Guid olderNoteId;
        Guid newerNoteId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var t1 = DateTime.UtcNow.AddHours(-2);
            var t2 = DateTime.UtcNow.AddHours(-1);

            var older = new Note(userId, "Nota Antiga Fixada", null, NotePriority.Low, t1);
            var newer = new Note(userId, "Nota Mais Recente", null, NotePriority.High, t2);
            db.Notes.AddRange(older, newer);
            await db.SaveChangesAsync();

            olderNoteId = older.Id;
            newerNoteId = newer.Id;
        }

        // Pin the older note -> must appear BEFORE newer note on /Notes.
        var token = await GetNotesAntiForgeryTokenAsync(client);
        var pinResponse = await PostActionAsync(client, $"/Notes/Pin/{olderNoteId}", token);
        Assert.Equal(HttpStatusCode.Redirect, pinResponse.StatusCode);

        var activeHtml = await client.GetStringAsync("/Notes");
        var posOlder = activeHtml.IndexOf("Nota Antiga Fixada", StringComparison.Ordinal);
        var posNewer = activeHtml.IndexOf("Nota Mais Recente", StringComparison.Ordinal);
        Assert.True(posOlder >= 0 && posNewer > posOlder, "Pinned note must appear before non-pinned newer notes.");

        // Archive the pinned note -> leaves /Notes, appears in /Notes/Archived with IsPinned == false.
        var archiveResponse = await PostActionAsync(client, $"/Notes/Archive/{olderNoteId}", token);
        Assert.Equal(HttpStatusCode.Redirect, archiveResponse.StatusCode);

        var activeAfterArchive = await client.GetStringAsync("/Notes");
        Assert.DoesNotContain("Nota Antiga Fixada", activeAfterArchive);

        var archivedHtml = await client.GetStringAsync("/Notes/Archived");
        Assert.Contains("Nota Antiga Fixada", archivedHtml);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var archivedNote = await db.Notes.SingleAsync(n => n.Id == olderNoteId);
            Assert.True(archivedNote.IsArchived);
            Assert.False(archivedNote.IsPinned);
        }

        // Pinning an archived note must not pin it.
        var pinArchivedResponse = await PostActionAsync(client, $"/Notes/Pin/{olderNoteId}", token);
        Assert.Equal(HttpStatusCode.Redirect, pinArchivedResponse.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var stillArchived = await db.Notes.SingleAsync(n => n.Id == olderNoteId);
            Assert.False(stillArchived.IsPinned);
        }

        // Unarchive -> returns to active notes.
        var unarchiveResponse = await PostActionAsync(client, $"/Notes/Unarchive/{olderNoteId}", token);
        Assert.Equal(HttpStatusCode.Redirect, unarchiveResponse.StatusCode);

        var activeAfterUnarchive = await client.GetStringAsync("/Notes");
        Assert.Contains("Nota Antiga Fixada", activeAfterUnarchive);
    }

    [Fact]
    public async Task SearchCombinedFiltersSortingAndPagination_ShouldWorkAccuratelyInSqlServer()
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);
        var catBackend = await SeedCategoryAsync(userId, "Backend");
        var catOther = await SeedCategoryAsync(userId, "Outros");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var baseTime = DateTime.UtcNow.AddDays(-1);

            for (var i = 1; i <= 14; i++)
            {
                var note = new Note(
                    userId,
                    $"Anotação {i:D2}",
                    i == 5 ? "Conteúdo especial sobre EF Core" : "Texto padrão",
                    i == 5 ? NotePriority.High : NotePriority.Medium,
                    baseTime.AddMinutes(i));
                note.UpdateCategories(new[] { i == 5 ? catBackend : catOther }, baseTime.AddMinutes(i));
                db.Notes.Add(note);
            }

            await db.SaveChangesAsync();
        }

        // Page 1 must show 12 of 14, Page 2 must show 2 of 14.
        var page1Html = await client.GetStringAsync("/Notes?page=1");
        Assert.Contains("Exibindo <strong>12</strong> de <strong>14</strong>", page1Html);
        Assert.Contains("Página 1 de 2", page1Html);

        // Page 2 must show 2 of 14.
        var page2Html = await client.GetStringAsync("/Notes?page=2");
        Assert.Contains("Exibindo <strong>2</strong> de <strong>14</strong>", page2Html);
        Assert.Contains("Página 2 de 2", page2Html);

        // Page beyond TotalPages must clamp to the last valid page instead of showing a false empty state (M1).
        var page99Html = await client.GetStringAsync("/Notes?page=99");
        Assert.Contains("Exibindo <strong>2</strong> de <strong>14</strong>", page99Html);
        Assert.Contains("Página 2 de 2", page99Html);
        Assert.DoesNotContain("Você ainda não possui notas", page99Html);

        // Combined filter: searchTerm + categoryId + priority.
        var filteredHtml = await client.GetStringAsync(
            $"/Notes?searchTerm=EF%20Core&categoryId={catBackend}&priority=High&sortBy=TitleAsc");
        Assert.Contains("Anotação 05", filteredHtml);
        Assert.Contains("Exibindo <strong>1</strong> de <strong>1</strong>", filteredHtml);
        Assert.DoesNotContain("Anotação 01", filteredHtml);
    }

    [Fact]
    public async Task TrashLifecycle_ShouldMoveRestoreDeletePermanentlyAndEmptyOnlyOwnTrash()
    {
        using var clientA = CreateClientNoRedirect();
        var userAId = await RegisterAndSignInAsync(clientA);
        var catAId = await SeedCategoryAsync(userAId, "Importante");

        using var clientB = CreateClientNoRedirect();
        var userBId = await RegisterAndSignInAsync(clientB);

        Guid noteToRestoreId;
        Guid noteToDeletePermanentlyId;
        Guid noteToEmptyTrashId;
        Guid activeNoteAId;
        Guid trashNoteBId;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var now = DateTime.UtcNow;

            var n1 = new Note(userAId, "Nota Restaurável", null, NotePriority.High, now);
            n1.UpdateCategories(new[] { catAId }, now);
            var n2 = new Note(userAId, "Nota Exclusão Definitiva", null, NotePriority.Low, now);
            var n3 = new Note(userAId, "Nota Esvaziar Lixeira", null, NotePriority.Medium, now);
            var n4 = new Note(userAId, "Nota Ativa Preservada", null, NotePriority.Medium, now);

            var nB = new Note(userBId, "Lixeira de B", null, NotePriority.Medium, now);
            nB.MoveToTrash(now);

            db.Notes.AddRange(n1, n2, n3, n4, nB);
            await db.SaveChangesAsync();

            noteToRestoreId = n1.Id;
            noteToDeletePermanentlyId = n2.Id;
            noteToEmptyTrashId = n3.Id;
            activeNoteAId = n4.Id;
            trashNoteBId = nB.Id;
        }

        var tokenA = await GetNotesAntiForgeryTokenAsync(clientA);

        // Move 3 notes of User A to trash.
        Assert.Equal(HttpStatusCode.Redirect, (await PostActionAsync(clientA, $"/Notes/MoveToTrash/{noteToRestoreId}", tokenA)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PostActionAsync(clientA, $"/Notes/MoveToTrash/{noteToDeletePermanentlyId}", tokenA)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PostActionAsync(clientA, $"/Notes/MoveToTrash/{noteToEmptyTrashId}", tokenA)).StatusCode);

        // Trashed notes must not be editable directly (404).
        Assert.Equal(HttpStatusCode.NotFound, (await clientA.GetAsync($"/Notes/Edit/{noteToRestoreId}")).StatusCode);

        // Trash page displays A's trashed notes, never B's.
        var trashHtml = await clientA.GetStringAsync("/Trash");
        Assert.Contains("Nota Restaurável", trashHtml);
        Assert.Contains("Nota Exclusão Definitiva", trashHtml);
        Assert.DoesNotContain("Lixeira de B", trashHtml);

        // Restore note 1 -> back to /Notes with category preserved.
        var restoreResponse = await PostActionAsync(clientA, $"/Trash/Restore/{noteToRestoreId}", tokenA);
        Assert.Equal(HttpStatusCode.Redirect, restoreResponse.StatusCode);

        var restoredDetailsHtml = await clientA.GetStringAsync($"/Notes/Details/{noteToRestoreId}");
        Assert.Contains("Nota Restaurável", restoredDetailsHtml);
        Assert.Contains("Importante", restoredDetailsHtml);

        // Permanently delete note 2.
        var deleteConfirmHtml = await clientA.GetStringAsync($"/Trash/Delete/{noteToDeletePermanentlyId}");
        Assert.Contains("Esta ação é irreversível", deleteConfirmHtml);
        var deletePermResponse = await PostActionAsync(clientA, $"/Trash/Delete/{noteToDeletePermanentlyId}", tokenA);
        Assert.Equal(HttpStatusCode.Redirect, deletePermResponse.StatusCode);

        // Empty remaining trash of User A (removes note 3, keeps active note 4 & restored note 1 & User B's trash).
        var emptyConfirmHtml = await clientA.GetStringAsync("/Trash/Empty");
        Assert.Contains("Esvaziar lixeira", emptyConfirmHtml);
        var emptyResponse = await PostActionAsync(clientA, "/Trash/Empty", tokenA);
        Assert.Equal(HttpStatusCode.Redirect, emptyResponse.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            Assert.True(await db.Notes.AnyAsync(n => n.Id == noteToRestoreId && !n.IsDeleted));
            Assert.True(await db.Notes.AnyAsync(n => n.Id == activeNoteAId && !n.IsDeleted));
            Assert.False(await db.Notes.AnyAsync(n => n.Id == noteToDeletePermanentlyId));
            Assert.False(await db.Notes.AnyAsync(n => n.Id == noteToEmptyTrashId));
            Assert.True(await db.Notes.AnyAsync(n => n.Id == trashNoteBId && n.IsDeleted));
        }
    }

    [Fact]
    public async Task ArchivingLastItemOnPageTwo_ShouldClampToPageOneWithoutFalseEmptyState()
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);

        Guid oldestNoteId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var baseTime = DateTime.UtcNow.AddHours(-2);
            var notes = new List<Note>();
            for (var i = 1; i <= 13; i++)
            {
                notes.Add(new Note(userId, $"Nota Paginada {i:D2}", null, NotePriority.Medium, baseTime.AddMinutes(i)));
            }

            db.Notes.AddRange(notes);
            await db.SaveChangesAsync();
            oldestNoteId = notes[0].Id; // Only item on page 2 when sorted by UpdatedAtDesc.
        }

        var token = await GetNotesAntiForgeryTokenAsync(client);
        using var archiveForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["returnUrl"] = "/Notes?page=2"
        });

        var archiveResponse = await client.PostAsync($"/Notes/Archive/{oldestNoteId}", archiveForm);
        Assert.Equal(HttpStatusCode.Redirect, archiveResponse.StatusCode);
        Assert.Equal("/Notes?page=2", archiveResponse.Headers.Location?.OriginalString);

        // Following redirect to /Notes?page=2 must clamp to page 1 showing the 12 remaining notes.
        var clampedHtml = await client.GetStringAsync("/Notes?page=2");
        Assert.Contains("Exibindo <strong>12</strong> de <strong>12</strong>", clampedHtml);
        Assert.DoesNotContain("Você ainda não possui notas", clampedHtml);

        // Out-of-range page on Trash with items must also clamp cleanly.
        var trashResponse = await PostActionAsync(client, $"/Notes/MoveToTrash/{oldestNoteId}", token);
        Assert.Equal(HttpStatusCode.Redirect, trashResponse.StatusCode);
        var clampedTrashHtml = await client.GetStringAsync("/Trash?page=99");
        Assert.Contains("Nota Paginada 01", clampedTrashHtml);
        Assert.DoesNotContain("Sua lixeira está vazia", clampedTrashHtml);
    }

    [Theory]
    [InlineData("https://evil.example.com/phish")]
    [InlineData("//evil.example.com/phish")]
    public async Task NotesActions_WithUnsafeReturnUrl_ShouldIgnoreExternalUrlAndRedirectLocally(string unsafeReturnUrl)
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);

        Guid noteId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var note = new Note(userId, "Nota ReturnUrl", null, NotePriority.Medium, DateTime.UtcNow);
            db.Notes.Add(note);
            await db.SaveChangesAsync();
            noteId = note.Id;
        }

        var token = await GetNotesAntiForgeryTokenAsync(client);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["returnUrl"] = unsafeReturnUrl
        });

        var pinResponse = await client.PostAsync($"/Notes/Pin/{noteId}", form);
        Assert.Equal(HttpStatusCode.Redirect, pinResponse.StatusCode);
        Assert.Equal("/Notes", pinResponse.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AntiIdor_UserBCannotReadEditModifyRestoreOrDeleteUserANotes()
    {
        using var clientA = CreateClientNoRedirect();
        var userAId = await RegisterAndSignInAsync(clientA);

        Guid activeNoteAId;
        Guid pinnedNoteAId;
        Guid archivedNoteAId;
        Guid trashedNoteAId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var now = DateTime.UtcNow;
            var activeA = new Note(userAId, "Segredo Ativo A", "Privado", NotePriority.High, now);
            var pinnedA = new Note(userAId, "Segredo Fixado A", "Privado", NotePriority.Medium, now);
            pinnedA.Pin(now);
            var archivedA = new Note(userAId, "Segredo Arquivado A", "Privado", NotePriority.Low, now);
            archivedA.Archive(now);
            var trashedA = new Note(userAId, "Segredo Lixeira A", "Privado", NotePriority.Low, now);
            trashedA.MoveToTrash(now);

            db.Notes.AddRange(activeA, pinnedA, archivedA, trashedA);
            await db.SaveChangesAsync();

            activeNoteAId = activeA.Id;
            pinnedNoteAId = pinnedA.Id;
            archivedNoteAId = archivedA.Id;
            trashedNoteAId = trashedA.Id;
        }

        using var clientB = CreateClientNoRedirect();
        await RegisterAndSignInAsync(clientB);
        var tokenB = await GetNotesAntiForgeryTokenAsync(clientB);

        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/Notes/Details/{activeNoteAId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/Notes/Edit/{activeNoteAId}")).StatusCode);

        using var postEditForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenB,
            ["Id"] = activeNoteAId.ToString(),
            ["Title"] = "Hackeada por B",
            ["Description"] = "Alterada",
            ["Priority"] = NotePriority.Low.ToString()
        });
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PostAsync($"/Notes/Edit/{activeNoteAId}", postEditForm)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await PostActionAsync(clientB, $"/Notes/Pin/{activeNoteAId}", tokenB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostActionAsync(clientB, $"/Notes/Unpin/{pinnedNoteAId}", tokenB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostActionAsync(clientB, $"/Notes/Archive/{activeNoteAId}", tokenB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostActionAsync(clientB, $"/Notes/Unarchive/{archivedNoteAId}", tokenB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostActionAsync(clientB, $"/Notes/MoveToTrash/{activeNoteAId}", tokenB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostActionAsync(clientB, $"/Trash/Restore/{trashedNoteAId}", tokenB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/Trash/Delete/{trashedNoteAId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostActionAsync(clientB, $"/Trash/Delete/{trashedNoteAId}", tokenB)).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var activeA = await db.Notes.SingleAsync(n => n.Id == activeNoteAId);
            var pinnedA = await db.Notes.SingleAsync(n => n.Id == pinnedNoteAId);
            var archivedA = await db.Notes.SingleAsync(n => n.Id == archivedNoteAId);
            var trashedA = await db.Notes.SingleAsync(n => n.Id == trashedNoteAId);
            Assert.Equal("Segredo Ativo A", activeA.Title);
            Assert.False(activeA.IsPinned);
            Assert.False(activeA.IsArchived);
            Assert.False(activeA.IsDeleted);
            Assert.True(pinnedA.IsPinned);
            Assert.True(archivedA.IsArchived);
            Assert.True(trashedA.IsDeleted);
        }
    }

    [Fact]
    public async Task MutatingNoteAndTrashPostsWithoutAntiForgeryToken_ShouldReturnBadRequest()
    {
        using var client = CreateClientNoRedirect();
        await RegisterAndSignInAsync(client);

        using var createForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Title"] = "Sem CSRF",
            ["Priority"] = "Medium"
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/Notes/Create", createForm)).StatusCode);

        using var emptyForm = new FormUrlEncodedContent(Array.Empty<KeyValuePair<string, string>>());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/Trash/Empty", emptyForm)).StatusCode);
    }

    [Fact]
    public async Task NoteAppearanceAndKeepLayout_ShouldRenderSidebarSearchColorPatternAndEnforceAntiIdor()
    {
        using var clientA = CreateClientNoRedirect();
        using var clientB = CreateClientNoRedirect();
        var userAId = await RegisterAndSignInAsync(clientA);
        await RegisterAndSignInAsync(clientB);

        var categoryId = await SeedCategoryAsync(userAId, "Compras");

        var tokenA = await GetNotesAntiForgeryTokenAsync(clientA);
        using var createForm = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", tokenA),
            new("Title", "Nota Personalizada"),
            new("Description", "Com cor e fundo"),
            new("Priority", NotePriority.High.ToString()),
            new("Color", NoteColor.Mint.ToString()),
            new("BackgroundPattern", NoteBackgroundPattern.Dots.ToString()),
            new("SelectedCategoryIds", categoryId.ToString())
        });

        var createResponse = await clientA.PostAsync("/Notes/Create", createForm);
        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);

        var notesHtml = await clientA.GetStringAsync("/Notes");
        Assert.Contains("vk-sidebar", notesHtml);
        Assert.Contains("Pesquisar notas...", notesHtml);
        Assert.Contains("Criar uma nota rápida...", notesHtml);
        Assert.Contains("Compras", notesHtml);
        Assert.Contains("note-color-mint", notesHtml);
        Assert.Contains("note-pattern-dots", notesHtml);

        // Sidebar isolation: User B must not see User A's categories, nor preselect them on Create.
        var notesHtmlB = await clientB.GetStringAsync("/Notes");
        Assert.DoesNotContain("Compras", notesHtmlB);
        var createHtmlBWithForeignCategory = await clientB.GetStringAsync($"/Notes/Create?categoryId={categoryId}");
        Assert.DoesNotContain(categoryId.ToString(), createHtmlBWithForeignCategory);

        // Quick-note composer must not emit hidden SelectedCategoryIds for unknown/unowned categoryId.
        var notesWithUnknownCategoryHtml = await clientA.GetStringAsync($"/Notes?categoryId={Guid.CreateVersion7()}");
        Assert.DoesNotContain("name=\"SelectedCategoryIds\"", notesWithUnknownCategoryHtml);

        Guid noteId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var createdNote = await db.Notes.SingleAsync(n => n.UserId == userAId && n.Title == "Nota Personalizada");
            Assert.Equal(NoteColor.Mint, createdNote.Color);
            Assert.Equal(NoteBackgroundPattern.Dots, createdNote.BackgroundPattern);
            noteId = createdNote.Id;
        }

        var detailsHtml = await clientA.GetStringAsync($"/Notes/Details/{noteId}");
        Assert.Contains("note-color-mint", detailsHtml);
        Assert.Contains("note-pattern-dots", detailsHtml);

        // Quick appearance update via POST with CSRF works for owner.
        using var updateAppearanceForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenA,
            ["color"] = NoteColor.Sky.ToString(),
            ["backgroundPattern"] = NoteBackgroundPattern.Waves.ToString(),
            ["returnUrl"] = "/Notes"
        });
        var updateResponse = await clientA.PostAsync($"/Notes/UpdateAppearance/{noteId}", updateAppearanceForm);
        Assert.Equal(HttpStatusCode.Redirect, updateResponse.StatusCode);
        Assert.Equal("/Notes", updateResponse.Headers.Location?.OriginalString);

        // Malformed color/pattern values must NOT silently reset appearance to Default/None.
        using var malformedAppearanceForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenA,
            ["color"] = "CorInvalida",
            ["backgroundPattern"] = "PadraoInvalido",
            ["returnUrl"] = "https://evil.example.com/phish"
        });
        var malformedResponse = await clientA.PostAsync($"/Notes/UpdateAppearance/{noteId}", malformedAppearanceForm);
        Assert.Equal(HttpStatusCode.Redirect, malformedResponse.StatusCode);
        Assert.Equal("/Notes", malformedResponse.Headers.Location?.OriginalString);

        // Anti-CSRF check on UpdateAppearance.
        using var noCsrfForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["color"] = NoteColor.Coral.ToString(),
            ["backgroundPattern"] = NoteBackgroundPattern.Grid.ToString()
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await clientA.PostAsync($"/Notes/UpdateAppearance/{noteId}", noCsrfForm)).StatusCode);

        // Anti-IDOR check: User B cannot alter User A's note appearance.
        var tokenB = await GetNotesAntiForgeryTokenAsync(clientB);
        using var idorForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenB,
            ["color"] = NoteColor.Coral.ToString(),
            ["backgroundPattern"] = NoteBackgroundPattern.Lines.ToString()
        });
        var idorResponse = await clientB.PostAsync($"/Notes/UpdateAppearance/{noteId}", idorForm);
        Assert.Equal(HttpStatusCode.NotFound, idorResponse.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var persisted = await db.Notes.SingleAsync(n => n.Id == noteId);
            Assert.Equal(NoteColor.Sky, persisted.Color);
            Assert.Equal(NoteBackgroundPattern.Waves, persisted.BackgroundPattern);
        }

        // Moving to trash preserves visual appearance on /Trash and rejects UpdateAppearance (404).
        var moveToTrashResponse = await PostActionAsync(clientA, $"/Notes/MoveToTrash/{noteId}", tokenA);
        Assert.Equal(HttpStatusCode.Redirect, moveToTrashResponse.StatusCode);

        var trashHtml = await clientA.GetStringAsync("/Trash");
        Assert.Contains("note-color-sky", trashHtml);
        Assert.Contains("note-pattern-waves", trashHtml);

        var trashedAppearanceResponse = await clientA.PostAsync($"/Notes/UpdateAppearance/{noteId}", updateAppearanceForm);
        Assert.Equal(HttpStatusCode.NotFound, trashedAppearanceResponse.StatusCode);
    }

    [Fact]
    public async Task ReorderNotes_ShouldPersistCustomOrderEnforceCsrfAntiIdorAndGroupIntegrity()
    {
        using var clientA = CreateClientNoRedirect();
        using var clientB = CreateClientNoRedirect();
        var userAId = await RegisterAndSignInAsync(clientA);
        await RegisterAndSignInAsync(clientB);

        Guid noteAId;
        Guid noteBId;
        Guid noteCId;
        Guid pinnedNoteId;
        Guid trashedNoteId;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var t0 = DateTime.UtcNow.AddMinutes(-30);
            var nA = new Note(userAId, "Ordem Alfa", null, NotePriority.Medium, t0);
            var nB = new Note(userAId, "Ordem Beta", null, NotePriority.Medium, t0.AddMinutes(1));
            var nC = new Note(userAId, "Ordem Gama", null, NotePriority.Medium, t0.AddMinutes(2));
            var nPinned = new Note(userAId, "Ordem Fixada", null, NotePriority.High, t0.AddMinutes(3));
            nPinned.Pin(t0.AddMinutes(3));
            var nTrash = new Note(userAId, "Ordem Lixeira", null, NotePriority.Low, t0.AddMinutes(4));
            nTrash.MoveToTrash(t0.AddMinutes(4));

            db.Notes.AddRange(nA, nB, nC, nPinned, nTrash);
            await db.SaveChangesAsync();

            noteAId = nA.Id;
            noteBId = nB.Id;
            noteCId = nC.Id;
            pinnedNoteId = nPinned.Id;
            trashedNoteId = nTrash.Id;
        }

        // Initial page must expose sortable grid and CSRF token for reordering.
        var initialHtml = await clientA.GetStringAsync("/Notes");
        Assert.Contains("data-vkeeper-sortable=\"true\"", initialHtml);
        Assert.Contains("vkReorderAntiforgeryForm", initialHtml);
        Assert.True(initialHtml.IndexOf("Ordem Gama", StringComparison.Ordinal) < initialHtml.IndexOf("Ordem Alfa", StringComparison.Ordinal));

        var csrfTokenA = AntiForgeryHelper.ExtractRequestVerificationToken(initialHtml);

        // 1. Missing CSRF header must return 400 BadRequest.
        using (var noCsrfRequest = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { noteAId, noteCId, noteBId }, isPinnedGroup = false, isArchivedView = false })
        })
        {
            var noCsrfResponse = await clientA.SendAsync(noCsrfRequest);
            Assert.Equal(HttpStatusCode.BadRequest, noCsrfResponse.StatusCode);
        }

        // 2. Valid reorder persists custom order across reloads.
        using (var reorderRequest = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { noteAId, noteCId, noteBId }, isPinnedGroup = false, isArchivedView = false })
        })
        {
            reorderRequest.Headers.Add("RequestVerificationToken", csrfTokenA);
            var reorderResponse = await clientA.SendAsync(reorderRequest);
            Assert.Equal(HttpStatusCode.OK, reorderResponse.StatusCode);
        }

        var reorderedHtml = await clientA.GetStringAsync("/Notes");
        var posA = reorderedHtml.IndexOf("Ordem Alfa", StringComparison.Ordinal);
        var posC = reorderedHtml.IndexOf("Ordem Gama", StringComparison.Ordinal);
        var posB = reorderedHtml.IndexOf("Ordem Beta", StringComparison.Ordinal);
        Assert.True(posA >= 0 && posC > posA && posB > posC);

        // 3. Mixing pinned and unpinned notes must return 400 BadRequest.
        using (var mixedRequest = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { noteAId, pinnedNoteId }, isPinnedGroup = false, isArchivedView = false })
        })
        {
            mixedRequest.Headers.Add("RequestVerificationToken", csrfTokenA);
            var mixedResponse = await clientA.SendAsync(mixedRequest);
            Assert.Equal(HttpStatusCode.BadRequest, mixedResponse.StatusCode);
        }

        // 4. Reordering a trashed note must return 404 NotFound.
        using (var trashRequest = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { noteAId, trashedNoteId }, isPinnedGroup = false, isArchivedView = false })
        })
        {
            trashRequest.Headers.Add("RequestVerificationToken", csrfTokenA);
            var trashResponse = await clientA.SendAsync(trashRequest);
            Assert.Equal(HttpStatusCode.NotFound, trashResponse.StatusCode);
        }

        // 5. Anti-IDOR: User B cannot reorder User A's notes.
        var csrfTokenB = await GetNotesAntiForgeryTokenAsync(clientB);
        using (var idorRequest = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { noteBId, noteAId }, isPinnedGroup = false, isArchivedView = false })
        })
        {
            idorRequest.Headers.Add("RequestVerificationToken", csrfTokenB);
            var idorResponse = await clientB.SendAsync(idorRequest);
            Assert.Equal(HttpStatusCode.NotFound, idorResponse.StatusCode);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            Assert.Equal(1, (await db.Notes.SingleAsync(n => n.Id == noteAId)).SortOrder);
            Assert.Equal(2, (await db.Notes.SingleAsync(n => n.Id == noteCId)).SortOrder);
            Assert.Equal(3, (await db.Notes.SingleAsync(n => n.Id == noteBId)).SortOrder);
        }

        // 6. Anonymous JSON request to Reorder must return 401 Unauthorized (never 200 HTML redirect).
        using (var anonClient = CreateClientNoRedirect())
        using (var anonRequest = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { noteAId }, isPinnedGroup = false, isArchivedView = false })
        })
        {
            anonRequest.Headers.Add("Accept", "application/json");
            anonRequest.Headers.Add("X-Requested-With", "XMLHttpRequest");
            var anonResponse = await anonClient.SendAsync(anonRequest);
            Assert.Equal(HttpStatusCode.Unauthorized, anonResponse.StatusCode);
        }

        // 7. Invalid payloads (empty, Guid.Empty, duplicate) must return 400 BadRequest.
        foreach (var invalidIds in new[] { Array.Empty<Guid>(), new[] { Guid.Empty }, new[] { noteAId, noteAId } })
        {
            using var invalidReq = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
            {
                Content = JsonContent.Create(new { orderedNoteIds = invalidIds, isPinnedGroup = false, isArchivedView = false })
            };
            invalidReq.Headers.Add("RequestVerificationToken", csrfTokenA);
            var invalidResp = await clientA.SendAsync(invalidReq);
            Assert.Equal(HttpStatusCode.BadRequest, invalidResp.StatusCode);
        }
    }

    [Fact]
    public async Task ReorderNotes_WithPaginatedNotesAndArchivedView_ShouldKeepPageTwoIntactAndPersistArchivedOrder()
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);

        var activeIds = new List<Guid>();
        Guid archived1Id;
        Guid archived2Id;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var t0 = DateTime.UtcNow.AddHours(-2);

            for (var i = 1; i <= 13; i++)
            {
                var note = new Note(userId, $"PagReorder {i:D2}", null, NotePriority.Medium, t0.AddMinutes(i));
                db.Notes.Add(note);
                activeIds.Add(note.Id);
            }

            var arq1 = new Note(userId, "Arquivada Ordem 1", null, NotePriority.Low, t0.AddMinutes(20));
            arq1.Archive(t0.AddMinutes(20));
            var arq2 = new Note(userId, "Arquivada Ordem 2", null, NotePriority.Low, t0.AddMinutes(21));
            arq2.Archive(t0.AddMinutes(21));
            db.Notes.AddRange(arq1, arq2);
            await db.SaveChangesAsync();

            archived1Id = arq1.Id;
            archived2Id = arq2.Id;
        }

        var token = await GetNotesAntiForgeryTokenAsync(client);

        // Page 1 shows PagReorder 13..02; reorder swapping 12 ahead of 13.
        var page1NewOrder = new List<Guid> { activeIds[11], activeIds[12] };
        page1NewOrder.AddRange(activeIds.Skip(1).Take(10).Reverse());

        using (var req = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = page1NewOrder, isPinnedGroup = false, isArchivedView = false })
        })
        {
            req.Headers.Add("RequestVerificationToken", token);
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // Regression check for A1: PagReorder 01 must remain on Page 2 (never jump to Page 1).
        var page1Html = await client.GetStringAsync("/Notes?page=1");
        Assert.DoesNotContain("PagReorder 01", page1Html);
        Assert.True(page1Html.IndexOf("PagReorder 12", StringComparison.Ordinal) < page1Html.IndexOf("PagReorder 13", StringComparison.Ordinal));

        var page2Html = await client.GetStringAsync("/Notes?page=2");
        Assert.Contains("PagReorder 01", page2Html);

        // Archived notes reorder must persist in /Notes/Archived.
        using (var arqReq = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { archived1Id, archived2Id }, isPinnedGroup = false, isArchivedView = true })
        })
        {
            arqReq.Headers.Add("RequestVerificationToken", token);
            var arqResp = await client.SendAsync(arqReq);
            Assert.Equal(HttpStatusCode.OK, arqResp.StatusCode);
        }

        var archivedHtml = await client.GetStringAsync("/Notes/Archived");
        Assert.True(archivedHtml.IndexOf("Arquivada Ordem 1", StringComparison.Ordinal) < archivedHtml.IndexOf("Arquivada Ordem 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChecklistNote_EndToEnd_ShouldCreateSearchToggleEditAndEnforceCsrfAntiIdor()
    {
        using var clientA = CreateClientNoRedirect();
        using var clientB = CreateClientNoRedirect();
        var userAId = await RegisterAndSignInAsync(clientA);
        await RegisterAndSignInAsync(clientB);

        var tokenA = await GetNotesAntiForgeryTokenAsync(clientA);

        // 1. Create Checklist note via form POST.
        using var createForm = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", tokenA),
            new("Title", "Lista de compras"),
            new("Type", NoteType.Checklist.ToString()),
            new("Priority", NotePriority.High.ToString()),
            new("Color", NoteColor.Sand.ToString()),
            new("BackgroundPattern", NoteBackgroundPattern.None.ToString()),
            new("ChecklistItems[0].Text", "Leite integral"),
            new("ChecklistItems[0].IsChecked", "false"),
            new("ChecklistItems[1].Text", "Pão francês"),
            new("ChecklistItems[1].IsChecked", "false"),
            new("ChecklistItems[2].Text", "Café moído"),
            new("ChecklistItems[2].IsChecked", "true")
        });

        var createResponse = await clientA.PostAsync("/Notes/Create", createForm);
        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);

        Guid noteId;
        Guid leiteItemId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var note = await db.Notes
                .Include(n => n.ChecklistItems)
                .SingleAsync(n => n.UserId == userAId && n.Title == "Lista de compras");

            Assert.Equal(NoteType.Checklist, note.Type);
            Assert.Equal(3, note.ChecklistItems.Count);
            noteId = note.Id;
            leiteItemId = note.ChecklistItems.Single(i => i.Text == "Leite integral").Id;
        }

        // 2. Verify list rendering + navbar adjustments (V badge and ms-auto) + search matching checklist item text.
        var notesHtml = await clientA.GetStringAsync("/Notes");
        Assert.Contains("Lista (1/3)", notesHtml);
        Assert.Contains("Leite integral", notesHtml);
        Assert.Contains("vk-brand-badge fw-bold", notesHtml);
        Assert.Contains("flex-shrink-0 ms-auto", notesHtml);

        var searchHtml = await clientA.GetStringAsync("/Notes?searchTerm=Caf");
        Assert.Contains("Lista de compras", searchHtml);

        // 3. Toggle checklist item: CSRF required, anonymous gets 401, User B gets 404 (anti-IDOR), User A gets 200.
        using (var noCsrf = new HttpRequestMessage(HttpMethod.Post, "/Notes/ToggleChecklistItem")
        {
            Content = JsonContent.Create(new { noteId, itemId = leiteItemId, isChecked = true })
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await clientA.SendAsync(noCsrf)).StatusCode);
        }

        using (var anonClient = CreateClientNoRedirect())
        using (var anonReq = new HttpRequestMessage(HttpMethod.Post, "/Notes/ToggleChecklistItem")
        {
            Content = JsonContent.Create(new { noteId, itemId = leiteItemId, isChecked = true })
        })
        {
            anonReq.Headers.Add("Accept", "application/json");
            anonReq.Headers.Add("X-Requested-With", "XMLHttpRequest");
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.SendAsync(anonReq)).StatusCode);
        }

        var tokenB = await GetNotesAntiForgeryTokenAsync(clientB);
        using (var idorReq = new HttpRequestMessage(HttpMethod.Post, "/Notes/ToggleChecklistItem")
        {
            Content = JsonContent.Create(new { noteId, itemId = leiteItemId, isChecked = true })
        })
        {
            idorReq.Headers.Add("RequestVerificationToken", tokenB);
            Assert.Equal(HttpStatusCode.NotFound, (await clientB.SendAsync(idorReq)).StatusCode);
        }

        var listCsrfToken = AntiForgeryHelper.ExtractRequestVerificationToken(notesHtml);
        using (var toggleReq = new HttpRequestMessage(HttpMethod.Post, "/Notes/ToggleChecklistItem")
        {
            Content = JsonContent.Create(new { noteId, itemId = leiteItemId, isChecked = true })
        })
        {
            toggleReq.Headers.Add("RequestVerificationToken", listCsrfToken);
            var toggleResp = await clientA.SendAsync(toggleReq);
            Assert.Equal(HttpStatusCode.OK, toggleResp.StatusCode);
        }

        var detailsHtml = await clientA.GetStringAsync($"/Notes/Details/{noteId}");
        Assert.Contains("2 de 3 concluídos", detailsHtml);
        Assert.Contains("vk-checklist-item-done", detailsHtml);

        // 4. Edit checklist replaces items cleanly in SQL Server.
        var editHtml = await clientA.GetStringAsync($"/Notes/Edit/{noteId}");
        var editToken = AntiForgeryHelper.ExtractRequestVerificationToken(editHtml);
        using var editForm = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", editToken),
            new("Id", noteId.ToString()),
            new("Title", "Lista de compras atualizada"),
            new("Type", NoteType.Checklist.ToString()),
            new("Priority", NotePriority.Medium.ToString()),
            new("Color", NoteColor.Mint.ToString()),
            new("BackgroundPattern", NoteBackgroundPattern.None.ToString()),
            new("ChecklistItems[0].Text", "Arroz"),
            new("ChecklistItems[0].IsChecked", "false"),
            new("ChecklistItems[1].Text", "Feijão"),
            new("ChecklistItems[1].IsChecked", "true")
        });

        var editResponse = await clientA.PostAsync($"/Notes/Edit/{noteId}", editForm);
        Assert.Equal(HttpStatusCode.Redirect, editResponse.StatusCode);

        Guid arrozItemId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var updatedNote = await db.Notes
                .Include(n => n.ChecklistItems)
                .SingleAsync(n => n.Id == noteId);
            Assert.Equal(2, updatedNote.ChecklistItems.Count);
            Assert.Contains(updatedNote.ChecklistItems, i => i.Text == "Arroz" && !i.IsChecked);
            Assert.Contains(updatedNote.ChecklistItems, i => i.Text == "Feijão" && i.IsChecked);
            arrozItemId = updatedNote.ChecklistItems.Single(i => i.Text == "Arroz").Id;
        }

        // 5. Trashed checklist renders read-only preview on /Trash and rejects ToggleChecklistItem (404).
        var trashResp = await PostActionAsync(clientA, $"/Notes/MoveToTrash/{noteId}", listCsrfToken);
        Assert.Equal(HttpStatusCode.Redirect, trashResp.StatusCode);

        var trashHtml = await clientA.GetStringAsync("/Trash");
        Assert.Contains("Arroz", trashHtml);
        Assert.Contains("Feijão", trashHtml);

        using (var trashToggleReq = new HttpRequestMessage(HttpMethod.Post, "/Notes/ToggleChecklistItem")
        {
            Content = JsonContent.Create(new { noteId, itemId = arrozItemId, isChecked = true })
        })
        {
            trashToggleReq.Headers.Add("RequestVerificationToken", listCsrfToken);
            Assert.Equal(HttpStatusCode.NotFound, (await clientA.SendAsync(trashToggleReq)).StatusCode);
        }
    }

    [Fact]
    public async Task BrowserFormPayloads_TextWithEmptyChecklistRow_EmptyChecklist_ConversionAndXssEncoding_ShouldWorkCleanly()
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);
        var token = await GetNotesAntiForgeryTokenAsync(client);

        // 1. Regression C1: Realistic browser POST for a Text note ALWAYS submits ChecklistItems[0].Text="".
        using (var textWithHiddenEmptyItem = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token),
            new("Title", "Nota de Texto Realista"),
            new("Type", NoteType.Text.ToString()),
            new("Description", "Conteúdo salvo normalmente"),
            new("Priority", NotePriority.Medium.ToString()),
            new("Color", NoteColor.Default.ToString()),
            new("BackgroundPattern", NoteBackgroundPattern.None.ToString()),
            new("ChecklistItems[0].Text", "")
        }))
        {
            var resp = await client.PostAsync("/Notes/Create", textWithHiddenEmptyItem);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        }

        // 2. Checklist note with mixed blank rows and XSS payload + an empty checklist note must both succeed.
        var xssPayload = "<script>alert('xss')</script>";
        using (var checklistWithBlanksAndXss = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token),
            new("Title", "Lista Segura"),
            new("Type", NoteType.Checklist.ToString()),
            new("Priority", NotePriority.High.ToString()),
            new("Color", NoteColor.Sky.ToString()),
            new("BackgroundPattern", NoteBackgroundPattern.None.ToString()),
            new("ChecklistItems[0].Text", ""),
            new("ChecklistItems[1].Text", xssPayload),
            new("ChecklistItems[2].Text", "   ")
        }))
        {
            var resp = await client.PostAsync("/Notes/Create", checklistWithBlanksAndXss);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        }

        using (var emptyChecklist = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token),
            new("Title", "Lista Sem Itens"),
            new("Type", NoteType.Checklist.ToString()),
            new("Priority", NotePriority.Low.ToString()),
            new("ChecklistItems[0].Text", "")
        }))
        {
            var resp = await client.PostAsync("/Notes/Create", emptyChecklist);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        }

        Guid checklistNoteId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            Assert.True(await db.Notes.AnyAsync(n => n.UserId == userId && n.Title == "Nota de Texto Realista" && n.Type == NoteType.Text));
            Assert.True(await db.Notes.AnyAsync(n => n.UserId == userId && n.Title == "Lista Sem Itens" && n.Type == NoteType.Checklist));
            var xssNote = await db.Notes.Include(n => n.ChecklistItems).SingleAsync(n => n.UserId == userId && n.Title == "Lista Segura");
            var singleItem = Assert.Single(xssNote.ChecklistItems);
            Assert.Equal(xssPayload, singleItem.Text);
            checklistNoteId = xssNote.Id;
        }

        // 3. Anti-XSS encoding across /Notes, /Notes/Details/{id} (and confirm single badge in Details!).
        var listHtml = await client.GetStringAsync("/Notes");
        Assert.DoesNotContain(xssPayload, listHtml);
        Assert.Contains("&lt;script&gt;alert(&#x27;xss&#x27;)&lt;/script&gt;", listHtml);

        var detailsHtml = await client.GetStringAsync($"/Notes/Details/{checklistNoteId}");
        Assert.DoesNotContain(xssPayload, detailsHtml);
        Assert.Contains("&lt;script&gt;alert(&#x27;xss&#x27;)&lt;/script&gt;", detailsHtml);
        var badgeOccurrences = detailsHtml.Split("data-vkeeper-checklist-badge", StringSplitOptions.None).Length - 1;
        Assert.Equal(1, badgeOccurrences);

        // 4. Move to trash, verify XSS encoding on /Trash, then restore and convert Checklist -> Text removing DB rows.
        var listCsrf = AntiForgeryHelper.ExtractRequestVerificationToken(listHtml);
        await PostActionAsync(client, $"/Notes/MoveToTrash/{checklistNoteId}", listCsrf);
        var trashHtml = await client.GetStringAsync("/Trash");
        Assert.DoesNotContain(xssPayload, trashHtml);
        Assert.Contains("&lt;script&gt;alert(&#x27;xss&#x27;)&lt;/script&gt;", trashHtml);

        await PostActionAsync(client, $"/Trash/Restore/{checklistNoteId}", listCsrf);

        var editHtml = await client.GetStringAsync($"/Notes/Edit/{checklistNoteId}");
        var editToken = AntiForgeryHelper.ExtractRequestVerificationToken(editHtml);
        using (var convertToTextForm = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", editToken),
            new("Id", checklistNoteId.ToString()),
            new("Title", "Convertida para Texto"),
            new("Type", NoteType.Text.ToString()),
            new("Description", "Agora é nota de texto"),
            new("Priority", NotePriority.Medium.ToString()),
            new("Color", NoteColor.Default.ToString()),
            new("BackgroundPattern", NoteBackgroundPattern.None.ToString()),
            new("ChecklistItems[0].Text", "")
        }))
        {
            var convertResp = await client.PostAsync($"/Notes/Edit/{checklistNoteId}", convertToTextForm);
            Assert.Equal(HttpStatusCode.Redirect, convertResp.StatusCode);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var convertedNote = await db.Notes.SingleAsync(n => n.Id == checklistNoteId);
            Assert.Equal(NoteType.Text, convertedNote.Type);
            Assert.Equal("Agora é nota de texto", convertedNote.Description);
            Assert.Equal(0, await db.NoteChecklistItems.CountAsync(i => i.NoteId == checklistNoteId));
        }
    }

    [Fact]
    public async Task AuthenticatedLayout_ShouldRenderFullSidebarNavigationInBothDesktopAndMobileDrawers()
    {
        using var client = CreateClientNoRedirect();
        var userId = await RegisterAndSignInAsync(client);
        await SeedCategoryAsync(userId, "Academia Mobile");

        var html = await client.GetStringAsync("/Notes");

        var desktopStart = html.IndexOf("id=\"desktopSidebar\"", StringComparison.Ordinal);
        var mobileStart = html.IndexOf("id=\"mobileSidebar\"", StringComparison.Ordinal);
        var mainStart = html.IndexOf("class=\"vk-main", StringComparison.Ordinal);

        Assert.True(desktopStart > 0 && mobileStart > desktopStart && mainStart > mobileStart);

        var desktopHtml = html[desktopStart..mobileStart];
        var mobileHtml = html[mobileStart..mainStart];

        foreach (var drawerHtml in new[] { desktopHtml, mobileHtml })
        {
            Assert.Contains("/Notes/Shared", drawerHtml);
            Assert.Contains("Compartilhadas", drawerHtml);
            Assert.Contains("/Notes/Archived", drawerHtml);
            Assert.Contains("Arquivadas", drawerHtml);
            Assert.Contains("/Trash", drawerHtml);
            Assert.Contains("Lixeira", drawerHtml);
            Assert.Contains("Academia Mobile", drawerHtml);
            Assert.Contains("/Categories", drawerHtml);
            Assert.Contains("Gerenciar categorias", drawerHtml);
        }
    }

    private HttpClient CreateClientNoRedirect()
    {
        return _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
    }

    private async Task<Guid> RegisterAndSignInAsync(HttpClient client)
    {
        var email = $"notes-{Guid.NewGuid():N}@vkeeper.local";
        var getHtml = await client.GetStringAsync("/Account/Register");
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(getHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["DisplayName"] = "Usuario Notas",
            ["Email"] = email,
            ["Password"] = "SenhaForte1",
            ["ConfirmPassword"] = "SenhaForte1"
        });

        var response = await client.PostAsync("/Account/Register", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        return user.Id;
    }

    private async Task<Guid> SeedCategoryAsync(Guid userId, string title)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
        var category = new Category(userId, title, DateTime.UtcNow);
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private static async Task<string> GetNotesAntiForgeryTokenAsync(HttpClient client)
    {
        var html = await client.GetStringAsync("/Notes/Create");
        return AntiForgeryHelper.ExtractRequestVerificationToken(html);
    }

    private static async Task<HttpResponseMessage> CreateNoteAsync(
        HttpClient client,
        string title,
        string? description,
        NotePriority priority,
        IEnumerable<Guid> categoryIds)
    {
        var token = await GetNotesAntiForgeryTokenAsync(client);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token),
            new("Title", title),
            new("Description", description ?? string.Empty),
            new("Priority", priority.ToString())
        };

        foreach (var categoryId in categoryIds)
        {
            fields.Add(new("SelectedCategoryIds", categoryId.ToString()));
        }

        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync("/Notes/Create", form);
    }

    private static async Task<HttpResponseMessage> EditNoteAsync(
        HttpClient client,
        Guid noteId,
        string title,
        string? description,
        NotePriority priority,
        IEnumerable<Guid> categoryIds)
    {
        var editHtml = await client.GetStringAsync($"/Notes/Edit/{noteId}");
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(editHtml);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token),
            new("Id", noteId.ToString()),
            new("Title", title),
            new("Description", description ?? string.Empty),
            new("Priority", priority.ToString())
        };

        foreach (var categoryId in categoryIds)
        {
            fields.Add(new("SelectedCategoryIds", categoryId.ToString()));
        }

        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync($"/Notes/Edit/{noteId}", form);
    }

    private static async Task<HttpResponseMessage> PostActionAsync(HttpClient client, string url, string token)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        });

        return await client.PostAsync(url, form);
    }
}
