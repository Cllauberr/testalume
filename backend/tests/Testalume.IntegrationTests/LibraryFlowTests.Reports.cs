using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.IntegrationTests;

public sealed partial class LibraryFlowTests
{
    private const string Reports = "/api/v1/moderation/reports";

    private static Task<HttpResponseMessage> ReportAsync(
        HttpClient client, string resourceId, string comment = "O passo 1 não existe mais.") =>
        client.PostAsJsonAsync($"/api/v1/resources/{resourceId}/reports", new { reason = "Outdated", comment });

    private static async Task<string> OpenReportAsync(TestUser user, string resourceId) =>
        (await (await ReportAsync(user.Client, resourceId).EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync())
        .GetProperty("reportId").GetString()!;

    private static Task<HttpResponseMessage> ResolveAsync(HttpClient client, string reportId, string resolution = "Resolved") =>
        client.PostAsJsonAsync($"{Reports}/{reportId}/resolution", new { resolution });

    private static async Task<List<JsonElement>> ListReportsAsync(TestUser user, string resourceId)
    {
        var page = await (await user.Client.GetAsync($"{Reports}?pageSize=100").EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.False(page.GetProperty("hasNext").GetBoolean());
        return page.GetProperty("items").EnumerateArray()
            .Where(r => r.GetProperty("resourceId").GetString() == resourceId).ToList();
    }

    private async Task<T> QueryAsync<T>(Func<TestalumeDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<TestalumeDbContext>());
    }

    private Task<Guid> UserIdAsync(TestUser user) =>
        QueryAsync(context => context.Users.Where(u => u.Email == user.Email).Select(u => u.Id).SingleAsync());

    // Avisos já encerrados, com a idade indicada.
    private async Task SeedClosedReportsAsync(TestUser reporter, string resourceId, params TimeSpan[] ages)
    {
        var userId = await UserIdAsync(reporter);
        await QueryAsync(context =>
        {
            context.ResourceReports.AddRange(ages.Select(age => new ResourceReport
            {
                ResourceId = Guid.Parse(resourceId),
                VersionNumber = 1,
                ReporterUserId = userId,
                Reason = ReportReason.Other,
                Comment = "x",
                Status = ReportStatus.Dismissed,
                CreatedAt = DateTimeOffset.UtcNow - age
            }));
            return context.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task Report_goes_to_the_queue_and_leaves_it_without_touching_the_content()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team, "Caso avisado");
        var reporter = await factory.CreateUserAsync();
        var id = Guid.Parse(draft.ResourceId);
        async Task<string> ContentStateAsync()
        {
            var version = await team.Author.Client.GetAsync(draft.Url).EnsureStatusAsync(HttpStatusCode.OK);
            var rows = await QueryAsync(context => context.Database.SqlQuery<string>($"""
                SELECT (SELECT to_jsonb(r)::text FROM "Resources" r WHERE "Id" = {id})
                    || (SELECT jsonb_agg(v)::text FROM "ResourceVersions" v WHERE "ResourceId" = {id}) AS "Value"
                """).SingleAsync());
            return string.Join('\n', rows, version.Headers.ETag!.Tag, await version.Content.ReadAsStringAsync(),
                await team.Author.Client.GetStringAsync("/api/v1/me/contributions"),
                await factory.CreateClient().GetStringAsync($"/api/v1/resources/{draft.ResourceId}"));
        }

        var before = await ContentStateAsync();
        const string comment = "<b>O passo 1</b> não existe mais.";
        var created = await ReportAsync(reporter.Client, draft.ResourceId, comment).EnsureStatusAsync(HttpStatusCode.Created);
        var report = await created.ReadJsonAsync();
        var reportId = report.GetProperty("reportId").GetString()!;
        var queued = Assert.Single(await ListReportsAsync(team.Reviewer, draft.ResourceId));

        Assert.Equal(reportId, queued.GetProperty("reportId").GetString());
        Assert.Equal("Caso avisado", queued.GetProperty("title").GetString());
        Assert.Equal("Outdated", queued.GetProperty("reason").GetString());
        Assert.Equal(comment, queued.GetProperty("comment").GetString());
        Assert.Equal(before, await ContentStateAsync());

        var closed = await (await team.Reviewer.Client.PostAsJsonAsync(
                $"{Reports}/{reportId}/resolution", new { resolution = "Dismissed", note = "Está correto." })
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();

        Assert.Equal("Dismissed", closed.GetProperty("status").GetString());
        Assert.Empty(await ListReportsAsync(team.Reviewer, draft.ResourceId));
        Assert.Equal(before, await ContentStateAsync());
        var stored = await QueryAsync(context => context.ResourceReports.SingleAsync(r => r.Id == Guid.Parse(reportId)));
        Assert.Equal("Está correto.", stored.Note);
        Assert.Equal(await UserIdAsync(team.Reviewer), stored.ResolvedByUserId);
        Assert.NotNull(stored.ResolvedAt);

        // Lista exata de campos: um novo que revele quem avisou falha aqui.
        var reporterId = await UserIdAsync(reporter);
        string[] fields = ["reportId", "resourceId", "versionNumber", "reason", "comment", "status", "createdAt"];
        Assert.Equal(fields, report.EnumerateObject().Select(p => p.Name));
        Assert.Equal(fields, closed.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            ["reportId", "resourceId", "title", "versionNumber", "publishedVersionNumber", "reason", "comment", "createdAt"],
            queued.EnumerateObject().Select(p => p.Name));
        Assert.All(new[] { report, queued, closed }, body => Assert.DoesNotContain(reporterId.ToString(), body.GetRawText()));
        Assert.False(await QueryAsync(context => context.AdministrativeAuditEvents.AnyAsync(e => e.TargetUserId == reporterId)));
    }

    [Fact]
    public async Task Report_on_a_resource_that_is_not_public_looks_nonexistent()
    {
        var team = await CreateTeamAsync();
        var hiddenCategory = await CreateTeamAsync();
        var platform = await (await factory.CreateUserAsync((Roles.PlatformAdmin, null))).EnableMfaAsync();
        var member = await factory.CreateUserAsync();
        var unpublished = await CreateDraftAsync(team);
        var (archived, _) = await PublishAsync(team);
        var (blocked, _) = await PublishAsync(team);
        var (hidden, _) = await PublishAsync(hiddenCategory);
        await team.Admin.Client.PostAsJsonAsync($"/api/v1/resources/{archived.ResourceId}/archive", new { justification = "x" })
            .EnsureStatusAsync(HttpStatusCode.OK);
        await platform.Client.PutAsJsonAsync(
                $"/api/v1/resources/{blocked.ResourceId}/emergency-block", new { justification = "x", incidentReference = "INC-1" })
            .EnsureStatusAsync(HttpStatusCode.OK);
        await SendAsync(
                hiddenCategory.Admin.Client, HttpMethod.Put, $"{Categories}/{hiddenCategory.CategoryId}",
                new { name = "x", slug = $"x-{Guid.NewGuid():N}", parentCategoryId = (string?)null, isPublishable = false },
                hiddenCategory.CategoryETag)
            .EnsureStatusAsync(HttpStatusCode.OK);

        // O corpo também é o mesmo, fora o que descreve a própria chamada.
        async Task<List<string>> RefusalAsync(TestUser user, string resourceId) =>
            (await (await ReportAsync(user.Client, resourceId).EnsureStatusAsync(HttpStatusCode.NotFound)).ReadJsonAsync())
            .EnumerateObject().Where(p => p.Name is not ("instance" or "traceId")).Select(p => p.ToString()).ToList();
        var expected = await RefusalAsync(member, Guid.NewGuid().ToString());
        foreach (var draft in new[] { unpublished, archived, blocked, hidden })
        {
            Assert.Equal(expected, await RefusalAsync(member, draft.ResourceId));
            Assert.Equal(expected, await RefusalAsync(team.Author, draft.ResourceId));
        }

        await ReportAsync(factory.CreateClient(), unpublished.ResourceId).EnsureStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Report_refuses_invalid_input()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team);
        var member = await factory.CreateUserAsync();
        var url = $"/api/v1/resources/{draft.ResourceId}/reports";
        object[] invalid =
        [
            new { comment = "x" }, new { reason = "Other" },
            new { reason = "Spam", comment = "x" }, new { reason = "other", comment = "x" },
            new { reason = "Other,Incorrect", comment = "x" }, new { reason = 3, comment = "x" },
            new { reason = "Other", comment = (string?)null }, new { reason = "Other", comment = "" },
            new { reason = "Other", comment = " \n" }, new { reason = "Other", comment = new string('a', 1001) },
            new { reason = "Other", comment = "a\0b" }, new { reason = "Other", comment = "a\uFFFEb" },
            new { reason = "Other", comment = "x", versionNumber = 1 }
        ];
        foreach (var body in invalid)
        {
            await member.Client.PostAsJsonAsync(url, body).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        var report = await (await ReportAsync(member.Client, draft.ResourceId, new string('a', 1000))
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();

        var resolution = $"{Reports}/{report.GetProperty("reportId").GetString()}/resolution";
        object[] invalidResolutions =
        [
            new { note = "x" }, new { resolution = "Open" }, new { resolution = "resolved" },
            new { resolution = "Resolved", note = new string('a', 2001) }, new { resolution = "Resolved", note = "a\0b" }
        ];
        foreach (var body in invalidResolutions)
        {
            await team.Reviewer.Client.PostAsJsonAsync(resolution, body).EnsureStatusAsync(HttpStatusCode.BadRequest);
        }

        await team.Reviewer.Client.PostAsJsonAsync(resolution, new { resolution = "Resolved", note = new string('a', 2000) })
            .EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Report_is_open_only_once_per_account_and_resource()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team);
        var member = await factory.CreateUserAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ReportAsync(member.Client, draft.ResourceId)));

        var created = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        await OpenReportAsync(await factory.CreateUserAsync(), draft.ResourceId);

        // O índice recusa mesmo sem a conferência do serviço.
        await Assert.ThrowsAsync<DbUpdateException>(() => QueryAsync(async context =>
        {
            var open = await context.ResourceReports.AsNoTracking()
                .FirstAsync(r => r.ResourceId == Guid.Parse(draft.ResourceId) && r.Status == ReportStatus.Open);
            context.ResourceReports.Add(new ResourceReport
            {
                ResourceId = open.ResourceId,
                VersionNumber = open.VersionNumber,
                ReporterUserId = open.ReporterUserId,
                Reason = ReportReason.Other,
                Comment = "x",
                CreatedAt = open.CreatedAt
            });
            return await context.SaveChangesAsync();
        }));

        await ResolveAsync(team.Reviewer.Client, (await created.ReadJsonAsync()).GetProperty("reportId").GetString()!)
            .EnsureStatusAsync(HttpStatusCode.OK);
        await OpenReportAsync(member, draft.ResourceId);
    }

    [Fact]
    public async Task Report_limit_counts_closed_ones_and_says_when_to_come_back()
    {
        var team = await CreateTeamAsync();
        var (first, _) = await PublishAsync(team);
        var (second, _) = await PublishAsync(team);
        var member = await factory.CreateUserAsync();
        // O de 25 horas já não conta; o de 23 é o primeiro a liberar vaga.
        await SeedClosedReportsAsync(member, first.ResourceId,
            [TimeSpan.FromHours(25), TimeSpan.FromHours(23), .. Enumerable.Repeat(TimeSpan.FromHours(1), 8)]);
        await OpenReportAsync(member, first.ResourceId);

        var refused = await ReportAsync(member.Client, second.ResourceId).EnsureStatusAsync(HttpStatusCode.TooManyRequests);

        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
        Assert.Equal("rate_limited", (await refused.ReadJsonAsync()).GetProperty("code").GetString());
        await OpenReportAsync(await factory.CreateUserAsync(), second.ResourceId);

        // Passada a espera informada, o aviso é aceito.
        var userId = await UserIdAsync(member);
        var wait = refused.Headers.RetryAfter.Delta.Value;
        await QueryAsync(context => context.Database.ExecuteSqlAsync(
            $"""UPDATE "ResourceReports" SET "CreatedAt" = "CreatedAt" - {wait} WHERE "ReporterUserId" = {userId}"""));
        await OpenReportAsync(member, second.ResourceId);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Report_limit_holds_for_simultaneous_requests()
    {
        var team = await CreateTeamAsync();
        var (first, _) = await PublishAsync(team);
        var (second, _) = await PublishAsync(team);
        var member = await factory.CreateUserAsync();
        await SeedClosedReportsAsync(member, first.ResourceId, [.. Enumerable.Repeat(TimeSpan.FromHours(1), 9)]);

        // O segundo aviso começa quando o primeiro já contou e ainda não gravou.
        Task<HttpResponseMessage>? other = null;
        await using var paused = StartedBeforeSave(() => other = ReportAsync(member.Client, second.ResourceId));
        await ReportAsync(ClientOf(paused, member), first.ResourceId).EnsureStatusAsync(HttpStatusCode.Created);

        var refused = await other!.EnsureStatusAsync(HttpStatusCode.TooManyRequests);
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromHours(22), TimeSpan.FromHours(23));
    }

    [Fact]
    public async Task Reports_are_seen_and_closed_only_with_the_permission_in_the_module()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team);
        var report = await OpenReportAsync(await factory.CreateUserAsync(), draft.ResourceId);
        var member = await factory.CreateUserAsync();
        var withoutMfa = await factory.CreateUserAsync((Roles.EditorialAdmin, Module), (Roles.Reviewer, Module));
        var elsewhere = await factory.CreateUserAsync();
        await SeedAssignmentAsync(elsewhere.Email, id => new ScopedRoleAssignment
        {
            UserId = id,
            Role = Roles.Reviewer,
            ModuleKey = "another-module",
            GrantedAt = DateTimeOffset.UtcNow,
            Justification = "integration test"
        });

        await factory.CreateClient().GetAsync(Reports).EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await ResolveAsync(factory.CreateClient(), report).EnsureStatusAsync(HttpStatusCode.Unauthorized);
        foreach (var user in new[] { member, team.Author, withoutMfa })
        {
            await user.Client.GetAsync(Reports).EnsureStatusAsync(HttpStatusCode.Forbidden);
            await ResolveAsync(user.Client, report).EnsureStatusAsync(HttpStatusCode.NotFound);
        }

        Assert.Empty(await ListReportsAsync(elsewhere, draft.ResourceId));
        await ResolveAsync(elsewhere.Client, report).EnsureStatusAsync(HttpStatusCode.NotFound);
        await ResolveAsync(team.Reviewer.Client, Guid.NewGuid().ToString()).EnsureStatusAsync(HttpStatusCode.NotFound);

        // Papel administrativo com segundo fator, sem concessão individual.
        Assert.Single(await ListReportsAsync(team.Admin, draft.ResourceId));
        await ResolveAsync(team.Admin.Client, report).EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reports_are_not_closed_by_who_sent_them_or_by_an_author_of_any_version()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team);
        var firstVersionAuthor = await factory.CreateUserAsync((Roles.Reviewer, Module));
        await SeedAssignmentAsync(firstVersionAuthor.Email, id => new VersionContributor
        {
            ResourceId = Guid.Parse(draft.ResourceId),
            VersionNumber = 1,
            UserId = id
        });
        await PublishSecondVersionAsync(draft.ResourceId);
        var reporter = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var report = await OpenReportAsync(reporter, draft.ResourceId);

        await ResolveAsync(reporter.Client, report).EnsureStatusAsync(HttpStatusCode.Forbidden);
        await ResolveAsync(firstVersionAuthor.Client, report).EnsureStatusAsync(HttpStatusCode.Forbidden);
        Assert.Single(await ListReportsAsync(team.Reviewer, draft.ResourceId));
        await ResolveAsync(team.Reviewer.Client, report).EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Report_is_closed_only_once()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team);
        var other = await factory.CreateUserAsync((Roles.Reviewer, Module));
        var report = await OpenReportAsync(await factory.CreateUserAsync(), draft.ResourceId);

        // O outro revisor encerra depois que este já leu o aviso aberto.
        await using var paused = StartedBeforeSave(
            () => ResolveAsync(other.Client, report, "Dismissed").EnsureStatusAsync(HttpStatusCode.OK));
        await ResolveAsync(ClientOf(paused, team.Reviewer), report).EnsureStatusAsync(HttpStatusCode.Conflict);
        await ResolveAsync(team.Reviewer.Client, report).EnsureStatusAsync(HttpStatusCode.Conflict);

        var stored = await QueryAsync(context => context.ResourceReports.SingleAsync(r => r.Id == Guid.Parse(report)));
        Assert.Equal(ReportStatus.Dismissed, stored.Status);
        Assert.Equal(await UserIdAsync(other), stored.ResolvedByUserId);
    }

    [Fact]
    public async Task Reports_stay_in_the_queue_from_the_oldest_after_a_new_version_and_the_archiving()
    {
        var team = await CreateTeamAsync();
        var (draft, _) = await PublishAsync(team);
        var older = await OpenReportAsync(await factory.CreateUserAsync(), draft.ResourceId);
        await PublishSecondVersionAsync(draft.ResourceId);
        var newer = await OpenReportAsync(await factory.CreateUserAsync(), draft.ResourceId);
        await team.Admin.Client.PostAsJsonAsync($"/api/v1/resources/{draft.ResourceId}/archive", new { justification = "x" })
            .EnsureStatusAsync(HttpStatusCode.OK);

        Assert.Equal(
            [(older, 1, 2), (newer, 2, 2)],
            (await ListReportsAsync(team.Reviewer, draft.ResourceId)).Select(r => (
                r.GetProperty("reportId").GetString()!,
                r.GetProperty("versionNumber").GetInt32(),
                r.GetProperty("publishedVersionNumber").GetInt32())));

        // Mais antigos que os de qualquer outro teste, para ocuparem as duas primeiras páginas.
        await QueryAsync(context => context.Database.ExecuteSqlAsync(
            $"""UPDATE "ResourceReports" SET "CreatedAt" = "CreatedAt" - interval '1 year' WHERE "ResourceId" = {Guid.Parse(draft.ResourceId)}"""));
        foreach (var (page, expected) in new[] { (1, older), (2, newer) })
        {
            var body = await (await team.Reviewer.Client.GetAsync($"{Reports}?page={page}&pageSize=1")
                .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
            Assert.Equal(expected, Assert.Single(body.GetProperty("items").EnumerateArray()).GetProperty("reportId").GetString());
        }

        await team.Reviewer.Client.GetAsync($"{Reports}?pageSize=101").EnsureStatusAsync(HttpStatusCode.BadRequest);
        await ResolveAsync(team.Reviewer.Client, older).EnsureStatusAsync(HttpStatusCode.OK);
    }
}
