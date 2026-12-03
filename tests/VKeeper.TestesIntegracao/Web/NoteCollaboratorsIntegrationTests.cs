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
public sealed class NoteCollaboratorsIntegrationTests
{
    private readonly VKeeperWebApplicationFactory _factory;

    public NoteCollaboratorsIntegrationTests(VKeeperWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SharedNotesRoute_WhenAnonymous_ShouldRedirectToLogin()
    {
        using var client = CreateClientNoRedirect();

        var response = await client.GetAsync("/Notes/Shared");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ExistingUserCollaborationFlow_ShouldEnforcePermissionsChecklistEditAndLeave()
    {
        using var ownerClient = CreateClientNoRedirect();
        using var collabClient = CreateClientNoRedirect();
        using var strangerClient = CreateClientNoRedirect();

        var (ownerId, ownerEmail) = await RegisterAndSignInAsync(ownerClient, "Ana Proprietária");
        var (collabId, collabEmail) = await RegisterAndSignInAsync(collabClient, "Bruno Colaborador");
        var (strangerId, _) = await RegisterAndSignInAsync(strangerClient, "Carla Estranha");

        var ownerCategoryId = await SeedCategoryAsync(ownerId, "Categoria Privada Ana");
        var collabCategoryId = await SeedCategoryAsync(collabId, "Categoria Bruno");
        var (noteId, itemId) = await SeedChecklistNoteAsync(ownerId, "Lista de Compras Compartilhada", "Arroz", ownerCategoryId);

        _factory.EmailService.Clear();

        // 1. Owner adds existing user as collaborator.
        var addResponse = await PostAddCollaboratorAsync(ownerClient, noteId, collabEmail);
        Assert.Equal(HttpStatusCode.Redirect, addResponse.StatusCode);
        Assert.Equal($"/Notes/Details/{noteId}", addResponse.Headers.Location?.OriginalString);

        var sentInvite = _factory.EmailService.GetLatestInvitationFor(collabEmail);
        Assert.NotNull(sentInvite);
        Assert.True(sentInvite.RecipientHasAccount);
        Assert.Contains("/Invites/Open/", sentInvite.InviteUrl);
        Assert.DoesNotContain(collabEmail, sentInvite.InviteUrl, StringComparison.OrdinalIgnoreCase);

        // 2. Collaborator sees the shared note in /Notes and /Notes/Shared, without owner's private category.
        var collabIndexHtml = await (await collabClient.GetAsync("/Notes")).Content.ReadAsStringAsync();
        Assert.Contains("Compartilhadas comigo", collabIndexHtml);
        Assert.Contains("Lista de Compras Compartilhada", collabIndexHtml);
        Assert.Contains("Compartilhada por Ana Proprietária", collabIndexHtml);
        Assert.DoesNotContain("Categoria Privada Ana", collabIndexHtml);

        var collabSharedHtml = await (await collabClient.GetAsync("/Notes/Shared")).Content.ReadAsStringAsync();
        Assert.Contains("Lista de Compras Compartilhada", collabSharedHtml);

        // 3. Collaborator opens invitation link -> no-store/no-referrer headers and redirect straight to Details.
        var invitePath = new Uri(sentInvite.InviteUrl).PathAndQuery;
        var openInvite = await collabClient.GetAsync(invitePath);
        Assert.Equal(HttpStatusCode.Redirect, openInvite.StatusCode);
        Assert.Equal($"/Notes/Details/{noteId}", openInvite.Headers.Location?.OriginalString);
        AssertNoStoreAndNoReferrer(openInvite);

        // 4. Collaborator toggles checklist item via JSON endpoint with CSRF.
        var detailsPage = await collabClient.GetAsync($"/Notes/Details/{noteId}");
        Assert.Equal(HttpStatusCode.OK, detailsPage.StatusCode);
        var detailsHtml = await detailsPage.Content.ReadAsStringAsync();
        Assert.Contains("Sair da nota compartilhada", detailsHtml);
        Assert.DoesNotContain("Mover para lixeira", detailsHtml);
        Assert.DoesNotContain("Adicionar colaborador", detailsHtml);

        var csrfToken = AntiForgeryHelper.ExtractRequestVerificationToken(detailsHtml);
        using var toggleRequest = new HttpRequestMessage(HttpMethod.Post, "/Notes/ToggleChecklistItem")
        {
            Content = JsonContent.Create(new { noteId, itemId, isChecked = true })
        };
        toggleRequest.Headers.Add("RequestVerificationToken", csrfToken);
        var toggleResponse = await collabClient.SendAsync(toggleRequest);
        Assert.Equal(HttpStatusCode.OK, toggleResponse.StatusCode);

        // 5. Collaborator edits note content & checklist; forged SelectedCategoryIds must be ignored.
        var editGet = await collabClient.GetAsync($"/Notes/Edit/{noteId}");
        Assert.Equal(HttpStatusCode.OK, editGet.StatusCode);
        var editHtml = await editGet.Content.ReadAsStringAsync();
        Assert.Contains("As categorias desta nota são gerenciadas apenas pelo proprietário.", editHtml);
        var editToken = AntiForgeryHelper.ExtractRequestVerificationToken(editHtml);

        var editPost = await collabClient.PostAsync(
            $"/Notes/Edit/{noteId}",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", editToken),
                new KeyValuePair<string, string>("Id", noteId.ToString()),
                new KeyValuePair<string, string>("Title", "Lista Editada por Bruno"),
                new KeyValuePair<string, string>("Type", NoteType.Checklist.ToString()),
                new KeyValuePair<string, string>("Priority", NotePriority.High.ToString()),
                new KeyValuePair<string, string>("Color", NoteColor.Mint.ToString()),
                new KeyValuePair<string, string>("BackgroundPattern", NoteBackgroundPattern.Dots.ToString()),
                new KeyValuePair<string, string>("ChecklistItems[0].Text", "Arroz"),
                new KeyValuePair<string, string>("ChecklistItems[0].IsChecked", "true"),
                new KeyValuePair<string, string>("ChecklistItems[1].Text", "Feijão"),
                new KeyValuePair<string, string>("ChecklistItems[1].IsChecked", "false"),
                new KeyValuePair<string, string>("SelectedCategoryIds", collabCategoryId.ToString())
            }));
        Assert.Equal(HttpStatusCode.Redirect, editPost.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var saved = await db.Notes
                .Include(n => n.NoteCategories)
                .Include(n => n.ChecklistItems)
                .SingleAsync(n => n.Id == noteId);

            Assert.Equal("Lista Editada por Bruno", saved.Title);
            Assert.Equal(NoteColor.Mint, saved.Color);
            Assert.Equal(2, saved.ChecklistItems.Count);
            // Owner's private category must remain untouched.
            Assert.Equal(ownerCategoryId, Assert.Single(saved.NoteCategories).CategoryId);
        }

        // 6. Collaborator CANNOT pin, archive, move to trash, or add collaborators -> 404.
        Assert.Equal(HttpStatusCode.NotFound, (await PostSimpleActionAsync(collabClient, $"/Notes/Pin/{noteId}", csrfToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostSimpleActionAsync(collabClient, $"/Notes/Archive/{noteId}", csrfToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostSimpleActionAsync(collabClient, $"/Notes/MoveToTrash/{noteId}", csrfToken)).StatusCode);

        var unauthorizedInvite = await collabClient.PostAsync(
            $"/Notes/AddCollaborator/{noteId}",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", csrfToken),
                new KeyValuePair<string, string>("Email", "outro@vkeeper.local")
            }));
        Assert.Equal(HttpStatusCode.NotFound, unauthorizedInvite.StatusCode);

        // 7. Unrelated user (stranger) is completely blocked (anti-IDOR).
        Assert.Equal(HttpStatusCode.NotFound, (await strangerClient.GetAsync($"/Notes/Details/{noteId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await strangerClient.GetAsync($"/Notes/Edit/{noteId}")).StatusCode);

        // 8. Collaborator leaves shared note and immediately loses access.
        var leaveResponse = await PostSimpleActionAsync(collabClient, $"/Notes/LeaveShared/{noteId}", csrfToken);
        Assert.Equal(HttpStatusCode.Redirect, leaveResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await collabClient.GetAsync($"/Notes/Details/{noteId}")).StatusCode);

        Assert.NotEqual(Guid.Empty, strangerId);
        Assert.False(string.IsNullOrWhiteSpace(ownerEmail));
    }

    [Fact]
    public async Task UnregisteredEmailInvite_ShouldRedirectToRegisterPreFillViaTempDataAndAutoLinkOnSignup()
    {
        using var ownerClient = CreateClientNoRedirect();
        using var visitorClient = CreateClientNoRedirect();

        var (ownerId, _) = await RegisterAndSignInAsync(ownerClient, "Marina Dono");
        var (noteId, _) = await SeedChecklistNoteAsync(ownerId, "Planejamento Férias", "Reservar hotel", null);

        var invitedEmail = $"convidado_{Guid.NewGuid():N}@vkeeper.local";
        _factory.EmailService.Clear();

        var addResponse = await PostAddCollaboratorAsync(ownerClient, noteId, invitedEmail);
        Assert.Equal(HttpStatusCode.Redirect, addResponse.StatusCode);

        var sentInvite = _factory.EmailService.GetLatestInvitationFor(invitedEmail);
        Assert.NotNull(sentInvite);
        Assert.False(sentInvite.RecipientHasAccount);
        Assert.DoesNotContain(invitedEmail, sentInvite.InviteUrl, StringComparison.OrdinalIgnoreCase);

        // 1. Anonymous visitor clicks email invite link -> redirected to Register without PII in URL.
        var invitePath = new Uri(sentInvite.InviteUrl).PathAndQuery;
        var openInvite = await visitorClient.GetAsync(invitePath);
        Assert.Equal(HttpStatusCode.Redirect, openInvite.StatusCode);
        AssertNoStoreAndNoReferrer(openInvite);

        var registerLocation = openInvite.Headers.Location?.OriginalString ?? string.Empty;
        Assert.StartsWith("/Account/Register", registerLocation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(noteId.ToString(), registerLocation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(invitedEmail, registerLocation, StringComparison.OrdinalIgnoreCase);

        // 2. Register GET pre-fills the invited email from TempData and shows contextual invite banner.
        var registerGet = await visitorClient.GetAsync(registerLocation);
        Assert.Equal(HttpStatusCode.OK, registerGet.StatusCode);
        var registerHtml = await registerGet.Content.ReadAsStringAsync();
        Assert.Contains($"value=\"{invitedEmail}\"", registerHtml);
        Assert.Contains("Você recebeu um convite para colaborar em uma nota no VKeeper.", registerHtml);

        // 3. Submitting registration links pending invitation and redirects straight to the shared note Details.
        var regToken = AntiForgeryHelper.ExtractRequestVerificationToken(registerHtml);
        var registerPost = await visitorClient.PostAsync(
            "/Account/Register",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", regToken),
                new KeyValuePair<string, string>("DisplayName", "Novo Convidado"),
                new KeyValuePair<string, string>("Email", invitedEmail),
                new KeyValuePair<string, string>("Password", "SenhaForte123"),
                new KeyValuePair<string, string>("ConfirmPassword", "SenhaForte123"),
                new KeyValuePair<string, string>("ReturnUrl", $"/Notes/Details/{noteId}")
            }));

        Assert.Equal(HttpStatusCode.Redirect, registerPost.StatusCode);
        Assert.Equal($"/Notes/Details/{noteId}", registerPost.Headers.Location?.OriginalString);

        var detailsResponse = await visitorClient.GetAsync($"/Notes/Details/{noteId}");
        Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);
        var detailsHtml = await detailsResponse.Content.ReadAsStringAsync();
        Assert.Contains("Planejamento Férias", detailsHtml);
        Assert.Contains("Compartilhada por Marina Dono", detailsHtml);

        // Verify database link state.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
        var collabRecord = await db.NoteCollaborators.SingleAsync(c => c.NoteId == noteId);
        Assert.NotNull(collabRecord.UserId);
        Assert.NotNull(collabRecord.AcceptedAtUtc);
    }

    [Fact]
    public async Task WrongAccountTrashRevocationAndInvalidToken_ShouldBeHandledSafely()
    {
        using var ownerClient = CreateClientNoRedirect();
        using var collabClient = CreateClientNoRedirect();
        using var otherClient = CreateClientNoRedirect();

        var (ownerId, _) = await RegisterAndSignInAsync(ownerClient, "Lucas Dono");
        var (_, collabEmail) = await RegisterAndSignInAsync(collabClient, "Paula Colab");
        await RegisterAndSignInAsync(otherClient, "Diego Outro");

        var (noteId, _) = await SeedChecklistNoteAsync(ownerId, "Nota Confidencial", "Item 1", null);
        _factory.EmailService.Clear();

        await PostAddCollaboratorAsync(ownerClient, noteId, collabEmail);
        var invite = _factory.EmailService.GetLatestInvitationFor(collabEmail);
        Assert.NotNull(invite);
        var invitePath = new Uri(invite.InviteUrl).PathAndQuery;

        // 1. Opening invite while signed in as wrong account shows masked emails (never raw invited email).
        var wrongAccountResponse = await otherClient.GetAsync(invitePath);
        Assert.Equal(HttpStatusCode.OK, wrongAccountResponse.StatusCode);
        AssertNoStoreAndNoReferrer(wrongAccountResponse);
        var wrongHtml = await wrongAccountResponse.Content.ReadAsStringAsync();
        Assert.Contains("Este convite pertence a outro e-mail", wrongHtml);
        Assert.DoesNotContain(collabEmail, wrongHtml, StringComparison.OrdinalIgnoreCase);

        // 2. Owner moves note to trash -> collaborator immediately loses access and invite returns 404.
        var ownerDetailsHtml = await (await ownerClient.GetAsync($"/Notes/Details/{noteId}")).Content.ReadAsStringAsync();
        var ownerCsrf = AntiForgeryHelper.ExtractRequestVerificationToken(ownerDetailsHtml);
        var trashPost = await PostSimpleActionAsync(ownerClient, $"/Notes/MoveToTrash/{noteId}", ownerCsrf);
        Assert.Equal(HttpStatusCode.Redirect, trashPost.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await collabClient.GetAsync($"/Notes/Details/{noteId}")).StatusCode);

        var revokedInvite = await collabClient.GetAsync(invitePath);
        Assert.Equal(HttpStatusCode.NotFound, revokedInvite.StatusCode);
        AssertNoStoreAndNoReferrer(revokedInvite);

        // 3. Random unknown token returns 404 with no-store headers.
        var invalidTokenResponse = await otherClient.GetAsync("/Invites/Open/token-inexistente-123456");
        Assert.Equal(HttpStatusCode.NotFound, invalidTokenResponse.StatusCode);
        AssertNoStoreAndNoReferrer(invalidTokenResponse);
    }

    [Fact]
    public async Task AddCollaborator_WithoutCsrfAndExceedingRateLimit_ShouldReturn400And429()
    {
        using var ownerClient = CreateClientNoRedirect();
        var (ownerId, _) = await RegisterAndSignInAsync(ownerClient, "RateLimit Owner");
        var (noteId, _) = await SeedChecklistNoteAsync(ownerId, "Nota RateLimit", "Item", null);

        // 1. Missing CSRF -> 400 BadRequest.
        var missingCsrf = await ownerClient.PostAsync(
            $"/Notes/AddCollaborator/{noteId}",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("Email", "semcsrf@vkeeper.local")
            }));
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);

        // 2. Exceeding CollaboratorInvitePolicy (10 req/min per authenticated user) -> 429 on 11th request.
        // Note: the missing-CSRF POST above already consumed 1 permit for this user, so 9 valid POSTs remain before 429.
        var detailsHtml = await (await ownerClient.GetAsync($"/Notes/Details/{noteId}")).Content.ReadAsStringAsync();
        var csrfToken = AntiForgeryHelper.ExtractRequestVerificationToken(detailsHtml);

        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (var i = 1; i <= 10; i++)
        {
            var resp = await ownerClient.PostAsync(
                $"/Notes/AddCollaborator/{noteId}",
                new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("__RequestVerificationToken", csrfToken),
                    new KeyValuePair<string, string>("Email", $"rate{i}_{Guid.NewGuid():N}@vkeeper.local")
                }));
            lastStatus = resp.StatusCode;
            if (i <= 9)
            {
                Assert.Equal(HttpStatusCode.Redirect, lastStatus);
            }
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
    }

    [Fact]
    public async Task RemoveCollaboratorSwitchAccountArchivedVisibilityPrivacyAndOwnerOnlyGuards_ShouldWorkEndToEnd()
    {
        using var ownerClient = CreateClientNoRedirect();
        using var collabClient = CreateClientNoRedirect();
        using var otherClient = CreateClientNoRedirect();

        var (ownerId, _) = await RegisterAndSignInAsync(ownerClient, "Dono Completo");
        var (_, collabEmail) = await RegisterAndSignInAsync(collabClient, "Colab Um");
        await RegisterAndSignInAsync(otherClient, "Outro Usuário");

        var (noteId, _) = await SeedChecklistNoteAsync(ownerId, "Nota Completa", "Item A", null);
        var pendingThirdEmail = $"terceiro_{Guid.NewGuid():N}@vkeeper.local";
        _factory.EmailService.Clear();

        // Owner invites both an existing collaborator and a pending third party.
        Assert.Equal(HttpStatusCode.Redirect, (await PostAddCollaboratorAsync(ownerClient, noteId, collabEmail)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PostAddCollaboratorAsync(ownerClient, noteId, pendingThirdEmail)).StatusCode);

        var collabInvite = _factory.EmailService.GetLatestInvitationFor(collabEmail);
        Assert.NotNull(collabInvite);
        var invitePath = new Uri(collabInvite.InviteUrl).PathAndQuery;
        var rawToken = invitePath.Split('/').Last();

        // B4: Case-mutated token must return 404 (ordinal Base64Url check).
        var mutatedToken = string.Concat(rawToken.Select(ch => char.IsLetter(ch) ? (char.IsUpper(ch) ? char.ToLowerInvariant(ch) : char.ToUpperInvariant(ch)) : ch));
        if (!string.Equals(mutatedToken, rawToken, StringComparison.Ordinal))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await collabClient.GetAsync($"/Invites/Open/{mutatedToken}")).StatusCode);
        }

        // M4.5 + B1: In collaborator Details view, raw email of pending third party must NEVER leak in HTML.
        var collabDetailsHtml = await (await collabClient.GetAsync($"/Notes/Details/{noteId}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(pendingThirdEmail, collabDetailsHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(pendente)", collabDetailsHtml);
        var collabCsrf = AntiForgeryHelper.ExtractRequestVerificationToken(collabDetailsHtml);

        // M4.4: Owner archives shared note -> remains visible to collaborator in /Notes/Shared with "Arquivada pelo proprietário".
        var ownerDetailsHtml = await (await ownerClient.GetAsync($"/Notes/Details/{noteId}")).Content.ReadAsStringAsync();
        var ownerCsrf = AntiForgeryHelper.ExtractRequestVerificationToken(ownerDetailsHtml);
        Assert.Equal(HttpStatusCode.Redirect, (await PostSimpleActionAsync(ownerClient, $"/Notes/Archive/{noteId}", ownerCsrf)).StatusCode);

        var sharedAfterArchiveHtml = await (await collabClient.GetAsync("/Notes/Shared")).Content.ReadAsStringAsync();
        Assert.Contains("Nota Completa", sharedAfterArchiveHtml);
        Assert.Contains("Arquivada pelo proprietário", sharedAfterArchiveHtml);

        // M4.3: Collaborator cannot reorder or access Trash restore/delete, and stranger invalid Edit POST returns 404 (M1).
        using var reorderReq = new HttpRequestMessage(HttpMethod.Post, "/Notes/Reorder")
        {
            Content = JsonContent.Create(new { orderedNoteIds = new[] { noteId }, isPinnedGroup = false, isArchivedView = false })
        };
        reorderReq.Headers.Add("RequestVerificationToken", collabCsrf);
        Assert.Equal(HttpStatusCode.NotFound, (await collabClient.SendAsync(reorderReq)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await PostSimpleActionAsync(collabClient, $"/Trash/Restore/{noteId}", collabCsrf)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostSimpleActionAsync(collabClient, $"/Trash/Delete/{noteId}", collabCsrf)).StatusCode);

        var otherIndexHtml = await (await otherClient.GetAsync("/Notes")).Content.ReadAsStringAsync();
        var otherCsrf = AntiForgeryHelper.ExtractRequestVerificationToken(otherIndexHtml);
        var invalidEditByStranger = await otherClient.PostAsync(
            $"/Notes/Edit/{noteId}",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", otherCsrf),
                new KeyValuePair<string, string>("Id", noteId.ToString()),
                new KeyValuePair<string, string>("Title", ""),
                new KeyValuePair<string, string>("Type", NoteType.Text.ToString()),
                new KeyValuePair<string, string>("Priority", NotePriority.Medium.ToString())
            }));
        Assert.Equal(HttpStatusCode.NotFound, invalidEditByStranger.StatusCode);

        // M4.2: SwitchAccount requires CSRF (400 without token) and signs out + redirects to /Invites/Open/{token}.
        var switchNoCsrf = await otherClient.PostAsync(
            "/Invites/SwitchAccount",
            new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("token", rawToken) }));
        Assert.Equal(HttpStatusCode.BadRequest, switchNoCsrf.StatusCode);

        var wrongAccountHtml = await (await otherClient.GetAsync(invitePath)).Content.ReadAsStringAsync();
        var switchCsrf = AntiForgeryHelper.ExtractRequestVerificationToken(wrongAccountHtml);
        var switchPost = await otherClient.PostAsync(
            "/Invites/SwitchAccount",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", switchCsrf),
                new KeyValuePair<string, string>("token", rawToken)
            }));
        Assert.Equal(HttpStatusCode.Redirect, switchPost.StatusCode);
        Assert.Equal(invitePath, switchPost.Headers.Location?.OriginalString);

        // Following redirect after sign-out goes to Login (no longer signed in as other user).
        var afterSwitchOpen = await otherClient.GetAsync(invitePath);
        Assert.Equal(HttpStatusCode.Redirect, afterSwitchOpen.StatusCode);
        Assert.StartsWith("/Account/Login", afterSwitchOpen.Headers.Location?.OriginalString, StringComparison.OrdinalIgnoreCase);

        // M4.1: Collaborator cannot remove another collaborator (404); Owner removes collaborator -> immediate 404 on Details & Invite.
        Guid collabRecordId;
        Guid pendingRecordId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
            var records = await db.NoteCollaborators.Where(c => c.NoteId == noteId).ToListAsync();
            collabRecordId = records.Single(c => c.Email == collabEmail.ToLowerInvariant()).Id;
            pendingRecordId = records.Single(c => c.Email == pendingThirdEmail.ToLowerInvariant()).Id;
        }

        var unauthorizedRemove = await collabClient.PostAsync(
            $"/Notes/RemoveCollaborator/{noteId}",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", collabCsrf),
                new KeyValuePair<string, string>("collaboratorId", pendingRecordId.ToString())
            }));
        Assert.Equal(HttpStatusCode.NotFound, unauthorizedRemove.StatusCode);

        var ownerRemove = await ownerClient.PostAsync(
            $"/Notes/RemoveCollaborator/{noteId}",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", ownerCsrf),
                new KeyValuePair<string, string>("collaboratorId", collabRecordId.ToString())
            }));
        Assert.Equal(HttpStatusCode.Redirect, ownerRemove.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await collabClient.GetAsync($"/Notes/Details/{noteId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await collabClient.GetAsync(invitePath)).StatusCode);
    }

    private static void AssertNoStoreAndNoReferrer(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        Assert.True(response.Headers.TryGetValues("Referrer-Policy", out var refValues));
        Assert.Contains("no-referrer", refValues);
    }

    private HttpClient CreateClientNoRedirect() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private async Task<(Guid UserId, string Email)> RegisterAndSignInAsync(HttpClient client, string displayName)
    {
        var email = $"colabtest_{Guid.NewGuid():N}@vkeeper.local";
        var registerGet = await client.GetAsync("/Account/Register");
        var html = await registerGet.Content.ReadAsStringAsync();
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(html);

        var post = await client.PostAsync(
            "/Account/Register",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", token),
                new KeyValuePair<string, string>("DisplayName", displayName),
                new KeyValuePair<string, string>("Email", email),
                new KeyValuePair<string, string>("Password", "SenhaForte123"),
                new KeyValuePair<string, string>("ConfirmPassword", "SenhaForte123")
            }));
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        return (user.Id, email);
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

    private async Task<(Guid NoteId, Guid ChecklistItemId)> SeedChecklistNoteAsync(
        Guid userId,
        string title,
        string itemText,
        Guid? categoryId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VKeeperDbContext>();
        var now = DateTime.UtcNow;
        var note = new Note(userId, title, null, NotePriority.Medium, now, NoteColor.Default, NoteBackgroundPattern.None, NoteType.Checklist);
        note.ReplaceChecklistItems([(itemText, false)], now);
        if (categoryId.HasValue)
        {
            note.UpdateCategories([categoryId.Value], now);
        }

        db.Notes.Add(note);
        await db.SaveChangesAsync();
        return (note.Id, note.ChecklistItems.Single().Id);
    }

    private static async Task<HttpResponseMessage> PostAddCollaboratorAsync(HttpClient client, Guid noteId, string email)
    {
        var detailsHtml = await (await client.GetAsync($"/Notes/Details/{noteId}")).Content.ReadAsStringAsync();
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(detailsHtml);
        return await client.PostAsync(
            $"/Notes/AddCollaborator/{noteId}",
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", token),
                new KeyValuePair<string, string>("Email", email)
            }));
    }

    private static Task<HttpResponseMessage> PostSimpleActionAsync(HttpClient client, string url, string csrfToken)
    {
        return client.PostAsync(
            url,
            new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", csrfToken)
            }));
    }
}
