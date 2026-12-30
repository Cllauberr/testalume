using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Catalog.Domain;
using Testalume.Modules.TestCases.Domain;

namespace Testalume.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed partial class LibraryFlowTests(ApiFactory factory)
{
    private const string Module = "test-case-library";
    private const string Categories = $"/api/v1/taxonomies/{Module}/categories";
    private const string Terms = "/api/v1/terms";

    private sealed record Team(TestUser Admin, TestUser Author, TestUser Reviewer, string CategoryId, string CategoryETag);

    private sealed record Draft(string ResourceId, int Number, string ETag)
    {
        public string Url => $"/api/v1/resources/{ResourceId}/versions/{Number}";
    }

    private async Task<Team> CreateTeamAsync()
    {
        var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, Module))).EnableMfaAsync();
        var author = await factory.CreateUserAsync((Roles.Contributor, Module));
        var reviewer = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var slug = $"c-{Guid.NewGuid():N}";
        var category = await (await admin.Client.PostAsJsonAsync(Categories, new { name = slug, slug, parentCategoryId = (string?)null, isPublishable = true })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        return new Team(admin, author, reviewer, category.GetProperty("categoryId").GetString()!, category.GetProperty("etag").GetString()!);
    }

    private static object Content(string title, string origin = "Original", string[]? termIds = null) => new
    {
        title,
        summary = (string?)null,
        language = "pt-BR",
        changeSummary = (string?)null,
        origin,
        aiAssisted = false,
        sources = Array.Empty<object>(),
        termIds = termIds ?? [],
        details = new
        {
            kind = "test-case",
            objective = (string?)null,
            testType = (string?)null,
            risk = (string?)null,
            priority = "P2",
            preconditions = Array.Empty<string>(),
            steps = new[] { new { order = 1, action = "Abrir a página", expectedResult = "A página é exibida" } }
        }
    };

    private static async Task<Draft> ReadDraftAsync(HttpResponseMessage response)
    {
        var body = await response.ReadJsonAsync();
        return new Draft(
            body.GetProperty("resourceId").GetString()!,
            body.GetProperty("versionNumber").GetInt32(),
            response.Headers.ETag!.Tag);
    }

    private static async Task<Draft> CreateDraftAsync(Team team, string title = "Caso de teste", string origin = "Original")
    {
        var response = await team.Author.Client.PostAsJsonAsync("/api/v1/resources", new
        {
            moduleKey = Module,
            categoryId = team.CategoryId,
            initialVersion = Content(title, origin)
        }).EnsureStatusAsync(HttpStatusCode.Created);
        Assert.NotNull(response.Headers.Location);
        return await ReadDraftAsync(response);
    }

    private static Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string url, object? body, string? ifMatch)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static async Task<string> SubmitAsync(Team team, Draft draft)
    {
        var response = await SendAsync(team.Author.Client, HttpMethod.Post, $"{draft.Url}/submissions", null, draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.Created);
        return (await response.ReadJsonAsync()).GetProperty("submissionId").GetString()!;
    }

    private static Task<HttpResponseMessage> DecideAsync(TestUser user, string submissionId, string action, object? body = null) =>
        SendAsync(user.Client, HttpMethod.Post, $"/api/v1/moderation/submissions/{submissionId}/{action}", body, null);

    private async Task<(Draft Draft, string SubmissionId)> PublishAsync(Team team, string title = "Caso publicado")
    {
        var draft = await CreateDraftAsync(team, title);
        var submission = await SubmitAsync(team, draft);
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
        return (draft, submission);
    }

    [Fact]
    public async Task Only_the_current_published_version_is_public()
    {
        var team = await CreateTeamAsync();
        var anonymous = factory.CreateClient();
        var draft = await CreateDraftAsync(team, "Validação de acesso");
        var publicUrl = $"/api/v1/resources/{draft.ResourceId}";

        await anonymous.GetAsync(publicUrl).EnsureStatusAsync(HttpStatusCode.NotFound);
        var submission = await SubmitAsync(team, draft);
        await anonymous.GetAsync(publicUrl).EnsureStatusAsync(HttpStatusCode.NotFound);
        var approved = await (await DecideAsync(team.Reviewer, submission, "approve")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Equal("Published", approved.GetProperty("resultingVersionStatus").GetString());

        var published = await (await anonymous.GetAsync(publicUrl).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Equal("validacao-de-acesso", published.GetProperty("version").GetProperty("slug").GetString());
        // O contrato promete o campo mesmo sem valor.
        Assert.Equal(JsonValueKind.Null, published.GetProperty("version").GetProperty("summary").ValueKind);
        Assert.False(published.GetRawText().Contains(team.Author.Email, StringComparison.OrdinalIgnoreCase));

        var search = await (await anonymous.GetAsync($"/api/v1/resources?q=acesso&categoryId={team.CategoryId}")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Single(search.GetProperty("items").EnumerateArray());

        // Uma nova versão em rascunho não substitui a publicada.
        var second = await team.Author.Client.PostAsJsonAsync($"{publicUrl}/versions", Content("Título novo"))
            .EnsureStatusAsync(HttpStatusCode.Created);
        Assert.Equal(2, (await ReadDraftAsync(second)).Number);
        await team.Author.Client.PostAsJsonAsync($"{publicUrl}/versions", Content("Outro"))
            .EnsureStatusAsync(HttpStatusCode.Conflict);
        var current = await (await anonymous.GetAsync(publicUrl)).ReadJsonAsync();
        Assert.Equal(1, current.GetProperty("version").GetProperty("number").GetInt32());
    }

    [Fact]
    public async Task Draft_updates_require_the_current_etag()
    {
        var team = await CreateTeamAsync();
        var draft = await CreateDraftAsync(team);
        var client = team.Author.Client;

        await SendAsync(client, HttpMethod.Put, draft.Url, Content("A"), null)
            .EnsureStatusAsync(HttpStatusCode.PreconditionRequired);
        await SendAsync(client, HttpMethod.Put, draft.Url, Content("A"), "*")
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        var updated = await SendAsync(client, HttpMethod.Put, draft.Url, Content("A"), draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.OK);
        Assert.NotEqual(draft.ETag, updated.Headers.ETag!.Tag);
        await SendAsync(client, HttpMethod.Put, draft.Url, Content("B"), draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);

        await SubmitAsync(team, draft with { ETag = updated.Headers.ETag.Tag });
        await SendAsync(client, HttpMethod.Put, draft.Url, Content("C"), updated.Headers.ETag.Tag)
            .EnsureStatusAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Access_is_denied_by_default_and_authors_cannot_review_themselves()
    {
        var team = await CreateTeamAsync();
        var member = await factory.CreateUserAsync();
        var draft = await CreateDraftAsync(team);

        await member.Client.PostAsJsonAsync("/api/v1/resources", new
        {
            moduleKey = Module,
            categoryId = team.CategoryId,
            initialVersion = Content("Sem permissão")
        }).EnsureStatusAsync(HttpStatusCode.Forbidden);
        await member.Client.GetAsync(draft.Url).EnsureStatusAsync(HttpStatusCode.NotFound);
        await team.Reviewer.Client.GetAsync(draft.Url).EnsureStatusAsync(HttpStatusCode.NotFound);
        await member.Client.GetAsync("/api/v1/moderation/queue").EnsureStatusAsync(HttpStatusCode.Forbidden);
        await factory.CreateClient().GetAsync(draft.Url).EnsureStatusAsync(HttpStatusCode.Unauthorized);

        await factory.GrantAsync(g => g.GrantRoleAsync(team.Author.Email, Roles.Reviewer, Module, "conflict test"));
        var submission = await SubmitAsync(team, draft);
        await DecideAsync(team.Author, submission, "approve").EnsureStatusAsync(HttpStatusCode.Forbidden);
        await DecideAsync(member, submission, "approve").EnsureStatusAsync(HttpStatusCode.NotFound);
        // EditorialAdmin vê a fila, mas só decide com concessão individual.
        await DecideAsync(team.Admin, submission, "approve").EnsureStatusAsync(HttpStatusCode.Forbidden);
        await factory.GrantAsync(g => g.GrantPermissionAsync(team.Admin.Email, Permissions.ReviewApprove, Module, "exception"));
        await DecideAsync(team.Admin, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.Conflict);
    }

    private async Task<List<string>> PermissionAuditAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        return await context.AdministrativeAuditEvents
            .Where(e => e.Action.StartsWith("permission.") && context.Users.Any(u => u.Id == e.TargetUserId && u.Email == email))
            .OrderBy(e => e.CreatedAt)
            .Select(e => e.Action + " " + e.Details)
            .ToListAsync();
    }

    // Grava direto no banco o que os comandos recusam: outro módulo e concessões anteriores à regra.
    private async Task<Guid> SeedAssignmentAsync(string email, Func<Guid, object> assignment)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var userId = await context.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        context.Add(assignment(userId));
        await context.SaveChangesAsync();
        return userId;
    }

    private static ScopedRoleAssignment EditorialAdminElsewhere(Guid userId) => new()
    {
        UserId = userId,
        Role = Roles.EditorialAdmin,
        ModuleKey = "another-module",
        GrantedAt = DateTimeOffset.UtcNow,
        Justification = "integration test"
    };

    [Fact]
    public async Task Individual_permission_can_be_revoked_and_is_audited()
    {
        var team = await CreateTeamAsync();
        var submission = await SubmitAsync(team, await CreateDraftAsync(team));
        var email = team.Admin.Email;
        await factory.GrantAsync(g => g.GrantPermissionAsync(email, Permissions.ReviewApprove, Module, "exception"));
        await factory.GrantAsync(g => g.GrantPermissionAsync(email, Permissions.ReviewApprove, Module, "repeated"));

        Assert.True(await AdminCli.TryRunAsync(
            factory.Services, ["admin", "revoke-permission", email, Permissions.ReviewApprove, Module, "ended"]));
        await factory.GrantAsync(g => g.RevokePermissionAsync(email, Permissions.ReviewApprove, Module, "nothing left"));

        await DecideAsync(team.Admin, submission, "approve").EnsureStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(
            [$"permission.grant review.approve {Module}: exception", $"permission.revoke review.approve {Module}: ended"],
            await PermissionAuditAsync(email));
    }

    [Fact]
    public async Task Individual_permission_requires_editorial_admin_in_the_same_module()
    {
        var reviewer = await factory.CreateUserAsync((Roles.Reviewer, Module), (Roles.PlatformAdmin, null));
        var otherModule = await factory.CreateUserAsync();
        await SeedAssignmentAsync(otherModule.Email, EditorialAdminElsewhere);
        var former = await factory.CreateUserAsync((Roles.EditorialAdmin, Module));
        await factory.GrantAsync(g => g.RevokeRoleAsync(former.Email, Roles.EditorialAdmin, Module, "left"));

        foreach (var user in new[] { reviewer, otherModule, former })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => factory.GrantAsync(
                g => g.GrantPermissionAsync(user.Email, Permissions.AppealDecide, Module, "not an editorial admin")));
            Assert.Empty(await PermissionAuditAsync(user.Email));
        }
    }

    [Fact]
    public async Task Individual_permission_ends_with_the_editorial_admin_role()
    {
        var team = await CreateTeamAsync();
        var submission = await SubmitAsync(team, await CreateDraftAsync(team));
        var email = team.Admin.Email;
        await factory.GrantAsync(g => g.GrantPermissionAsync(email, Permissions.ReviewApprove, Module, "exception"));

        await factory.GrantAsync(g => g.RevokeRoleAsync(email, Roles.EditorialAdmin, Module, "left"));
        // Devolver o papel não devolve a permissão.
        await factory.GrantAsync(g => g.GrantRoleAsync(email, Roles.EditorialAdmin, Module, "back"));

        await DecideAsync(team.Admin, submission, "approve").EnsureStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal($"permission.revoke review.approve {Module}: left", (await PermissionAuditAsync(email))[^1]);
    }

    [Fact]
    public async Task Older_individual_permission_never_takes_effect()
    {
        var user = await factory.CreateUserAsync();
        await SeedAssignmentAsync(user.Email, EditorialAdminElsewhere);
        var userId = await SeedAssignmentAsync(user.Email, id => new ScopedPermissionAssignment
        {
            UserId = id,
            Permission = Permissions.AppealDecide,
            ModuleKey = Module,
            GrantedAt = DateTimeOffset.UtcNow,
            Justification = "granted before the rule"
        });
        using var scope = factory.Services.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<IAccessService>();
        Task<ModuleScope> ScopeAsync() => access.ScopeAsync(new Actor(userId, true), Permissions.AppealDecide, default);

        Assert.False((await ScopeAsync()).Any);

        await factory.GrantAsync(g => g.GrantRoleAsync(user.Email, Roles.EditorialAdmin, Module, "now an editor"));
        Assert.False((await ScopeAsync()).Any);
        Assert.Equal([$"permission.revoke appeal.decide {Module}: now an editor"], await PermissionAuditAsync(user.Email));

        // Repetir o papel não encerra o que foi concedido depois dele.
        await factory.GrantAsync(g => g.GrantPermissionAsync(user.Email, Permissions.AppealDecide, Module, "exception"));
        await factory.GrantAsync(g => g.GrantRoleAsync(user.Email, Roles.EditorialAdmin, Module, "repeated"));
        Assert.Equal([Module], (await ScopeAsync()).Modules);
        Assert.False((await access.ScopeAsync(new Actor(userId, false), Permissions.AppealDecide, default)).Any);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "Concurrency")]
    public async Task Permission_granted_while_the_role_is_revoked_does_not_survive(bool permissionFirst)
    {
        var user = await factory.CreateUserAsync((Roles.EditorialAdmin, Module));
        Task Permission(GrantService g) => g.GrantPermissionAsync(user.Email, Permissions.ReviewApprove, Module, "exception");
        Task Role(GrantService g) => g.RevokeRoleAsync(user.Email, Roles.EditorialAdmin, Module, "left");

        Task? second = null;
        await using var paused = StartedBeforeSave(() => second = factory.GrantAsync(permissionFirst ? Role : Permission));
        using var scope = paused.Services.CreateScope();
        var grants = scope.ServiceProvider.GetRequiredService<GrantService>();
        await (permissionFirst ? Permission(grants) : Role(grants));

        if (permissionFirst)
        {
            await second!;
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => second!);
        }

        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        Assert.False(await context.ScopedPermissionAssignments.AnyAsync(
            a => a.RevokedAt == null && context.Users.Any(u => u.Id == a.UserId && u.Email == user.Email)));
    }

    [Fact]
    public async Task External_content_needs_a_source_and_feedback_reaches_the_author()
    {
        var team = await CreateTeamAsync();
        var external = await CreateDraftAsync(team, origin: "External");
        await SendAsync(team.Author.Client, HttpMethod.Post, $"{external.Url}/submissions", null, external.ETag)
            .EnsureStatusAsync(HttpStatusCode.BadRequest);

        var draft = await CreateDraftAsync(team);
        var submission = await SubmitAsync(team, draft);
        await DecideAsync(team.Reviewer, submission, "request-changes", new { comment = " " })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
        await DecideAsync(team.Reviewer, submission, "request-changes", new { comment = "Detalhe o resultado." })
            .EnsureStatusAsync(HttpStatusCode.OK);

        var version = await (await team.Author.Client.GetAsync(draft.Url)).ReadJsonAsync();
        var feedback = Assert.Single(version.GetProperty("reviewFeedback").EnumerateArray());
        Assert.Equal("Detalhe o resultado.", feedback.GetProperty("comment").GetString());
        var mine = await (await team.Author.Client.GetAsync("/api/v1/me/contributions?versionStatus=ChangesRequested")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Single(mine.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Accepted_appeal_reopens_review_for_a_different_reviewer()
    {
        var team = await CreateTeamAsync();
        var other = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var draft = await CreateDraftAsync(team);
        var submission = await SubmitAsync(team, draft);
        await DecideAsync(team.Reviewer, submission, "reject", new { justification = "Fora do escopo." })
            .EnsureStatusAsync(HttpStatusCode.OK);

        var appeal = await (await DecideAsync(team.Author, submission, "appeals", new { justification = "Está no escopo." })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        await DecideAsync(team.Author, submission, "appeals", new { justification = "Outra vez." })
            .EnsureStatusAsync(HttpStatusCode.Conflict);

        var decision = $"/api/v1/moderation/appeals/{appeal.GetProperty("appealId").GetString()}/decision";
        var accept = new { decision = "Accepted", reason = "Procede." };
        await team.Reviewer.Client.PostAsJsonAsync(decision, accept).EnsureStatusAsync(HttpStatusCode.Forbidden);
        await other.Client.PostAsJsonAsync(decision, accept).EnsureStatusAsync(HttpStatusCode.OK);

        await factory.CreateClient().GetAsync($"/api/v1/resources/{draft.ResourceId}")
            .EnsureStatusAsync(HttpStatusCode.NotFound);
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.Forbidden);
        await DecideAsync(other, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
    }

    // Rejeita a versão 1, abre a apelação e cria a versão 2.
    private async Task<(Draft First, string FirstSubmission, string AppealDecision, Draft Second)> AppealBeforeNewVersionAsync(Team team)
    {
        var first = await CreateDraftAsync(team, "Versão antiga");
        var submission = await SubmitAsync(team, first);
        await DecideAsync(team.Reviewer, submission, "reject", new { justification = "Fora do escopo." })
            .EnsureStatusAsync(HttpStatusCode.OK);
        var appeal = await (await DecideAsync(team.Author, submission, "appeals", new { justification = "Está no escopo." })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        var second = await team.Author.Client.PostAsJsonAsync($"/api/v1/resources/{first.ResourceId}/versions", Content("Versão nova"))
            .EnsureStatusAsync(HttpStatusCode.Created);
        return (first, submission,
            $"/api/v1/moderation/appeals/{appeal.GetProperty("appealId").GetString()}/decision",
            await ReadDraftAsync(second));
    }

    private async Task AssertPublicVersionAsync(string resourceId, int number)
    {
        var current = await (await factory.CreateClient().GetAsync($"/api/v1/resources/{resourceId}")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Equal(number, current.GetProperty("version").GetProperty("number").GetInt32());
    }

    [Fact]
    public async Task Appeal_is_not_accepted_after_a_newer_version_is_published()
    {
        var team = await CreateTeamAsync();
        var other = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var (first, _, decision, second) = await AppealBeforeNewVersionAsync(team);
        await DecideAsync(team.Reviewer, await SubmitAsync(team, second), "approve").EnsureStatusAsync(HttpStatusCode.OK);

        var refused = await (await other.Client.PostAsJsonAsync(decision, new { decision = "Accepted", reason = "Procede." })
            .EnsureStatusAsync(HttpStatusCode.Conflict)).ReadJsonAsync();
        Assert.Equal("newer_version_published", refused.GetProperty("code").GetString());

        await AssertPublicVersionAsync(first.ResourceId, 2);
        await other.Client.PostAsJsonAsync(decision, new { decision = "Denied", reason = "Já existe versão nova." })
            .EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Publication_during_the_appeal_decision_wins()
    {
        var team = await CreateTeamAsync();
        var other = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var (first, _, decision, second) = await AppealBeforeNewVersionAsync(team);
        var secondSubmission = await SubmitAsync(team, second);

        // A versão 2 é publicada depois que a decisão já leu a apelação e o recurso.
        await using var paused = PausedAt(Permissions.AppealDecide, () =>
            DecideAsync(team.Reviewer, secondSubmission, "approve").EnsureStatusAsync(HttpStatusCode.OK));
        await SendAsync(ClientOf(paused, other), HttpMethod.Post, decision, new { decision = "Accepted", reason = "Procede." }, null)
            .EnsureStatusAsync(HttpStatusCode.Conflict);

        await AssertPublicVersionAsync(first.ResourceId, 2);
        var version = await (await team.Author.Client.GetAsync(first.Url)).ReadJsonAsync();
        Assert.Equal("Rejected", version.GetProperty("versionStatus").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Older_version_is_not_approved_over_a_newer_published_one(bool duringApproval)
    {
        var team = await CreateTeamAsync();
        var other = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var draft = await CreateDraftAsync(team);
        var submission = await SubmitAsync(team, draft);

        if (!duringApproval)
        {
            await PublishSecondVersionAsync(draft.ResourceId);
        }

        await using var paused = PausedAt(Permissions.ReviewApprove, () =>
            duringApproval ? PublishSecondVersionAsync(draft.ResourceId) : Task.CompletedTask);
        await SendAsync(ClientOf(paused, other), HttpMethod.Post, $"/api/v1/moderation/submissions/{submission}/approve", null, null)
            .EnsureStatusAsync(HttpStatusCode.Conflict);

        await AssertPublicVersionAsync(draft.ResourceId, 2);
        await DecideAsync(other, submission, "reject", new { justification = "Já existe versão nova." })
            .EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_publication_and_appeal_decision_keep_the_newer_version()
    {
        var team = await CreateTeamAsync();
        var other = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var (first, _, decision, second) = await AppealBeforeNewVersionAsync(team);
        var secondSubmission = await SubmitAsync(team, second);

        var approval = DecideAsync(team.Reviewer, secondSubmission, "approve");
        var acceptance = other.Client.PostAsJsonAsync(decision, new { decision = "Accepted", reason = "Procede." });
        await Task.WhenAll(approval, acceptance);

        await approval.EnsureStatusAsync(HttpStatusCode.OK);
        await acceptance.EnsureStatusAsync(HttpStatusCode.Conflict);
        await AssertPublicVersionAsync(first.ResourceId, 2);
    }

    // O fluxo normal não deixa a versão 2 avançar com a 1 em revisão; grava direto para provar a defesa.
    private async Task PublishSecondVersionAsync(string resourceId)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var resource = await context.Resources.SingleAsync(r => r.Id == Guid.Parse(resourceId));
        var now = DateTimeOffset.UtcNow;
        context.ResourceVersions.Add(new ResourceVersion
        {
            ResourceId = resource.Id,
            Number = 2,
            Status = VersionStatus.Published,
            Title = "Versão nova",
            Slug = "versao-nova",
            Language = "pt-BR",
            CreatedAt = now,
            UpdatedAt = now,
            PublishedAt = now,
            Details = new TestCaseDetails()
        });
        resource.PublishedVersionNumber = 2;
        resource.Revision = Guid.NewGuid();
        await context.SaveChangesAsync();
    }

    private WebApplicationFactory<Program> PausedAt(string permission, Func<Task> action) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IAccessService>(provider =>
                new PausingAccessService(ActivatorUtilities.CreateInstance<AccessService>(provider), permission, action))));

    private static HttpClient ClientOf(WebApplicationFactory<Program> paused, TestUser user)
    {
        var client = paused.CreateClient();
        client.DefaultRequestHeaders.Authorization = user.Client.DefaultRequestHeaders.Authorization;
        return client;
    }

    /// <summary>
    /// Inicia uma ação concorrente logo antes da gravação indicada e dá tempo para ela terminar, a menos que o banco a faça esperar.
    /// </summary>
    private WebApplicationFactory<Program> StartedBeforeSave(Func<Task> action, int save = 1) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<TestalumeDbContext>(options => options.AddInterceptors(new StartBeforeSave(action, save)))));

    private sealed class StartBeforeSave(Func<Task> action, int save) : SaveChangesInterceptor
    {
        private int _saves;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _saves) == save)
            {
                await Task.WhenAny(action(), Task.Delay(TimeSpan.FromSeconds(1), cancellationToken));
            }

            return result;
        }
    }

    /// <summary>Executa uma ação concorrente no meio da requisição, quando ela consulta a permissão.</summary>
    private sealed class PausingAccessService(IAccessService inner, string permission, Func<Task> action) : IAccessService
    {
        public async Task<ModuleScope> ScopeAsync(Actor actor, string requested, CancellationToken cancellationToken)
        {
            if (requested == permission)
            {
                await action();
            }

            return await inner.ScopeAsync(actor, requested, cancellationToken);
        }
    }

    [Fact]
    public async Task Archive_and_emergency_block_hide_without_erasing_history()
    {
        var team = await CreateTeamAsync();
        var platform = await (await factory.CreateUserAsync((Roles.PlatformAdmin, null))).EnableMfaAsync();
        var (draft, _) = await PublishAsync(team);
        var url = $"/api/v1/resources/{draft.ResourceId}";
        var anonymous = factory.CreateClient();
        var reason = new { justification = "Conteúdo desatualizado." };

        await team.Author.Client.PostAsJsonAsync($"{url}/archive", reason).EnsureStatusAsync(HttpStatusCode.Forbidden);
        await team.Admin.Client.PostAsJsonAsync($"{url}/archive", reason).EnsureStatusAsync(HttpStatusCode.OK);
        await anonymous.GetAsync(url).EnsureStatusAsync(HttpStatusCode.NotFound);
        await team.Admin.Client.PostAsJsonAsync($"{url}/archive", reason).EnsureStatusAsync(HttpStatusCode.Conflict);

        var incident = new { justification = "Incidente.", incidentReference = "INC-1" };
        await team.Admin.Client.PutAsJsonAsync($"{url}/emergency-block", incident).EnsureStatusAsync(HttpStatusCode.NotFound);
        await platform.Client.PutAsJsonAsync($"{url}/emergency-block", incident).EnsureStatusAsync(HttpStatusCode.OK);
        await team.Admin.Client.PostAsJsonAsync($"{url}/restore", reason).EnsureStatusAsync(HttpStatusCode.Conflict);
        var unblocked = await (await platform.Client.DeleteAsync($"{url}/emergency-block?incidentReference=INC-1")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Equal("Archived", unblocked.GetProperty("availability").GetString());

        var appeal = await (await team.Author.Client.PostAsJsonAsync($"{url}/appeals", new { justification = "Ainda vale." })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        var pending = await (await team.Reviewer.Client.GetAsync("/api/v1/moderation/appeals")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.NotEmpty(pending.GetProperty("items").EnumerateArray());
        await team.Reviewer.Client.PostAsJsonAsync(
                $"/api/v1/moderation/appeals/{appeal.GetProperty("appealId").GetString()}/decision",
                new { decision = "Accepted", reason = "Procede." })
            .EnsureStatusAsync(HttpStatusCode.OK);
        await anonymous.GetAsync(url).EnsureStatusAsync(HttpStatusCode.OK);

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var id = Guid.Parse(draft.ResourceId);
        Assert.Equal(1, await context.ResourceVersions.CountAsync(v => v.ResourceId == id));
        await Assert.ThrowsAnyAsync<Exception>(() => context.ReviewEvents.ExecuteDeleteAsync());
        await Assert.ThrowsAnyAsync<Exception>(() => context.AvailabilityEvents.ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Categories_hide_unpublishable_entries_and_reject_cycles()
    {
        var team = await CreateTeamAsync();
        var slug = $"h-{Guid.NewGuid():N}";
        var hidden = await (await team.Admin.Client.PostAsJsonAsync(
                Categories, new { name = slug, slug, parentCategoryId = team.CategoryId, isPublishable = false })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        var hiddenId = hidden.GetProperty("categoryId").GetString()!;

        var publicList = await factory.CreateClient().GetStringAsync($"{Categories}?pageSize=100");
        Assert.DoesNotContain(hiddenId, publicList);
        Assert.DoesNotContain("isPublishable", publicList);
        Assert.DoesNotContain("etag", publicList);
        await factory.CreateClient().GetAsync($"{Categories}?includeUnpublished=true")
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await team.Author.Client.GetAsync($"{Categories}?includeUnpublished=true")
            .EnsureStatusAsync(HttpStatusCode.Forbidden);

        await SendAsync(
                team.Admin.Client, HttpMethod.Put, $"{Categories}/{team.CategoryId}",
                new { name = "x", slug = $"x-{Guid.NewGuid():N}", parentCategoryId = hiddenId, isPublishable = true },
                team.CategoryETag)
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
        await team.Admin.Client.PostAsJsonAsync(Categories, new { name = slug, slug, parentCategoryId = (string?)null, isPublishable = true })
            .EnsureStatusAsync(HttpStatusCode.Conflict);
    }

    private sealed record CategoryState(string Id, string Name, string? ParentId, string ETag);

    private static CategoryState ReadCategory(JsonElement category) => new(
        category.GetProperty("categoryId").GetString()!,
        category.GetProperty("name").GetString()!,
        category.GetProperty("parentCategoryId").GetString(),
        category.GetProperty("etag").GetString()!);

    private static async Task<CategoryState> CreateCategoryAsync(TestUser admin)
    {
        var slug = $"c-{Guid.NewGuid():N}";
        return ReadCategory(await (await admin.Client.PostAsJsonAsync(Categories, new { name = slug, slug, parentCategoryId = (string?)null, isPublishable = true })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync());
    }

    private static async Task<CategoryState> FindCategoryAsync(TestUser admin, string id)
    {
        for (var page = 1; ; page++)
        {
            var list = await (await admin.Client.GetAsync($"{Categories}?includeUnpublished=true&pageSize=100&page={page}")
                .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
            var match = list.GetProperty("items").EnumerateArray().Select(ReadCategory).SingleOrDefault(c => c.Id == id);
            if (match is not null || !list.GetProperty("hasNext").GetBoolean())
            {
                return match!;
            }
        }
    }

    private static Task<HttpResponseMessage> EditCategoryAsync(
        HttpClient client, string id, string? ifMatch, string name = "Editada", string? parentId = null) =>
        SendAsync(
            client, HttpMethod.Put, $"{Categories}/{id}",
            new { name, slug = $"e-{Guid.NewGuid():N}", parentCategoryId = parentId, isPublishable = true }, ifMatch);

    [Fact]
    public async Task Category_updates_require_the_current_etag()
    {
        var team = await CreateTeamAsync();
        var client = team.Admin.Client;
        var created = await FindCategoryAsync(team.Admin, team.CategoryId);
        Assert.Equal(team.CategoryETag, created.ETag);

        await EditCategoryAsync(client, created.Id, null).EnsureStatusAsync(HttpStatusCode.PreconditionRequired);
        await EditCategoryAsync(client, created.Id, "*").EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        await EditCategoryAsync(team.Author.Client, created.Id, created.ETag).EnsureStatusAsync(HttpStatusCode.Forbidden);
        await EditCategoryAsync(client, Guid.NewGuid().ToString(), created.ETag).EnsureStatusAsync(HttpStatusCode.NotFound);

        var updated = ReadCategory(await (await EditCategoryAsync(client, created.Id, created.ETag, "Primeira")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync());
        Assert.NotEqual(created.ETag, updated.ETag);
        await EditCategoryAsync(client, created.Id, created.ETag, "Atrasada")
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        Assert.Equal(updated, await FindCategoryAsync(team.Admin, created.Id));
        await EditCategoryAsync(client, created.Id, updated.ETag, "Segunda").EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Category_updates_refuse_a_malformed_etag()
    {
        var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, Module))).EnableMfaAsync();
        var category = await CreateCategoryAsync(admin);

        foreach (var malformed in new[]
                 {
                     "x", "\"\"", category.ETag.Trim('"'), category.ETag.TrimEnd('"'), $"W/{category.ETag}",
                     $"{category.ETag}, \"x\""
                 })
        {
            await EditCategoryAsync(admin.Client, category.Id, malformed)
                .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        }

        Assert.Equal(category, await FindCategoryAsync(admin, category.Id));
    }

    [Fact]
    public async Task Categories_reject_a_cycle_of_three()
    {
        var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, Module))).EnableMfaAsync();
        var a = await CreateCategoryAsync(admin);
        var b = await CreateCategoryAsync(admin);
        var c = await CreateCategoryAsync(admin);
        await EditCategoryAsync(admin.Client, b.Id, b.ETag, parentId: a.Id).EnsureStatusAsync(HttpStatusCode.OK);
        await EditCategoryAsync(admin.Client, c.Id, c.ETag, parentId: b.Id).EnsureStatusAsync(HttpStatusCode.OK);

        await EditCategoryAsync(admin.Client, a.Id, a.ETag, parentId: c.Id).EnsureStatusAsync(HttpStatusCode.BadRequest);

        Assert.Equal(a, await FindCategoryAsync(admin, a.Id));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_category_edits_do_not_overwrite_each_other()
    {
        var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, Module))).EnableMfaAsync();
        var category = await CreateCategoryAsync(admin);

        Task<HttpResponseMessage>? second = null;
        await using var paused = StartedBeforeSave(() =>
            second = EditCategoryAsync(admin.Client, category.Id, category.ETag, "Segunda"));
        await EditCategoryAsync(ClientOf(paused, admin), category.Id, category.ETag, "Primeira")
            .EnsureStatusAsync(HttpStatusCode.OK);

        await second!.EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        Assert.Equal("Primeira", (await FindCategoryAsync(admin, category.Id)).Name);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_category_edits_do_not_form_a_cycle()
    {
        var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, Module))).EnableMfaAsync();
        var a = await CreateCategoryAsync(admin);
        var b = await CreateCategoryAsync(admin);

        Task<HttpResponseMessage>? second = null;
        await using var paused = StartedBeforeSave(() =>
            second = EditCategoryAsync(admin.Client, b.Id, b.ETag, parentId: a.Id));
        await EditCategoryAsync(ClientOf(paused, admin), a.Id, a.ETag, parentId: b.Id).EnsureStatusAsync(HttpStatusCode.OK);

        await second!.EnsureStatusAsync(HttpStatusCode.BadRequest);
        Assert.Equal(b.Id, (await FindCategoryAsync(admin, a.Id)).ParentId);
        Assert.Null((await FindCategoryAsync(admin, b.Id)).ParentId);
    }

    private sealed record TermState(string Id, string Type, string Name, string Slug, bool IsActive, string ETag);

    private static async Task<TermState> ReadTermAsync(HttpResponseMessage response) =>
        ReadTerm(await response.ReadJsonAsync());

    private static TermState ReadTerm(JsonElement term) => new(
        term.GetProperty("termId").GetString()!,
        term.GetProperty("type").GetString()!,
        term.GetProperty("name").GetString()!,
        term.GetProperty("slug").GetString()!,
        term.GetProperty("isActive").GetBoolean(),
        term.GetProperty("etag").GetString()!);

    private async Task<TestUser> CreateEditorialAdminAsync() =>
        await (await factory.CreateUserAsync((Roles.EditorialAdmin, Module))).EnableMfaAsync();

    private static Task<HttpResponseMessage> PostTermAsync(HttpClient client, string type, string slug) =>
        client.PostAsJsonAsync(Terms, new { type, name = slug, slug });

    private static async Task<TermState> CreateTermAsync(TestUser admin, string type = "Tag") =>
        await ReadTermAsync(await PostTermAsync(admin.Client, type, $"t-{Guid.NewGuid():N}")
            .EnsureStatusAsync(HttpStatusCode.Created));

    private static async Task<List<string>> CreateTermsOfEveryTypeAsync(TestUser admin, int count)
    {
        string[] types = ["Tag", "Technology", "Vendor"];
        var ids = new List<string>();
        for (var i = 0; i < count; i++)
        {
            ids.Add((await CreateTermAsync(admin, types[i % types.Length])).Id);
        }

        return ids;
    }

    private static Task<HttpResponseMessage> EditTermAsync(
        HttpClient client, TermState term, string? ifMatch, string? name = null, string? slug = null, bool isActive = true) =>
        SendAsync(
            client, HttpMethod.Put, $"{Terms}/{term.Id}",
            new { name = name ?? term.Name, slug = slug ?? term.Slug, isActive }, ifMatch);

    private static async Task<List<JsonElement>> ListTermsAsync(HttpClient client, string query = "")
    {
        var terms = new List<JsonElement>();
        for (var page = 1; ; page++)
        {
            var list = await (await client.GetAsync($"{Terms}?pageSize=100&page={page}{query}")
                .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
            terms.AddRange(list.GetProperty("items").EnumerateArray());
            if (!list.GetProperty("hasNext").GetBoolean())
            {
                return terms;
            }
        }
    }

    private static async Task<TermState> FindTermAsync(TestUser admin, string id) =>
        (await ListTermsAsync(admin.Client, "&includeArchived=true")).Select(ReadTerm).Single(t => t.Id == id);

    [Fact]
    public async Task Terms_are_listed_by_type_without_the_archived_ones()
    {
        var admin = await CreateEditorialAdminAsync();
        var anonymous = factory.CreateClient();
        var tag = await CreateTermAsync(admin);
        var technology = await CreateTermAsync(admin, "Technology");
        var vendor = await CreateTermAsync(admin, "Vendor");
        var archived = await CreateTermAsync(admin);
        archived = await ReadTermAsync(await EditTermAsync(admin.Client, archived, archived.ETag, isActive: false)
            .EnsureStatusAsync(HttpStatusCode.OK));
        Assert.False(archived.IsActive);

        static List<string> Ids(List<JsonElement> terms) => [.. terms.Select(t => t.GetProperty("termId").GetString()!)];
        var all = await ListTermsAsync(anonymous);
        Assert.Contains(tag.Id, Ids(all));
        Assert.Contains(technology.Id, Ids(all));
        Assert.Contains(vendor.Id, Ids(all));
        Assert.DoesNotContain(archived.Id, Ids(all));
        Assert.All(all, term => Assert.Equal(
            ["name", "slug", "termId", "type"], term.EnumerateObject().Select(field => field.Name).Order()));

        foreach (var expected in new[] { tag, technology, vendor })
        {
            var sameType = await ListTermsAsync(anonymous, $"&type={expected.Type}");
            Assert.Contains(expected.Id, Ids(sameType));
            Assert.All(sameType, term => Assert.Equal(expected.Type, term.GetProperty("type").GetString()));
        }

        var managed = (await ListTermsAsync(admin.Client, "&type=Tag&includeArchived=true")).Select(ReadTerm).ToList();
        Assert.Contains(tag, managed);
        Assert.Contains(archived, managed);
        Assert.DoesNotContain(technology, managed);

        await EditTermAsync(admin.Client, archived, archived.ETag).EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Contains(archived.Id, Ids(await ListTermsAsync(anonymous)));
    }

    [Fact]
    public async Task Terms_are_managed_only_with_the_taxonomy_permission_and_mfa()
    {
        var term = await CreateTermAsync(await CreateEditorialAdminAsync());

        async Task AssertRefusedAsync(HttpClient client, HttpStatusCode expected)
        {
            await client.GetAsync($"{Terms}?includeArchived=true").EnsureStatusAsync(expected);
            await PostTermAsync(client, "Tag", $"t-{Guid.NewGuid():N}").EnsureStatusAsync(expected);
            await PostTermAsync(client, "Vendor", $"t-{Guid.NewGuid():N}").EnsureStatusAsync(expected);
            await EditTermAsync(client, term, term.ETag, "Alterado").EnsureStatusAsync(expected);
        }

        await AssertRefusedAsync(factory.CreateClient(), HttpStatusCode.Unauthorized);
        await AssertRefusedAsync(
            (await factory.CreateUserAsync((Roles.Contributor, Module), (Roles.Reviewer, Module))).Client, HttpStatusCode.Forbidden);
        await AssertRefusedAsync((await factory.CreateUserAsync((Roles.EditorialAdmin, Module))).Client, HttpStatusCode.Forbidden);
        await AssertRefusedAsync(
            (await (await factory.CreateUserAsync((Roles.PlatformAdmin, null))).EnableMfaAsync()).Client, HttpStatusCode.Forbidden);

        Assert.Equal(term, await FindTermAsync(await CreateEditorialAdminAsync(), term.Id));
    }

    [Fact]
    public async Task Term_slug_is_unique_within_its_type()
    {
        var admin = await CreateEditorialAdminAsync();
        var tag = await CreateTermAsync(admin);
        var other = await CreateTermAsync(admin);

        await PostTermAsync(admin.Client, "Tag", tag.Slug).EnsureStatusAsync(HttpStatusCode.Conflict);
        foreach (var type in new[] { "Technology", "Vendor" })
        {
            await PostTermAsync(admin.Client, type, tag.Slug).EnsureStatusAsync(HttpStatusCode.Created);
            await PostTermAsync(admin.Client, type, tag.Slug).EnsureStatusAsync(HttpStatusCode.Conflict);
        }

        await EditTermAsync(admin.Client, other, other.ETag, slug: tag.Slug).EnsureStatusAsync(HttpStatusCode.Conflict);
        Assert.Equal(other, await FindTermAsync(admin, other.Id));

        await EditTermAsync(admin.Client, tag, tag.ETag, isActive: false).EnsureStatusAsync(HttpStatusCode.OK);
        await PostTermAsync(admin.Client, "Tag", tag.Slug).EnsureStatusAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Terms_refuse_invalid_input()
    {
        var admin = await CreateEditorialAdminAsync();
        var term = await CreateTermAsync(admin);
        var limit = $"{Guid.NewGuid():N}".PadRight(100, 'a');

        foreach (var invalid in new object[]
                 {
                     new { name = "x", slug = "x" },
                     new { type = "Supplier", name = "x", slug = "x" },
                     new { type = 0, name = "x", slug = "x" },
                     new { type = "Tag", name = " ", slug = "x" },
                     new { type = "Tag", name = "a\0b", slug = "x" },
                     new { type = "Tag", name = limit + "a", slug = "x" },
                     new { type = "Tag", name = "x", slug = limit + "a" },
                     new { type = "Tag", name = "x", slug = "Com Espaço" }
                 })
        {
            await admin.Client.PostAsJsonAsync(Terms, invalid).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        foreach (var invalid in new object[]
                 {
                     new { name = "x", slug = "x" },
                     new { name = " ", slug = "x", isActive = true },
                     new { name = "x", slug = "-x", isActive = true },
                     new { type = "Technology", name = "x", slug = "x", isActive = true }
                 })
        {
            await SendAsync(admin.Client, HttpMethod.Put, $"{Terms}/{term.Id}", invalid, term.ETag)
                .EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        Assert.Equal(term, await FindTermAsync(admin, term.Id));
        await factory.CreateClient().GetAsync($"{Terms}?type=Supplier").EnsureStatusAsync(HttpStatusCode.BadRequest);
        await PostTermAsync(admin.Client, "Tag", limit).EnsureStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Term_updates_require_the_current_etag()
    {
        var admin = await CreateEditorialAdminAsync();
        var created = await CreateTermAsync(admin);

        await EditTermAsync(admin.Client, created, null).EnsureStatusAsync(HttpStatusCode.PreconditionRequired);
        foreach (var malformed in new[] { "*", created.ETag.Trim('"'), $"W/{created.ETag}" })
        {
            await EditTermAsync(admin.Client, created, malformed).EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        }

        await EditTermAsync(admin.Client, created with { Id = Guid.NewGuid().ToString() }, created.ETag)
            .EnsureStatusAsync(HttpStatusCode.NotFound);

        var updated = await ReadTermAsync(await EditTermAsync(admin.Client, created, created.ETag, " Primeira ")
            .EnsureStatusAsync(HttpStatusCode.OK));
        Assert.NotEqual(created.ETag, updated.ETag);
        Assert.Equal(created with { Name = "Primeira", ETag = updated.ETag }, updated);
        await EditTermAsync(admin.Client, created, created.ETag, "Atrasada").EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        Assert.Equal(updated, await FindTermAsync(admin, created.Id));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_term_edits_do_not_overwrite_each_other()
    {
        var admin = await CreateEditorialAdminAsync();
        var term = await CreateTermAsync(admin);

        await using var paused = StartedBeforeSave(() =>
            EditTermAsync(admin.Client, term, term.ETag, "Vencedora").EnsureStatusAsync(HttpStatusCode.OK));
        await EditTermAsync(ClientOf(paused, admin), term, term.ETag, "Atrasada")
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);

        Assert.Equal("Vencedora", (await FindTermAsync(admin, term.Id)).Name);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_terms_with_the_same_slug_create_only_one()
    {
        var admin = await CreateEditorialAdminAsync();
        var slug = $"t-{Guid.NewGuid():N}";

        Task<HttpResponseMessage>? second = null;
        await using var paused = StartedBeforeSave(() => second = PostTermAsync(admin.Client, "Tag", slug));
        var first = await PostTermAsync(ClientOf(paused, admin), "Tag", slug);

        // Em máquina lenta a segunda pode gravar depois da primeira.
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], new[] { first.StatusCode, (await second!).StatusCode }.Order());
        Assert.Single((await ListTermsAsync(admin.Client, "&includeArchived=true")).Select(ReadTerm), t => t.Slug == slug);
    }

    private static object ContentWith(params string[] termIds) => Content("Caso com termos", termIds: termIds);

    private static async Task<Draft> CreateDraftWithAsync(Team team, params string[] termIds) =>
        await ReadDraftAsync(await CreateAsync(team, JsonSerializer.SerializeToNode(ContentWith(termIds))!)
            .EnsureStatusAsync(HttpStatusCode.Created));

    private static Task<HttpResponseMessage> PutTermsAsync(HttpClient client, Draft draft, params string[] termIds) =>
        SendAsync(client, HttpMethod.Put, draft.Url, ContentWith(termIds), draft.ETag);

    private static Task<HttpResponseMessage> PostVersionAsync(Team team, Draft draft, params string[] termIds) =>
        team.Author.Client.PostAsJsonAsync($"/api/v1/resources/{draft.ResourceId}/versions", ContentWith(termIds));

    private static async Task<List<string>> TermNamesAsync(HttpClient client, string url) =>
        [.. (await (await client.GetAsync(url).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync())
            .GetProperty("terms").EnumerateArray().Select(t => t.GetProperty("name").GetString()!)];

    private static async Task<List<string>> TermIdsAsync(HttpClient client, string url) =>
        [.. (await (await client.GetAsync(url).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync())
            .GetProperty("content").GetProperty("termIds").EnumerateArray().Select(t => t.GetString()!)];

    private static async Task<TermState> RenameTermAsync(TestUser admin, TermState term, string name, bool isActive = true) =>
        await ReadTermAsync(await EditTermAsync(admin.Client, term, term.ETag, name, isActive: isActive)
            .EnsureStatusAsync(HttpStatusCode.OK));

    [Fact]
    public async Task Terms_follow_the_version_and_the_public_sees_the_old_ones_until_approval()
    {
        var team = await CreateTeamAsync();
        var anonymous = factory.CreateClient();
        var tag = await RenameTermAsync(team.Admin, await CreateTermAsync(team.Admin), "B tag");
        var technology = await RenameTermAsync(team.Admin, await CreateTermAsync(team.Admin, "Technology"), "A tecnologia");
        var other = await RenameTermAsync(team.Admin, await CreateTermAsync(team.Admin), "C nova");

        var first = await CreateDraftWithAsync(team, tag.Id, technology.Id);
        Assert.Equal(["A tecnologia", "B tag"], await TermNamesAsync(team.Author.Client, first.Url));
        Assert.Equal([technology.Id, tag.Id], await TermIdsAsync(team.Author.Client, first.Url));
        var submission = await SubmitAsync(team, first);
        var submissionUrl = $"/api/v1/moderation/submissions/{submission}";
        Assert.Equal(["A tecnologia", "B tag"], await TermNamesAsync(team.Reviewer.Client, submissionUrl));
        Assert.Equal([technology.Id, tag.Id], await TermIdsAsync(team.Reviewer.Client, submissionUrl));
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);

        var publicUrl = $"/api/v1/resources/{first.ResourceId}";
        var term = (await (await anonymous.GetAsync(publicUrl)).ReadJsonAsync()).GetProperty("terms")[0];
        Assert.Equal(["name", "slug", "termId", "type"], term.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("Technology", term.GetProperty("type").GetString());

        var second = await ReadDraftAsync(await PostVersionAsync(team, first, other.Id).EnsureStatusAsync(HttpStatusCode.Created));
        Assert.Equal(["A tecnologia", "B tag"], await TermNamesAsync(anonymous, publicUrl));
        var secondSubmission = await SubmitAsync(team, second);
        Assert.Equal(["A tecnologia", "B tag"], await TermNamesAsync(anonymous, publicUrl));
        await DecideAsync(team.Reviewer, secondSubmission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal(["C nova"], await TermNamesAsync(anonymous, publicUrl));
        Assert.Equal(["A tecnologia", "B tag"], await TermNamesAsync(team.Author.Client, first.Url));

        await RenameTermAsync(team.Admin, other, "C renomeada", isActive: false);
        Assert.Equal(["C renomeada"], await TermNamesAsync(anonymous, publicUrl));
        Assert.Equal(["C renomeada"], await TermNamesAsync(team.Author.Client, second.Url));
        Assert.Equal(
            ["C renomeada"],
            await TermNamesAsync(team.Reviewer.Client, $"/api/v1/moderation/submissions/{secondSubmission}"));
    }

    [Fact]
    public async Task Terms_do_not_change_after_submission_and_survive_an_appeal()
    {
        var team = await CreateTeamAsync();
        var other = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var term = await CreateTermAsync(team.Admin);
        var draft = await CreateDraftWithAsync(team, term.Id);
        var submission = await SubmitAsync(team, draft);
        var submitted = await ReadDraftAsync(await team.Author.Client.GetAsync(draft.Url));

        await PutTermsAsync(team.Author.Client, submitted).EnsureStatusAsync(HttpStatusCode.Conflict);

        await DecideAsync(team.Reviewer, submission, "reject", new { justification = "Fora do escopo." })
            .EnsureStatusAsync(HttpStatusCode.OK);
        var appeal = await (await DecideAsync(team.Author, submission, "appeals", new { justification = "Está no escopo." })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        await other.Client.PostAsJsonAsync(
                $"/api/v1/moderation/appeals/{appeal.GetProperty("appealId").GetString()}/decision",
                new { decision = "Accepted", reason = "Procede." })
            .EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal([term.Name], await TermNamesAsync(other.Client, $"/api/v1/moderation/submissions/{submission}"));
    }

    [Fact]
    public async Task Terms_refuse_missing_repeated_unknown_and_excessive_values()
    {
        var team = await CreateTeamAsync();
        var ids = await CreateTermsOfEveryTypeAsync(team.Admin, 21);
        var published = (await PublishAsync(team)).Draft;
        var draft = await CreateDraftWithAsync(team, ids[0]);
        var absent = JsonSerializer.SerializeToNode(ContentWith())!;
        absent.AsObject().Remove("termIds");
        var invalid = new List<JsonNode> { absent };
        foreach (var value in new JsonNode?[]
                 {
                     null, ids[0], new JsonArray((JsonNode?)null), new JsonArray(""), new JsonArray("x"),
                     new JsonArray(ids[0], ids[0]), new JsonArray(ids[0], ids[0].ToUpperInvariant()),
                     new JsonArray(ids[0], Guid.NewGuid().ToString()), new JsonArray(Guid.Empty.ToString()),
                     JsonSerializer.SerializeToNode(ids)
                 })
        {
            var content = JsonSerializer.SerializeToNode(ContentWith())!;
            content["termIds"] = value;
            invalid.Add(content);
        }

        foreach (var content in invalid)
        {
            await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.BadRequest);
            await team.Author.Client.PostAsJsonAsync($"/api/v1/resources/{published.ResourceId}/versions", content)
                .EnsureStatusAsync(HttpStatusCode.BadRequest);
            await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, content, draft.ETag)
                .EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        // A recusa desfaz tudo: o ETag antigo ainda vale, os termos continuam e nenhuma versão ficou aberta.
        Assert.Equal([ids[0]], await TermIdsAsync(team.Author.Client, draft.Url));
        await PutTermsAsync(team.Author.Client, draft, [.. ids.Take(20)]).EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal(ids.Take(20).Order(), (await TermIdsAsync(team.Author.Client, draft.Url)).Order());
        await PostVersionAsync(team, published).EnsureStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Sources_are_required_so_that_omitting_them_does_not_erase_the_saved_ones()
    {
        var team = await CreateTeamAsync();
        var published = (await PublishAsync(team)).Draft;
        var versions = $"/api/v1/resources/{published.ResourceId}/versions";
        var draft = await ReadDraftAsync(await CreateAsync(team, FullContent()).EnsureStatusAsync(HttpStatusCode.Created));

        var absent = FullContent();
        absent.AsObject().Remove("sources");
        var explicitNull = FullContent();
        explicitNull["sources"] = null;
        var excessive = FullContent();
        excessive["sources"] = new JsonArray(
            [.. Enumerable.Range(0, 21).Select(_ => FullContent()["sources"]![0]!.DeepClone())]);
        foreach (var content in new[] { absent, explicitNull, excessive })
        {
            await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.BadRequest);
            await team.Author.Client.PostAsJsonAsync(versions, content).EnsureStatusAsync(HttpStatusCode.BadRequest);
            await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, content, draft.ETag)
                .EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        async Task<int> SourceCountAsync() =>
            (await (await team.Author.Client.GetAsync(draft.Url).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync())
                .GetProperty("content").GetProperty("sources").GetArrayLength();

        Assert.Equal(1, await SourceCountAsync());
        var empty = FullContent();
        empty["sources"] = new JsonArray();
        await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, empty, draft.ETag).EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal(0, await SourceCountAsync());
        await team.Author.Client.PostAsJsonAsync(versions, empty).EnsureStatusAsync(HttpStatusCode.Created);
    }

    private static async Task AssertMissingAsync(Task<HttpResponseMessage> request, params string[] fields)
    {
        var problem = await (await request.EnsureStatusAsync(HttpStatusCode.BadRequest)).ReadJsonAsync();
        Assert.Equal("validation_error", problem.GetProperty("code").GetString());
        Assert.Equal(fields.Order(), problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order());
        Assert.DoesNotContain("Testalume", problem.GetRawText());
        Assert.DoesNotContain("Dto", problem.GetRawText());
    }

    private static JsonObject Parent(JsonNode content, string path) =>
        (path.StartsWith("details.", StringComparison.Ordinal) ? content["details"]! : content).AsObject();

    [Theory]
    [InlineData("summary", "null")]
    [InlineData("changeSummary", "null")]
    [InlineData("details.preconditions", "[]")]
    [InlineData("details.objective", "null")]
    [InlineData("details.testType", "null")]
    [InlineData("details.risk", "null")]
    public async Task Omitting_a_field_does_not_erase_it_but_the_empty_value_does(string path, string empty)
    {
        var team = await CreateTeamAsync();
        var versions = $"/api/v1/resources/{(await PublishAsync(team)).Draft.ResourceId}/versions";
        var draft = await ReadDraftAsync(await CreateAsync(team, FullContent()).EnsureStatusAsync(HttpStatusCode.Created));
        var name = path.Split('.')[^1];
        async Task<JsonNode> SavedAsync() => JsonNode.Parse(await team.Author.Client.GetStringAsync(draft.Url))!["content"]!;
        var before = await SavedAsync();

        var absent = FullContent();
        Assert.True(Parent(absent, path).Remove(name));
        await AssertMissingAsync(CreateAsync(team, absent), $"initialVersion.{path}");
        await AssertMissingAsync(team.Author.Client.PostAsJsonAsync(versions, absent), path);
        await AssertMissingAsync(SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, absent, draft.ETag), path);
        Assert.True(JsonNode.DeepEquals(before, await SavedAsync()));

        var cleared = FullContent();
        Parent(cleared, path)[name] = JsonNode.Parse(empty);
        await CreateAsync(team, cleared).EnsureStatusAsync(HttpStatusCode.Created);
        await team.Author.Client.PostAsJsonAsync(versions, cleared).EnsureStatusAsync(HttpStatusCode.Created);
        await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, cleared, draft.ETag).EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal(empty, Parent(await SavedAsync(), path)[name]?.ToJsonString() ?? "null");
    }

    [Fact]
    public async Task Omitting_the_parent_category_does_not_unlink_it_but_null_does()
    {
        var admin = await CreateEditorialAdminAsync();
        var parent = await CreateCategoryAsync(admin);
        var child = await CreateCategoryAsync(admin);
        child = ReadCategory(await (await EditCategoryAsync(admin.Client, child.Id, child.ETag, parentId: parent.Id)
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync());

        var absent = new { name = "x", slug = $"x-{Guid.NewGuid():N}", isPublishable = true };
        await AssertMissingAsync(admin.Client.PostAsJsonAsync(Categories, absent), "parentCategoryId");
        await AssertMissingAsync(
            SendAsync(admin.Client, HttpMethod.Put, $"{Categories}/{child.Id}", absent, child.ETag), "parentCategoryId");
        Assert.Equal(child, await FindCategoryAsync(admin, child.Id));

        await EditCategoryAsync(admin.Client, child.Id, child.ETag, parentId: null).EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Null((await FindCategoryAsync(admin, child.Id)).ParentId);
    }

    [Fact]
    public async Task Missing_fields_are_named_with_the_full_path_at_every_level()
    {
        var team = await CreateTeamAsync();
        var draft = await CreateDraftAsync(team);

        async Task AssertAsync(Action<JsonNode> change, params string[] fields)
        {
            var content = FullContent();
            change(content);
            await AssertMissingAsync(CreateAsync(team, content), [.. fields.Select(field => $"initialVersion.{field}")]);
            await AssertMissingAsync(SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, content, draft.ETag), fields);
        }

        await AssertAsync(c => c.AsObject().Remove("sources"), "sources");
        await AssertAsync(
            c =>
            {
                foreach (var name in c.AsObject().Select(p => p.Key).Where(key => key != "details").ToList())
                {
                    c.AsObject().Remove(name);
                }
            },
            "title", "summary", "language", "changeSummary", "origin", "aiAssisted", "sources", "termIds");
        await AssertAsync(c => c["details"]!.AsObject().Remove("kind"), "details.kind");
        await AssertAsync(
            c => c["details"] = new JsonObject { ["kind"] = "test-case" },
            "details.objective", "details.testType", "details.risk", "details.preconditions", "details.steps", "details.priority");
        await AssertAsync(
            c => c["details"]!["steps"]!.AsArray().Add(new JsonObject { ["order"] = 2 }),
            "details.steps[1].action", "details.steps[1].expectedResult");
        await AssertAsync(
            c => c["sources"]!.AsArray().Add(new JsonObject { ["publisher"] = "x" }),
            "sources[1].url", "sources[1].title", "sources[1].accessedAt");
    }

    [Fact]
    public async Task Archived_term_is_accepted_only_where_the_resource_already_uses_it()
    {
        var team = await CreateTeamAsync();
        var term = await CreateTermAsync(team.Admin);
        var used = await CreateDraftWithAsync(team, term.Id);
        var unused = await CreateDraftWithAsync(team);
        await RenameTermAsync(team.Admin, term, term.Name, isActive: false);

        await CreateAsync(team, JsonSerializer.SerializeToNode(ContentWith(term.Id))!).EnsureStatusAsync(HttpStatusCode.BadRequest);
        await PutTermsAsync(team.Author.Client, unused, term.Id).EnsureStatusAsync(HttpStatusCode.BadRequest);

        used = await ReadDraftAsync(await PutTermsAsync(team.Author.Client, used, term.Id).EnsureStatusAsync(HttpStatusCode.OK));
        await DecideAsync(team.Reviewer, await SubmitAsync(team, used), "approve").EnsureStatusAsync(HttpStatusCode.OK);
        var second = await ReadDraftAsync(await PostVersionAsync(team, used, term.Id).EnsureStatusAsync(HttpStatusCode.Created));
        second = await ReadDraftAsync(await PutTermsAsync(team.Author.Client, second).EnsureStatusAsync(HttpStatusCode.OK));
        Assert.Empty(await TermIdsAsync(team.Author.Client, second.Url));

        // Só a versão 1 ainda usa o termo.
        await PutTermsAsync(team.Author.Client, second, term.Id).EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal([term.Id], await TermIdsAsync(team.Author.Client, second.Url));
    }

    private async Task<Draft> PublishWithAsync(Team team, params string[] termIds)
    {
        var draft = await CreateDraftWithAsync(team, termIds);
        await DecideAsync(team.Reviewer, await SubmitAsync(team, draft), "approve").EnsureStatusAsync(HttpStatusCode.OK);
        return draft;
    }

    private async Task<(List<string> Ids, bool HasNext)> SearchAsync(string query)
    {
        var page = await (await factory.CreateClient().GetAsync($"/api/v1/resources?{query}")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        return ([.. page.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("resourceId").GetString()!).Order()],
            page.GetProperty("hasNext").GetBoolean());
    }

    [Fact]
    public async Task Term_filter_requires_every_term_and_combines_with_the_other_filters()
    {
        var team = await CreateTeamAsync();
        var tag = await CreateTermAsync(team.Admin);
        var technology = await CreateTermAsync(team.Admin, "Technology");
        var both = (await PublishWithAsync(team, tag.Id, technology.Id)).ResourceId;
        var onlyTag = (await PublishWithAsync(team, tag.Id)).ResourceId;
        var onlyTechnology = (await PublishWithAsync(team, technology.Id)).ResourceId;
        var bothTerms = $"termId={tag.Id}&termId={technology.Id}";

        async Task AssertFoundAsync(string query, params string[] expected) =>
            Assert.Equal(expected.Order(), (await SearchAsync(query)).Ids);

        await AssertFoundAsync($"termId={tag.Id}", both, onlyTag);
        await AssertFoundAsync($"termId={technology.Id}", both, onlyTechnology);
        await AssertFoundAsync(bothTerms, both);
        Assert.False((await SearchAsync($"{bothTerms}&pageSize=1")).HasNext);
        Assert.True((await SearchAsync($"termId={tag.Id}&pageSize=1")).HasNext);

        var filters = $"{bothTerms}&q=termos&moduleKey={Module}&language=pt-BR&sort=titleAsc&categoryId=";
        await AssertFoundAsync(filters + team.CategoryId, both);
        await AssertFoundAsync(filters + Guid.NewGuid());
        await AssertFoundAsync($"{bothTerms}&q=ausente");
        await AssertFoundAsync($"{bothTerms}&language=en-US");

        await AssertFoundAsync($"termId={Guid.NewGuid()}");
        await AssertFoundAsync($"termId={tag.Id}&termId={Guid.NewGuid()}");

        await RenameTermAsync(team.Admin, tag, tag.Name, isActive: false);
        await AssertFoundAsync($"termId={tag.Id}", both, onlyTag);
    }

    [Fact]
    public async Task Term_filter_sees_only_the_current_published_version()
    {
        var team = await CreateTeamAsync();
        var platform = await (await factory.CreateUserAsync((Roles.PlatformAdmin, null))).EnableMfaAsync();
        var old = await CreateTermAsync(team.Admin);
        var current = await CreateTermAsync(team.Admin);
        // Sempre visível, em outra categoria: um item oculto apareceria ao lado dele ou em hasNext.
        var visible = (await PublishWithAsync(await CreateTeamAsync(), old.Id, current.Id)).ResourceId;

        async Task AssertHiddenAsync(TermState term)
        {
            var (ids, hasNext) = await SearchAsync($"termId={term.Id}&pageSize=1");
            Assert.Equal([visible], ids);
            Assert.False(hasNext);
        }

        async Task AssertShownAsync(TermState term, string resourceId)
        {
            Assert.Contains(resourceId, (await SearchAsync($"termId={term.Id}")).Ids);
            Assert.True((await SearchAsync($"termId={term.Id}&pageSize=1")).HasNext);
        }

        var first = await CreateDraftWithAsync(team, old.Id);
        await AssertHiddenAsync(old);
        var submission = await SubmitAsync(team, first);
        await AssertHiddenAsync(old);
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(old, first.ResourceId);

        var second = await ReadDraftAsync(await PostVersionAsync(team, first, current.Id).EnsureStatusAsync(HttpStatusCode.Created));
        await AssertHiddenAsync(current);
        submission = await SubmitAsync(team, second);
        await AssertHiddenAsync(current);
        await AssertShownAsync(old, first.ResourceId);
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(current, first.ResourceId);
        await AssertHiddenAsync(old);

        var url = $"/api/v1/resources/{first.ResourceId}";
        var incident = new { justification = "Incidente.", incidentReference = "INC-1" };
        await platform.Client.PutAsJsonAsync($"{url}/emergency-block", incident).EnsureStatusAsync(HttpStatusCode.OK);
        await AssertHiddenAsync(current);
        await platform.Client.DeleteAsync($"{url}/emergency-block?incidentReference=INC-1").EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(current, first.ResourceId);

        var reason = new { justification = "Teste." };
        await team.Admin.Client.PostAsJsonAsync($"{url}/archive", reason).EnsureStatusAsync(HttpStatusCode.OK);
        await AssertHiddenAsync(current);
        await team.Admin.Client.PostAsJsonAsync($"{url}/restore", reason).EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(current, first.ResourceId);

        var slug = $"h-{Guid.NewGuid():N}";
        await SendAsync(
                team.Admin.Client, HttpMethod.Put, $"{Categories}/{team.CategoryId}",
                new { name = slug, slug, parentCategoryId = (string?)null, isPublishable = false }, team.CategoryETag)
            .EnsureStatusAsync(HttpStatusCode.OK);
        await AssertHiddenAsync(current);
    }

    [Fact]
    public async Task Term_filter_refuses_invalid_repeated_and_excessive_values()
    {
        var anonymous = factory.CreateClient();
        var ids = await CreateTermsOfEveryTypeAsync(await CreateEditorialAdminAsync(), 6);
        string[][] refused =
        [
            [""], ["%20"], ["abc"], ["%00"], [ids[0], ""], ["", ids[0]], [ids[0], "abc"], [$"{ids[0]},{ids[1]}"],
            [ids[0], ids[0]], [ids[0], ids[0].ToUpperInvariant()], [.. ids]
        ];

        foreach (var values in refused)
        {
            var query = string.Join('&', values.Select(value => $"termId={value}"));
            var response = await anonymous.GetAsync($"/api/v1/resources?{query}");
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{query}: {response.StatusCode}");
            var problem = await response.ReadJsonAsync();
            Assert.Equal("validation_error", problem.GetProperty("code").GetString());
            Assert.Equal(["TermId"], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        }

        Assert.Empty((await SearchAsync(string.Join('&', ids.Take(5).Select(id => $"termId={id}")))).Ids);
    }

    [Fact]
    public async Task Editing_only_the_terms_changes_the_etag()
    {
        var team = await CreateTeamAsync();
        var term = await CreateTermAsync(team.Admin);
        var draft = await CreateDraftWithAsync(team);

        var updated = await ReadDraftAsync(await PutTermsAsync(team.Author.Client, draft, term.Id).EnsureStatusAsync(HttpStatusCode.OK));

        Assert.NotEqual(draft.ETag, updated.ETag);
        await PutTermsAsync(team.Author.Client, draft).EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        Assert.Equal([term.Id], await TermIdsAsync(team.Author.Client, draft.Url));
    }

    [Theory]
    [Trait("Category", "Concurrency")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Simultaneous_edits_of_the_terms_do_not_overwrite_the_first(bool sameTerm)
    {
        var team = await CreateTeamAsync();
        var term = await CreateTermAsync(team.Admin);
        var late = sameTerm ? term : await CreateTermAsync(team.Admin);
        var draft = await CreateDraftWithAsync(team);

        await using var paused = StartedBeforeSave(() =>
            PutTermsAsync(team.Author.Client, draft, term.Id).EnsureStatusAsync(HttpStatusCode.OK));
        await PutTermsAsync(ClientOf(paused, team.Author), draft, late.Id).EnsureStatusAsync(HttpStatusCode.PreconditionFailed);

        Assert.Equal([term.Id], await TermIdsAsync(team.Author.Client, draft.Url));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Term_archived_before_the_draft_checks_it_is_refused()
    {
        var team = await CreateTeamAsync();
        var term = await CreateTermAsync(team.Admin);
        var draft = await CreateDraftWithAsync(team);

        await using var paused = StartedBeforeSave(() => RenameTermAsync(team.Admin, term, term.Name, isActive: false));
        await PutTermsAsync(ClientOf(paused, team.Author), draft, term.Id).EnsureStatusAsync(HttpStatusCode.BadRequest);

        Assert.Empty(await TermIdsAsync(team.Author.Client, draft.Url));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Archiving_a_term_waits_for_the_draft_that_already_checked_it()
    {
        var team = await CreateTeamAsync();
        var term = await CreateTermAsync(team.Admin);
        var draft = await CreateDraftWithAsync(team);

        Task<TermState>? archiving = null;
        var waited = false;
        await using var paused = StartedBeforeSave(
            async () =>
            {
                archiving = RenameTermAsync(team.Admin, term, term.Name, isActive: false);
                await Task.WhenAny(archiving, Task.Delay(TimeSpan.FromMilliseconds(700)));
                waited = !archiving.IsCompleted;
            },
            save: 2);
        await PutTermsAsync(ClientOf(paused, team.Author), draft, term.Id).EnsureStatusAsync(HttpStatusCode.OK);

        Assert.True(waited);
        Assert.False((await archiving!).IsActive);
        Assert.Equal([term.Id], await TermIdsAsync(team.Author.Client, draft.Url));
    }

    [Fact]
    public async Task Invalid_or_oversized_content_is_rejected()
    {
        var team = await CreateTeamAsync();

        Task<HttpResponseMessage> CreateAsync(object content) => team.Author.Client.PostAsJsonAsync(
            "/api/v1/resources", new { moduleKey = Module, categoryId = team.CategoryId, initialVersion = content });

        var outOfOrder = System.Text.Json.JsonSerializer.SerializeToNode(Content("x"))!;
        outOfOrder["details"]!["steps"]![0]!["order"] = 2;
        await CreateAsync(outOfOrder).EnsureStatusAsync(HttpStatusCode.BadRequest);

        var clientControlledState = System.Text.Json.JsonSerializer.SerializeToNode(Content("x"))!;
        clientControlledState["status"] = "Published";
        await CreateAsync(clientControlledState).EnsureStatusAsync(HttpStatusCode.BadRequest);

        var textualNumber = System.Text.Json.JsonSerializer.SerializeToNode(Content("x"))!;
        textualNumber["details"]!["steps"]![0]!["order"] = "1";
        await CreateAsync(textualNumber).EnsureStatusAsync(HttpStatusCode.BadRequest);

        await CreateAsync(Content(new string('a', 200_000))).EnsureStatusAsync(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task Fixed_options_in_the_body_accept_only_one_exact_value()
    {
        var team = await CreateTeamAsync();

        Task<HttpResponseMessage> CreateAsync(string field, JsonNode? value)
        {
            var content = JsonSerializer.SerializeToNode(Content("x"))!;
            (field is "priority" or "testType" or "risk" ? content["details"]! : content)[field] = value;
            return team.Author.Client.PostAsJsonAsync(
                "/api/v1/resources", new { moduleKey = Module, categoryId = team.CategoryId, initialVersion = content });
        }

        foreach (var (field, valid, combined, nullable) in new[]
                 {
                     ("origin", "External", "Original, External", false),
                     ("priority", "P1", "P0, P1", false),
                     ("testType", "Security", "Functional, Security", true),
                     ("risk", "High", "Low, High", true),
                     ("language", "en-US", "pt-BR, en-US", false)
                 })
        {
            foreach (var invalid in new JsonNode?[] { combined, "", " ", "0", 0, valid.ToLowerInvariant(), $" {valid}" })
            {
                await CreateAsync(field, invalid?.DeepClone()).EnsureStatusAsync(HttpStatusCode.BadRequest);
            }

            await CreateAsync(field, null).EnsureStatusAsync(nullable ? HttpStatusCode.Created : HttpStatusCode.BadRequest);
            await CreateAsync(field, valid).EnsureStatusAsync(HttpStatusCode.Created);
        }

        foreach (var invalid in new[] { "Tag, Technology", "Tag,Tag", "", "0", "tag" })
        {
            await PostTermAsync(team.Admin.Client, invalid, $"t-{Guid.NewGuid():N}").EnsureStatusAsync(HttpStatusCode.BadRequest);
        }
    }

    [Theory]
    [InlineData("/api/v1/terms", "type", "Tag", "Technology")]
    [InlineData("/api/v1/me/contributions", "versionStatus", "Draft", "InReview")]
    [InlineData("/api/v1/resources", "language", "pt-BR", "en-US")]
    [InlineData("/api/v1/resources", "sort", "updatedAtDesc", "titleAsc")]
    [InlineData("/api/v1/resources", "moduleKey", Module, Module)]
    [InlineData("/api/v1/moderation/queue", "moduleKey", Module, Module)]
    public async Task Fixed_options_in_the_query_accept_only_one_exact_value(string path, string name, string first, string second)
    {
        var user = await (await factory.CreateUserAsync((Roles.Contributor, Module), (Roles.Reviewer, Module))).EnableMfaAsync();

        foreach (var invalid in new[] { $"{first},{second}", $"{first}, {second}", "", " ", "0", first.ToUpperInvariant(), $" {first}" })
        {
            var response = await user.Client.GetAsync($"{path}?{name}={Uri.EscapeDataString(invalid)}")
                .EnsureStatusAsync(HttpStatusCode.BadRequest);
            Assert.Equal("validation_error", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        }

        foreach (var repeated in new[] { first, second, "" })
        {
            await user.Client.GetAsync($"{path}?{name}={first}&{name}={repeated}").EnsureStatusAsync(HttpStatusCode.BadRequest);
            await user.Client.GetAsync($"{path}?{name}={repeated}&{name}={first}").EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        await user.Client.GetAsync(path).EnsureStatusAsync(HttpStatusCode.OK);
        await user.Client.GetAsync($"{path}?{name}={first}").EnsureStatusAsync(HttpStatusCode.OK);
        await user.Client.GetAsync($"{path}?{name}={second}").EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Repeated_type_filter_is_refused_and_blank_search_is_not()
    {
        var anonymous = factory.CreateClient();

        await anonymous.GetAsync($"{Terms}?type=Tag&type=Technology").EnsureStatusAsync(HttpStatusCode.BadRequest);
        await anonymous.GetAsync("/api/v1/resources?q=").EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Resource_in_a_hidden_category_looks_nonexistent()
    {
        var team = await CreateTeamAsync();
        var stranger = await factory.CreateUserAsync((Roles.Contributor, Module));
        var (draft, _) = await PublishAsync(team);
        var url = $"/api/v1/resources/{draft.ResourceId}";
        var reason = new { justification = "Teste." };
        var incident = new { justification = "Teste.", incidentReference = "INC-1" };

        async Task AssertAllAsync(HttpStatusCode expected)
        {
            await stranger.Client.PostAsJsonAsync($"{url}/versions", Content("x")).EnsureStatusAsync(expected);
            await stranger.Client.PostAsJsonAsync($"{url}/appeals", reason).EnsureStatusAsync(expected);
            await stranger.Client.PostAsJsonAsync($"{url}/archive", reason).EnsureStatusAsync(expected);
            await stranger.Client.PutAsJsonAsync($"{url}/emergency-block", incident).EnsureStatusAsync(expected);
        }

        await AssertAllAsync(HttpStatusCode.Forbidden);
        var slug = $"h-{Guid.NewGuid():N}";
        await SendAsync(
                team.Admin.Client, HttpMethod.Put, $"{Categories}/{team.CategoryId}",
                new { name = slug, slug, parentCategoryId = (string?)null, isPublishable = false }, team.CategoryETag)
            .EnsureStatusAsync(HttpStatusCode.OK);
        await AssertAllAsync(HttpStatusCode.NotFound);

        // Quem é autor continua com acesso.
        await team.Author.Client.PostAsJsonAsync($"{url}/versions", Content("x")).EnsureStatusAsync(HttpStatusCode.Created);
    }

    private static JsonNode FullContent()
    {
        var content = JsonSerializer.SerializeToNode(Content("x"))!;
        content["summary"] = "x";
        content["changeSummary"] = "x";
        content["details"]!["objective"] = "x";
        content["details"]!["testType"] = "Security";
        content["details"]!["risk"] = "High";
        content["details"]!["preconditions"] = new JsonArray("x");
        content["sources"] = new JsonArray(new JsonObject
        {
            ["url"] = "https://example.test/x",
            ["title"] = "x",
            ["publisher"] = "x",
            ["author"] = "x",
            ["accessedAt"] = "2026-01-01T00:00:00Z",
            ["sourceVersion"] = "x",
            ["license"] = "x"
        });
        return content;
    }

    [Fact]
    public async Task Null_and_null_character_are_refused_in_every_content_field()
    {
        var team = await CreateTeamAsync();

        Task<HttpResponseMessage> CreateAsync(JsonNode content) => team.Author.Client.PostAsJsonAsync(
            "/api/v1/resources", new { moduleKey = Module, categoryId = team.CategoryId, initialVersion = content });

        await CreateAsync(FullContent()).EnsureStatusAsync(HttpStatusCode.Created);

        foreach (var list in new Func<JsonNode, JsonNode>[]
                 { c => c["sources"]!, c => c["details"]!["steps"]!, c => c["details"]!["preconditions"]! })
        {
            var onlyNull = FullContent();
            list(onlyNull).ReplaceWith(new JsonArray((JsonNode?)null));
            await CreateAsync(onlyNull).EnsureStatusAsync(HttpStatusCode.BadRequest);
            var withNull = FullContent();
            list(withNull).AsArray().Add((JsonNode?)null);
            await CreateAsync(withNull).EnsureStatusAsync(HttpStatusCode.BadRequest);
            var absent = FullContent();
            list(absent).ReplaceWith((JsonNode?)null);
            await CreateAsync(absent).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        foreach (var field in new Func<JsonNode, JsonNode>[]
                 {
                     c => c["title"]!, c => c["summary"]!, c => c["changeSummary"]!,
                     c => c["details"]!["objective"]!, c => c["details"]!["preconditions"]![0]!,
                     c => c["details"]!["steps"]![0]!["action"]!, c => c["details"]!["steps"]![0]!["expectedResult"]!,
                     c => c["sources"]![0]!["url"]!, c => c["sources"]![0]!["title"]!, c => c["sources"]![0]!["publisher"]!,
                     c => c["sources"]![0]!["author"]!, c => c["sources"]![0]!["sourceVersion"]!, c => c["sources"]![0]!["license"]!
                 })
        {
            var content = FullContent();
            var target = field(content);
            target.ReplaceWith(target.GetValue<string>() + "\0y");
            await CreateAsync(content).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }
    }

    private static Task<HttpResponseMessage> CreateAsync(Team team, JsonNode content) => team.Author.Client.PostAsJsonAsync(
        "/api/v1/resources", new { moduleKey = Module, categoryId = team.CategoryId, initialVersion = content });

    [Fact]
    public async Task Details_kind_is_required_and_may_come_in_any_position()
    {
        var team = await CreateTeamAsync();
        var last = FullContent();
        last["details"]!.AsObject().Remove("kind");
        await CreateAsync(team, last).EnsureStatusAsync(HttpStatusCode.BadRequest);
        last["details"]!["kind"] = "test-case";
        var created = await (await CreateAsync(team, last).EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        var details = created.GetProperty("content").GetProperty("details");
        Assert.Equal("test-case", details.GetProperty("kind").GetString());

        foreach (var kind in new JsonNode?[] { null, "", "unknown", "TestCaseDetailsDto", 0, true, new JsonObject() })
        {
            var content = FullContent();
            content["details"]!["kind"] = kind;
            await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        foreach (var extra in new[] { "unknown", "$id", "$ref", "$type", "$values" })
        {
            var content = FullContent();
            content["details"]![extra] = "1";
            await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        foreach (var invalid in new JsonNode?[] { null, new JsonObject(), new JsonArray(), "test-case" })
        {
            var content = FullContent();
            content["details"] = invalid;
            await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Details_errors_name_the_exact_field()
    {
        var team = await CreateTeamAsync();

        async Task AssertErrorAsync(Action<JsonNode> change, string field)
        {
            var content = FullContent();
            change(content["details"]!);
            var problem = await (await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.BadRequest)).ReadJsonAsync();
            Assert.Equal([$"initialVersion.details.{field}"], problem.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        }

        await AssertErrorAsync(d => d["steps"]![0]!["action"] = new string('a', 2001), "steps[0].action");
        await AssertErrorAsync(d => d["steps"]![0]!["expectedResult"] = " ", "steps[0].expectedResult");
        await AssertErrorAsync(d => d["steps"]![0]!["order"] = 2, "steps");
        await AssertErrorAsync(d => d["steps"] = new JsonArray(), "steps");
        foreach (var objective in new[] { "", " \n", new string('a', 1001) })
        {
            await AssertErrorAsync(d => d["objective"] = objective, "objective");
        }

        var longest = FullContent();
        longest["details"]!["objective"] = new string('a', 1000);
        await CreateAsync(team, longest).EnsureStatusAsync(HttpStatusCode.Created);
        await AssertErrorAsync(d => d["preconditions"] = new JsonArray("a\0b"), "preconditions[0]");
        await AssertErrorAsync(d => d["preconditions"] = new JsonArray(new string('a', 1001)), "preconditions");
        await AssertErrorAsync(
            d => d["preconditions"] = JsonSerializer.SerializeToNode(Enumerable.Repeat("x", 26)), "preconditions");
    }

    private static JsonNode WithAction(string action)
    {
        var content = FullContent();
        content["details"]!["steps"]![0]!["action"] = action;
        return content;
    }

    private static async Task<string> ActionAsync(Team team, string versionUrl) =>
        (await (await team.Author.Client.GetAsync(versionUrl).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync())
            .GetProperty("content").GetProperty("details").GetProperty("steps")[0].GetProperty("action").GetString()!;

    [Fact]
    public async Task Editing_only_the_details_changes_the_etag()
    {
        var team = await CreateTeamAsync();
        var draft = await ReadDraftAsync(await CreateAsync(team, WithAction("antes")).EnsureStatusAsync(HttpStatusCode.Created));

        var updated = await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, WithAction("depois"), draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.OK);

        Assert.NotEqual(draft.ETag, updated.Headers.ETag!.Tag);
        Assert.Equal("depois", await ActionAsync(team, draft.Url));
        await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, WithAction("atrasada"), draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        Assert.Equal("depois", await ActionAsync(team, draft.Url));
    }

    [Theory]
    [InlineData("objective", "Outro objetivo")]
    [InlineData("testType", "Usability")]
    [InlineData("risk", "Low")]
    public async Task Editing_only_the_objective_the_type_or_the_risk_changes_the_etag(string field, string value)
    {
        var team = await CreateTeamAsync();
        var draft = await ReadDraftAsync(await CreateAsync(team, FullContent()).EnsureStatusAsync(HttpStatusCode.Created));
        var content = JsonNode.Parse(await team.Author.Client.GetStringAsync(draft.Url))!["content"]!;
        content["details"]![field] = value;

        var updated = await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, content, draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.OK);

        Assert.NotEqual(draft.ETag, updated.Headers.ETag!.Tag);
        Assert.True(JsonNode.DeepEquals(content, JsonNode.Parse(await team.Author.Client.GetStringAsync(draft.Url))!["content"]));
        await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, FullContent(), draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
    }

    [Fact]
    public async Task Simultaneous_edit_of_the_details_does_not_overwrite_the_first()
    {
        var team = await CreateTeamAsync();
        var draft = await ReadDraftAsync(await CreateAsync(team, WithAction("antes")).EnsureStatusAsync(HttpStatusCode.Created));

        // A primeira edição é gravada depois que a segunda já leu o rascunho; só o banco pode recusar a segunda.
        await using var paused = PausedAt(Permissions.ResourceEditOwn, () =>
            SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, WithAction("primeira"), draft.ETag)
                .EnsureStatusAsync(HttpStatusCode.OK));
        await SendAsync(ClientOf(paused, team.Author), HttpMethod.Put, draft.Url, WithAction("segunda"), draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);

        Assert.Equal("primeira", await ActionAsync(team, draft.Url));
    }

    [Fact]
    public async Task New_version_copies_the_details_without_touching_the_published_ones()
    {
        var team = await CreateTeamAsync();
        var first = await ReadDraftAsync(await CreateAsync(team, WithAction("original")).EnsureStatusAsync(HttpStatusCode.Created));
        await DecideAsync(team.Reviewer, await SubmitAsync(team, first), "approve").EnsureStatusAsync(HttpStatusCode.OK);
        var published = JsonNode.Parse(await team.Author.Client.GetStringAsync(first.Url))!["content"]!;

        var second = await ReadDraftAsync(await team.Author.Client.PostAsJsonAsync(
                $"/api/v1/resources/{first.ResourceId}/versions", published)
            .EnsureStatusAsync(HttpStatusCode.Created));
        var copy = JsonNode.Parse(await team.Author.Client.GetStringAsync(second.Url))!["content"]!;
        Assert.True(JsonNode.DeepEquals(published, copy));

        await SendAsync(team.Author.Client, HttpMethod.Put, second.Url, WithAction("alterada"), second.ETag)
            .EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal("original", await ActionAsync(team, first.Url));
        var visible = await (await factory.CreateClient().GetAsync($"/api/v1/resources/{first.ResourceId}")).ReadJsonAsync();
        Assert.Equal("original", visible.GetProperty("details").GetProperty("steps")[0].GetProperty("action").GetString());
    }

    private async Task<string> PublishContentAsync(Team team, JsonNode content)
    {
        var draft = await ReadDraftAsync(await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.Created));
        await DecideAsync(team.Reviewer, await SubmitAsync(team, draft), "approve").EnsureStatusAsync(HttpStatusCode.OK);
        return draft.ResourceId;
    }

    [Fact]
    public async Task Search_requires_every_word_in_any_part_of_the_content()
    {
        var team = await CreateTeamAsync();
        var content = FullContent();
        content["title"] = "Cobrança recorrente";
        content["summary"] = "Cartao em C# e .NET";
        content["details"]!["preconditions"] = new JsonArray("Usuário logado", "Saldo de 100% em a_b");
        content["details"]!["steps"] = new JsonArray(
            new JsonObject { ["order"] = 1, ["action"] = @"Abrir C:\Temp", ["expectedResult"] = "Exibe ERR_CONNECTION_RESET" },
            new JsonObject { ["order"] = 2, ["action"] = "Reenviar", ["expectedResult"] = "ÊXITO" });
        var found = await PublishContentAsync(team, content);
        // Só apareceria se %, _ ou \ valessem como curinga ou escape.
        content = FullContent();
        content["title"] = "100x axb CTemp C:Temp ERRxCONNECTIONxRESET";
        var decoy = await PublishContentAsync(team, content);

        async Task AssertFoundAsync(string text, params string[] expected)
        {
            var (ids, _) = await SearchAsync($"categoryId={team.CategoryId}&q={Uri.EscapeDataString(text)}");
            Assert.True(expected.Order().SequenceEqual(ids), $"{text}: {ids.Count}");
        }

        string[] matches =
        [
            "cobrança", "cobranca", "COBRANÇA", "cobranc\u0327a", "cartão", "usuario", "saldo", "reenviar", "exito",
            "exito cobranca", "cobranca\u00A0exito", "  temp   logado cartao saldo ", "obran", "obran onnec",
            "C#", ".net", "ERR_CONNECTION_RESET", "err_connection", "100%", "%", "a_b", "_", @"c:\temp", @"\"
        ];
        foreach (var text in matches)
        {
            await AssertFoundAsync(text, found);
        }

        foreach (var text in new[] { "cobranca ausente", "recorrentecartao", "recorrente\\ncartao", "100_", "test-case" })
        {
            await AssertFoundAsync(text);
        }

        foreach (var text in new[] { "", " ", "\u0301", "temp", string.Join(' ', Enumerable.Repeat("e", 50)) })
        {
            await AssertFoundAsync(text, found, decoy);
        }

        await AssertFoundAsync("a b c d e i l m n o r s t u 0 1 # % _ . : \\ aa bb");
        await AssertFoundAsync("a b c d e i l m n o r s t u 0 1 # % _ . : \\ ab er ca", found);
        await factory.CreateClient().GetAsync($"/api/v1/resources?q={new string('a', 101)}").EnsureStatusAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Search_accepts_fifty_words_and_combines_with_every_filter()
    {
        var team = await CreateTeamAsync();
        var tag = await CreateTermAsync(team.Admin);
        const string words = "a b c d e f g h i j k l m n o p q r s t u v w x y z 0 1 2 3 4 5 6 7 8 9 ! @ # $ % ^ & * ( ) - _ = +";
        Assert.Equal(50, words.Split(' ').Length);

        var content = WithAction(words.Replace(" ", ""));
        content["termIds"] = new JsonArray(tag.Id);
        var found = await PublishContentAsync(team, content);
        await PublishContentAsync(team, WithAction(words.Replace(" ", "")));
        content = FullContent();
        content["termIds"] = new JsonArray(tag.Id);
        await PublishContentAsync(team, content);

        var filters = $"q={Uri.EscapeDataString(words)}&termId={tag.Id}&moduleKey={Module}&sort=titleAsc&pageSize=1";
        var (ids, hasNext) = await SearchAsync($"{filters}&language=pt-BR&categoryId={team.CategoryId}");
        Assert.Equal([found], ids);
        Assert.False(hasNext);
        Assert.Empty((await SearchAsync($"{filters}&language=en-US")).Ids);
        Assert.Empty((await SearchAsync($"{filters}&categoryId={Guid.NewGuid()}")).Ids);
    }

    private static async Task<TermState> CreateNamedTermAsync(TestUser admin, string name, string type = "Tag") =>
        await ReadTermAsync(await admin.Client.PostAsJsonAsync(Terms, new { type, name, slug = $"t-{Guid.NewGuid():N}" })
            .EnsureStatusAsync(HttpStatusCode.Created));

    private static JsonNode WithTerms(string title, params string[] termIds)
    {
        var content = FullContent();
        content["title"] = title;
        content["termIds"] = JsonSerializer.SerializeToNode(termIds);
        return content;
    }

    [Theory]
    [InlineData("Tag")]
    [InlineData("Technology")]
    [InlineData("Vendor")]
    public async Task Search_finds_each_word_in_the_content_or_in_the_name_of_a_term(string type)
    {
        var team = await CreateTeamAsync();
        var first = await CreateNamedTermAsync(team.Admin, @"Conexão C#_100% \o/ açaí", type);
        var second = await CreateNamedTermAsync(team.Admin, "Mensageria");
        // Sem um termo com o nome emendado, a palavra só seria procurada no conteúdo, e nunca nos nomes juntados.
        await CreateNamedTermAsync(team.Admin, "acaimensageria", type);
        await CreateNamedTermAsync(team.Admin, "mensageriaconexao", type);
        var both = await PublishContentAsync(team, WithTerms("Cobrança por conexao", first.Id, second.Id));
        var onlyFirst = await PublishContentAsync(team, WithTerms("Cobrança", first.Id));
        await PublishContentAsync(team, WithTerms("Cobrança"));

        async Task AssertFoundAsync(string text, params string[] expected)
        {
            var filter = $"categoryId={team.CategoryId}&q={Uri.EscapeDataString(text)}";
            var (ids, _) = await SearchAsync(filter);
            Assert.True(expected.Order().SequenceEqual(ids), $"{text}: {ids.Count}");
            // Página do tamanho exato do resultado: item repetido ou oculto apareceria em hasNext.
            Assert.False((await SearchAsync($"{filter}&pageSize={Math.Max(1, expected.Length)}")).HasNext, text);
        }

        foreach (var text in new[] { "CONEXAO", "conexão", "cobranca acai", "nex obran", "c#_1", "100%", @"\o/", "açai conexao cobrança" })
        {
            await AssertFoundAsync(text, both, onlyFirst);
        }

        await AssertFoundAsync("mensageria", both);
        await AssertFoundAsync("mensageria acai cobranca", both);
        // Nem palavra ausente, nem curinga, nem nomes de termos emendados.
        foreach (var text in new[] { "mensageria ausente", "acai_", "c#%100", "acaimensageria", "mensageriaconexao" })
        {
            await AssertFoundAsync(text);
        }

        Assert.True((await SearchAsync($"categoryId={team.CategoryId}&q=acai&pageSize=1")).HasNext);
        Assert.Equal([both], (await SearchAsync($"categoryId={team.CategoryId}&q=acai&termId={second.Id}")).Ids);
    }

    [Fact]
    public async Task Search_follows_the_current_name_of_the_term_even_when_archived()
    {
        var team = await CreateTeamAsync();
        var (old, current, refused) = ($"w{Guid.NewGuid():N}", $"w{Guid.NewGuid():N}", $"w{Guid.NewGuid():N}");
        var term = await CreateNamedTermAsync(team.Admin, old);
        var other = await CreateNamedTermAsync(team.Admin, "Outro");
        var resourceId = await PublishContentAsync(team, WithTerms("Caso", term.Id));
        Assert.Equal([resourceId], (await SearchAsync($"q={old}")).Ids);

        var renamed = await RenameTermAsync(team.Admin, term, $" {current.ToUpperInvariant()} ");
        await EditTermAsync(team.Admin.Client, term, term.ETag, refused).EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        await EditTermAsync(team.Admin.Client, renamed, renamed.ETag, refused, other.Slug).EnsureStatusAsync(HttpStatusCode.Conflict);

        Assert.Equal([resourceId], (await SearchAsync($"q={current}")).Ids);
        Assert.Empty((await SearchAsync($"q={old}")).Ids);
        Assert.Empty((await SearchAsync($"q={refused}")).Ids);

        await RenameTermAsync(team.Admin, renamed, renamed.Name, isActive: false);
        Assert.Equal([resourceId], (await SearchAsync($"q={current}")).Ids);
    }

    [Theory]
    [InlineData("action")]
    [InlineData("objective")]
    [InlineData("term")]
    public async Task Search_sees_only_the_current_published_version(string place)
    {
        var team = await CreateTeamAsync();
        var platform = await (await factory.CreateUserAsync((Roles.PlatformAdmin, null))).EnableMfaAsync();
        var old = $"w{Guid.NewGuid():N}";
        var current = $"w{Guid.NewGuid():N}";
        // Sempre visível, em outra categoria: um item oculto apareceria ao lado dele ou em hasNext.
        var terms = new Dictionary<string, string>();
        foreach (var word in place == "term" ? [old, current] : Array.Empty<string>())
        {
            terms[word] = (await CreateNamedTermAsync(team.Admin, word)).Id;
        }

        JsonNode With(params string[] words)
        {
            if (place == "term")
            {
                return WithTerms("Caso", [.. words.Select(word => terms[word])]);
            }

            var content = FullContent();
            var owner = place == "action" ? content["details"]!["steps"]![0]! : content["details"]!;
            owner[place] = string.Join(' ', words);
            return content;
        }

        var visible = await PublishContentAsync(await CreateTeamAsync(), With(old, current));

        async Task AssertHiddenAsync(string word)
        {
            var (ids, hasNext) = await SearchAsync($"q={word}&pageSize=1");
            Assert.Equal([visible], ids);
            Assert.False(hasNext);
        }

        async Task AssertShownAsync(string word, string resourceId)
        {
            Assert.Contains(resourceId, (await SearchAsync($"q={word}")).Ids);
            Assert.True((await SearchAsync($"q={word}&pageSize=1")).HasNext);
        }

        var first = await ReadDraftAsync(await CreateAsync(team, With(old)).EnsureStatusAsync(HttpStatusCode.Created));
        await AssertHiddenAsync(old);
        var submission = await SubmitAsync(team, first);
        await AssertHiddenAsync(old);
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(old, first.ResourceId);

        var url = $"/api/v1/resources/{first.ResourceId}";
        var second = await ReadDraftAsync(await team.Author.Client.PostAsJsonAsync($"{url}/versions", With(current))
            .EnsureStatusAsync(HttpStatusCode.Created));
        await AssertHiddenAsync(current);
        submission = await SubmitAsync(team, second);
        await AssertHiddenAsync(current);
        await AssertShownAsync(old, first.ResourceId);
        await DecideAsync(team.Reviewer, submission, "approve").EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(current, first.ResourceId);
        await AssertHiddenAsync(old);

        var incident = new { justification = "Incidente.", incidentReference = "INC-1" };
        await platform.Client.PutAsJsonAsync($"{url}/emergency-block", incident).EnsureStatusAsync(HttpStatusCode.OK);
        await AssertHiddenAsync(current);
        await platform.Client.DeleteAsync($"{url}/emergency-block?incidentReference=INC-1").EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(current, first.ResourceId);

        var reason = new { justification = "Teste." };
        await team.Admin.Client.PostAsJsonAsync($"{url}/archive", reason).EnsureStatusAsync(HttpStatusCode.OK);
        await AssertHiddenAsync(current);
        await team.Admin.Client.PostAsJsonAsync($"{url}/restore", reason).EnsureStatusAsync(HttpStatusCode.OK);
        await AssertShownAsync(current, first.ResourceId);

        var slug = $"h-{Guid.NewGuid():N}";
        await SendAsync(
                team.Admin.Client, HttpMethod.Put, $"{Categories}/{team.CategoryId}",
                new { name = slug, slug, parentCategoryId = (string?)null, isPublishable = false }, team.CategoryETag)
            .EnsureStatusAsync(HttpStatusCode.OK);
        await AssertHiddenAsync(current);
    }

    [Fact]
    public async Task Search_follows_the_last_accepted_edit_of_the_draft()
    {
        var team = await CreateTeamAsync();
        var draft = await ReadDraftAsync(await CreateAsync(team, WithAction("inicial")).EnsureStatusAsync(HttpStatusCode.Created));
        HttpResponseMessage? first = null;
        await using var paused = PausedAt(Permissions.ResourceEditOwn, async () =>
            first = await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, WithAction("primeira"), draft.ETag)
                .EnsureStatusAsync(HttpStatusCode.OK));
        await SendAsync(ClientOf(paused, team.Author), HttpMethod.Put, draft.Url, WithAction("segunda"), draft.ETag)
            .EnsureStatusAsync(HttpStatusCode.PreconditionFailed);
        var saved = await ReadDraftAsync(first!);
        // O texto é gravado antes dos termos: recusar o termo precisa desfazê-lo.
        var invalid = WithAction("terceira");
        invalid["termIds"] = new JsonArray(Guid.NewGuid().ToString());
        await SendAsync(team.Author.Client, HttpMethod.Put, draft.Url, invalid, saved.ETag).EnsureStatusAsync(HttpStatusCode.BadRequest);

        await DecideAsync(team.Reviewer, await SubmitAsync(team, saved), "approve").EnsureStatusAsync(HttpStatusCode.OK);

        Assert.Equal([draft.ResourceId], (await SearchAsync($"q=primeira&categoryId={team.CategoryId}")).Ids);
        foreach (var word in new[] { "inicial", "segunda", "terceira" })
        {
            Assert.Empty((await SearchAsync($"q={word}&categoryId={team.CategoryId}")).Ids);
        }
    }

    [Fact]
    public async Task Null_character_is_refused_outside_the_content()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team);
        var url = $"/api/v1/resources/{draft.ResourceId}";
        var anonymous = factory.CreateClient();

        await anonymous.GetAsync("/api/v1/resources?q=a%00b").EnsureStatusAsync(HttpStatusCode.BadRequest);
        await team.Admin.Client.PostAsJsonAsync($"{url}/archive", new { justification = "a\0b" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
        await team.Admin.Client.PostAsJsonAsync(Categories, new { name = "a\0b", slug = "ab", parentCategoryId = (string?)null, isPublishable = true })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
        await team.Admin.Client.DeleteAsync($"{url}/emergency-block?incidentReference=a%00b")
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
        await anonymous.PostAsJsonAsync("/api/v1/identity/sessions", new { email = "a\0b@example.test", password = "x" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
        await anonymous.PostAsJsonAsync("/api/v1/identity/registrations", new { email = "a\0b@example.test" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Noncharacter_that_breaks_the_normalization_is_refused()
    {
        var team = await CreateTeamAsync();
        var content = FullContent();
        content["title"] = "a\uFFFEb";

        var problem = await (await CreateAsync(team, content).EnsureStatusAsync(HttpStatusCode.BadRequest)).ReadJsonAsync();

        Assert.Equal("validation_error", problem.GetProperty("code").GetString());
        Assert.Equal(["initialVersion.title"], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        var anonymous = factory.CreateClient();
        await anonymous.GetAsync("/api/v1/resources?q=a%EF%BF%BEb").EnsureStatusAsync(HttpStatusCode.BadRequest);
        await anonymous.PostAsJsonAsync("/api/v1/identity/sessions", new { email = "a\uFFFEb@example.test", password = "x" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
    }
}
