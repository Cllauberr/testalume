using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Catalog;
using Testalume.Modules.Catalog.Domain;
using Testalume.Modules.TestCases.Domain;

namespace Testalume.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class MigrationTests
{
    [Fact]
    public async Task Last_used_totp_is_preserved_as_a_time_step()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("TestCaseLibrary");
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "AspNetUsers" ("Id", "CreatedAt", "Email", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled",
                "LockoutEnabled", "AccessFailedCount", "LastTotpHash", "LastTotpAt")
            VALUES
                (gen_random_uuid(), now(), 'used@example.test', true, false, true, true, 3, 'hash', to_timestamp(1234567890)),
                (gen_random_uuid(), now(), 'unused@example.test', true, false, false, true, 0, NULL, NULL);
            """);

        await migrator.MigrateAsync();

        var users = await context.Users.AsNoTracking().ToDictionaryAsync(u => u.Email!);
        Assert.Equal(1234567890 / 30 + 2, users["used@example.test"].LastTotpStep);
        Assert.Equal(3, users["used@example.test"].AccessFailedCount);
        Assert.True(users["used@example.test"].TwoFactorEnabled);
        Assert.Null(users["unused@example.test"].LastTotpStep);
    }

    [Fact]
    public async Task Existing_categories_are_kept_and_receive_their_own_revision()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        const string before = "VersionDetailsPerModule";
        const string rows = """
            SELECT (to_jsonb(c) - 'Revision')::text AS "Value" FROM "TaxonomyCategories" c ORDER BY "Slug"
            """;
        await migrator.MigrateAsync(before);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "TaxonomyCategories" ("Id", "ModuleKey", "Name", "Slug", "ParentCategoryId", "IsPublishable")
            VALUES
                ('00000000-0000-0000-0000-0000000000c1', 'test-case-library', 'Raiz', 'a', NULL, true),
                ('00000000-0000-0000-0000-0000000000c2', 'test-case-library', 'Filha', 'b', '00000000-0000-0000-0000-0000000000c1', false);
            """);
        var expected = await context.Database.SqlQueryRaw<string>(rows).ToListAsync();

        await migrator.MigrateAsync();

        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        var revisions = await context.Categories.AsNoTracking().Select(c => c.Revision).ToListAsync();
        Assert.DoesNotContain(Guid.Empty, revisions);
        Assert.Equal(2, revisions.Distinct().Count());
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal([null], await context.Database.SqlQueryRaw<string?>("""
            SELECT column_default AS "Value" FROM information_schema.columns
            WHERE table_name = 'TaxonomyCategories' AND column_name = 'Revision'
            """).ToListAsync());

        await migrator.MigrateAsync(before);
        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
    }

    [Fact]
    public async Task Existing_versions_and_terms_are_kept_and_start_unlinked()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        const string before = "TaxonomyTerms";
        const string rows = """
            SELECT to_jsonb(v)::text AS "Value" FROM "ResourceVersions" v
            UNION ALL SELECT (to_jsonb(d) - ARRAY['Objective', 'TestType', 'Risk'])::text FROM "TestCaseDetails" d
            UNION ALL SELECT (to_jsonb(t) - 'SearchName')::text FROM "TaxonomyTerms" t
            """;
        const string link = """
            INSERT INTO "VersionTerms" ("ResourceId", "VersionNumber", "TermId")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 1, '00000000-0000-0000-0000-0000000000e1')
            """;
        await migrator.MigrateAsync(before);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "TaxonomyTerms" ("Id", "Type", "Name", "Slug", "IsActive", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000e1', 'Tag', 'Antigo', 'antigo', false, gen_random_uuid());
            INSERT INTO "TaxonomyCategories" ("Id", "ModuleKey", "Name", "Slug", "IsPublishable", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000c1', 'test-case-library', 'c', 'c', true, gen_random_uuid());
            INSERT INTO "Resources" ("Id", "ModuleKey", "CategoryId", "Availability", "PublishedVersionNumber", "CreatedAt", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 'test-case-library', '00000000-0000-0000-0000-0000000000c1',
                'Active', 1, now(), gen_random_uuid());
            INSERT INTO "ResourceVersions" ("ResourceId", "Number", "Status", "Title", "Slug", "Language", "Origin", "AiAssisted",
                "CreatedAt", "UpdatedAt", "PublishedAt", "Revision", "Sources")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 1, 'Published', 'Título', 'titulo', 'pt-BR', 'Original', false,
                now(), now(), now(), gen_random_uuid(), '[]');
            INSERT INTO "TestCaseDetails" ("ResourceId", "VersionNumber", "Priority", "Preconditions", "Steps")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 1, 'P1', ARRAY['um'], '[]');
            """);
        var expected = await context.Database.SqlQueryRaw<string>(rows).ToListAsync();
        Assert.Equal(3, expected.Count);

        await migrator.MigrateAsync();

        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        var version = await context.ResourceVersions.AsNoTracking().Include(v => v.Terms).SingleAsync();
        Assert.Empty(version.Terms);
        await context.Database.ExecuteSqlRawAsync(link);
        var repeated = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(link));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, repeated.SqlState);
        Assert.False(context.Database.HasPendingModelChanges());

        await migrator.MigrateAsync(before);
        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
    }

    [Fact]
    public async Task Existing_versions_receive_the_same_search_text_the_api_writes()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var author = await factory.CreateUserAsync((Roles.Contributor, "test-case-library"));
        var reviewer = await factory.CreateUserAsync((Roles.Reviewer, "test-case-library"));
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        const string before = "VersionTerms";
        const string rows = """
            SELECT to_jsonb(v)::text AS "Value" FROM "ResourceVersions" v
            UNION ALL SELECT (to_jsonb(d) - ARRAY['Objective', 'TestType', 'Risk'])::text FROM "TestCaseDetails" d
            """;
        // Todos os caracteres do plano básico que a API aceita. O espaço os separa porque a ordem entre
        // acentos seguidos, fora dos que a busca ignora, varia com a versão do Unicode do banco e do sistema.
        var characters = string.Join(' ', Enumerable.Range(1, 0xFFFF).Select(code => (char)code)
            .Where(c => !char.IsSurrogate(c) && c != '\uFFFE'));
        await migrator.MigrateAsync(before);
        await context.Database.ExecuteSqlAsync($$"""
            INSERT INTO "TaxonomyCategories" ("Id", "ModuleKey", "Name", "Slug", "IsPublishable", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000c1', 'test-case-library', 'c', 'c', true, gen_random_uuid());
            INSERT INTO "Resources" ("Id", "ModuleKey", "CategoryId", "Availability", "PublishedVersionNumber", "CreatedAt", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 'test-case-library', '00000000-0000-0000-0000-0000000000c1',
                'Active', 1, now(), gen_random_uuid());
            INSERT INTO "ResourceVersions" ("ResourceId", "Number", "Status", "Title", "Slug", "Summary", "Language", "Origin",
                "AiAssisted", "CreatedAt", "UpdatedAt", "PublishedAt", "Revision", "Sources")
            SELECT '00000000-0000-0000-0000-0000000000a1', number, status, title, 's', summary, 'pt-BR', 'Original', false,
                now(), now(), CASE WHEN status = 'Published' THEN now() END, gen_random_uuid(), '[]'
            FROM (VALUES (1, 'Published', 'Cobrança', NULL), (2, 'Rejected', 'Recusada', ''), (3, 'Draft', 'Rascunho', 'É só'))
                AS v (number, status, title, summary);
            INSERT INTO "TestCaseDetails" ("ResourceId", "VersionNumber", "Priority", "Preconditions", "Steps")
            VALUES
                ('00000000-0000-0000-0000-0000000000a1', 1, 'P1', ARRAY['Um', {{characters}}, '𐐀 İ ΟΔΟΣ e' || chr(769)], '[]'),
                ('00000000-0000-0000-0000-0000000000a1', 2, 'P1', ARRAY[]::text[],
                    '[{"Order": 2, "Action": "B", "ExpectedResult": "2"}, {"Order": 1, "Action": "Ação \"ç\"", "ExpectedResult": "C:\\x\n"}]'),
                ('00000000-0000-0000-0000-0000000000a1', 3, 'P1', ARRAY['Pré', 'Outra'],
                    '[{"Order": 1, "Action": "Conexão", "ExpectedResult": "ERR_1"}]');
            INSERT INTO "VersionContributors" ("ResourceId", "VersionNumber", "UserId", "IsPrimary")
            SELECT '00000000-0000-0000-0000-0000000000a1', 3, "Id", true FROM "AspNetUsers" WHERE "Email" = {{author.Email}};
            """);
        var expected = await context.Database.SqlQueryRaw<string>(rows).ToListAsync();
        Assert.Equal(6, expected.Count);

        await migrator.MigrateAsync();

        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        Assert.False(context.Database.HasPendingModelChanges());
        var mapper = scope.ServiceProvider.GetRequiredService<ContentMapper>();
        var versions = await context.ResourceVersions.AsNoTracking()
            .Include(v => v.Details).Include(v => v.Terms).Include(v => v.SearchText).ToListAsync();
        Assert.Equal(3, versions.Count);
        foreach (var version in versions)
        {
            var rewritten = new ResourceVersion { ResourceId = version.ResourceId, Number = version.Number, CreatedAt = version.CreatedAt };
            mapper.Apply(rewritten, "test-case-library", mapper.Content(version, "test-case-library"), version.UpdatedAt);
            Assert.Equal(rewritten.SearchText!.Text, version.SearchText!.Text);
        }

        // Na volta a extensão fica, porque pode ser anterior; a nova ida precisa aceitá-la.
        await migrator.MigrateAsync(before);
        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        Assert.Single(await context.Database.SqlQueryRaw<string>(
            """SELECT extname::text AS "Value" FROM pg_extension WHERE extname = 'pg_trgm'""").ToListAsync());
        await migrator.MigrateAsync();

        const string url = "/api/v1/resources/00000000-0000-0000-0000-0000000000a1/versions/3";
        const string search = "/api/v1/resources?q=conexao%20err_1";
        async Task<int> CountAsync() =>
            (await (await factory.CreateClient().GetAsync(search).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync())
                .GetProperty("items").GetArrayLength();
        Assert.Equal(0, await CountAsync());
        var submit = new HttpRequestMessage(HttpMethod.Post, $"{url}/submissions");
        submit.Headers.IfMatch.Add((await author.Client.GetAsync(url).EnsureStatusAsync(HttpStatusCode.OK)).Headers.ETag!);
        var submission = await (await author.Client.SendAsync(submit).EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        await reviewer.Client.PostAsync(
                $"/api/v1/moderation/submissions/{submission.GetProperty("submissionId").GetString()}/approve", null)
            .EnsureStatusAsync(HttpStatusCode.OK);
        Assert.Equal(1, await CountAsync());
    }

    [Fact]
    public async Task Existing_terms_are_kept_and_receive_the_same_search_name_the_api_writes()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        const string before = "VersionSearchTexts";
        const string rows = """
            SELECT (to_jsonb(t) - 'SearchName')::text AS "Value" FROM "TaxonomyTerms" t ORDER BY "Slug"
            """;
        // Todos os caracteres do plano básico que a API aceita, separados por espaço como no teste das versões.
        string[] names =
        [
            "Conexão C#", "𐐀 İ ΟΔΟΣ e\u0301",
            .. Enumerable.Range(1, 0xFFFF).Select(code => (char)code)
                .Where(c => !char.IsSurrogate(c) && c != '\uFFFE')
                .Chunk(50).Select(characters => string.Join(' ', characters))
        ];
        await migrator.MigrateAsync(before);
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO "TaxonomyTerms" ("Id", "Type", "Name", "Slug", "IsActive", "Revision")
            SELECT gen_random_uuid(), 'Tag', name, 't-' || n, n % 2 = 0, gen_random_uuid()
            FROM unnest({names}) WITH ORDINALITY AS t (name, n)
            """);
        var expected = await context.Database.SqlQueryRaw<string>(rows).ToListAsync();

        await migrator.MigrateAsync();

        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        var terms = await context.TaxonomyTerms.AsNoTracking().ToListAsync();
        Assert.Equal(names.Length, terms.Count);
        Assert.All(terms, term => Assert.Equal(ContentMapper.NormalizeForSearch(term.Name), term.SearchName));
        Assert.False(context.Database.HasPendingModelChanges());

        await migrator.MigrateAsync(before);
        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
    }

    [Fact]
    public async Task Existing_test_cases_are_kept_without_objective_type_or_risk()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var author = await factory.CreateUserAsync((Roles.Contributor, "test-case-library"));
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        const string before = "TermSearchNames";
        const string rows = """
            SELECT to_jsonb(v)::text AS "Value" FROM "ResourceVersions" v
            UNION ALL SELECT (to_jsonb(d) - ARRAY['Objective', 'TestType', 'Risk'])::text FROM "TestCaseDetails" d
            UNION ALL SELECT to_jsonb(t)::text FROM "VersionSearchTexts" t
            """;
        await migrator.MigrateAsync(before);
        // O texto de busca é o que a API gravava antes dos três campos.
        await context.Database.ExecuteSqlAsync($$"""
            INSERT INTO "TaxonomyCategories" ("Id", "ModuleKey", "Name", "Slug", "IsPublishable", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000c1', 'test-case-library', 'c', 'c', true, gen_random_uuid());
            INSERT INTO "Resources" ("Id", "ModuleKey", "CategoryId", "Availability", "PublishedVersionNumber", "CreatedAt", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 'test-case-library', '00000000-0000-0000-0000-0000000000c1',
                'Active', 1, now(), gen_random_uuid());
            INSERT INTO "ResourceVersions" ("ResourceId", "Number", "Status", "Title", "Slug", "Language", "Origin", "AiAssisted",
                "CreatedAt", "UpdatedAt", "PublishedAt", "Revision", "Sources")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 1, 'Published', 'Título', 'titulo', 'pt-BR', 'Original', false,
                now(), now(), now(), gen_random_uuid(), '[]');
            INSERT INTO "TestCaseDetails" ("ResourceId", "VersionNumber", "Priority", "Preconditions", "Steps")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 1, 'P1', ARRAY['Pré'],
                '[{"Order": 1, "Action": "Ação", "ExpectedResult": "Fim"}]');
            INSERT INTO "VersionSearchTexts" ("ResourceId", "VersionNumber", "Text")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 1, E'titulo\npre\nacao\nfim');
            INSERT INTO "VersionContributors" ("ResourceId", "VersionNumber", "UserId", "IsPrimary")
            SELECT '00000000-0000-0000-0000-0000000000a1', 1, "Id", true FROM "AspNetUsers" WHERE "Email" = {{author.Email}};
            """);
        var expected = await context.Database.SqlQueryRaw<string>(rows).ToListAsync();
        Assert.Equal(3, expected.Count);

        await migrator.MigrateAsync();

        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal(["Objective YES", "Risk YES", "TestType YES"], await context.Database.SqlQueryRaw<string>("""
            SELECT concat_ws(' ', column_name, is_nullable, column_default) AS "Value" FROM information_schema.columns
            WHERE table_name = 'TestCaseDetails' AND column_name IN ('Objective', 'TestType', 'Risk') ORDER BY column_name
            """).ToListAsync());

        await migrator.MigrateAsync(before);
        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        await migrator.MigrateAsync();

        const string versions = "/api/v1/resources/00000000-0000-0000-0000-0000000000a1/versions";
        var old = JsonNode.Parse(await author.Client.GetStringAsync($"{versions}/1"))!["content"]!;
        foreach (var field in new[] { "objective", "testType", "risk" })
        {
            Assert.True(old["details"]!.AsObject().TryGetPropertyValue(field, out var value));
            Assert.Null(value);
        }

        await author.Client.PostAsJsonAsync(versions, old).EnsureStatusAsync(HttpStatusCode.Created);
        var copy = JsonNode.Parse(await author.Client.GetStringAsync($"{versions}/2"))!["content"]!;
        Assert.True(JsonNode.DeepEquals(old, copy));
        var texts = await context.ResourceVersions.AsNoTracking().Select(v => v.SearchText!.Text).ToListAsync();
        Assert.Equal(["titulo\npre\nacao\nfim", "titulo\npre\nacao\nfim"], texts);
    }

    [Fact]
    public async Task Existing_reviewers_and_editors_receive_the_report_permission()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        const string before = "TestCaseObjectiveTypeAndRisk";
        const string rows = """
            SELECT to_jsonb(p)::text AS "Value" FROM "RolePermissions" p WHERE "Permission" <> 'report.resolve'
            UNION ALL SELECT to_jsonb(a)::text FROM "ScopedRoleAssignments" a
            UNION ALL SELECT to_jsonb(v)::text FROM "ResourceVersions" v
            ORDER BY 1
            """;
        const string permission = """
            SELECT "Role" AS "Value" FROM "RolePermissions" WHERE "Permission" = 'report.resolve' ORDER BY "Role"
            """;
        await migrator.MigrateAsync(before);
        Assert.Empty(await context.Database.SqlQueryRaw<string>(permission).ToListAsync());
        await factory.CreateUserAsync((Roles.Contributor, "test-case-library"));
        var reviewer = await factory.CreateUserAsync((Roles.Reviewer, "test-case-library"));
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "TaxonomyCategories" ("Id", "ModuleKey", "Name", "Slug", "IsPublishable", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000c1', 'test-case-library', 'c', 'c', true, gen_random_uuid());
            INSERT INTO "Resources" ("Id", "ModuleKey", "CategoryId", "Availability", "PublishedVersionNumber", "CreatedAt", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 'test-case-library', '00000000-0000-0000-0000-0000000000c1',
                'Active', 1, now(), gen_random_uuid());
            INSERT INTO "ResourceVersions" ("ResourceId", "Number", "Status", "Title", "Slug", "Language", "Origin", "AiAssisted",
                "CreatedAt", "UpdatedAt", "PublishedAt", "Revision", "Sources")
            VALUES ('00000000-0000-0000-0000-0000000000a1', 1, 'Published', 'Título', 'titulo', 'pt-BR', 'Original', false,
                now(), now(), now(), gen_random_uuid(), '[]');
            """);
        var expected = await context.Database.SqlQueryRaw<string>(rows).ToListAsync();

        await migrator.MigrateAsync();

        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        Assert.Equal(
            [Roles.EditorialAdmin, Roles.Reviewer], await context.Database.SqlQueryRaw<string>(permission).ToListAsync());
        await reviewer.Client.PostAsJsonAsync(
                "/api/v1/resources/00000000-0000-0000-0000-0000000000a1/reports", new { reason = "Other", comment = "x" })
            .EnsureStatusAsync(HttpStatusCode.Created);
        var queue = await (await reviewer.Client.GetAsync("/api/v1/moderation/reports")
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Equal(1, queue.GetProperty("items").GetArrayLength());

        await migrator.MigrateAsync(before);
        Assert.Equal(expected, await context.Database.SqlQueryRaw<string>(rows).ToListAsync());
        Assert.Empty(await context.Database.SqlQueryRaw<string>(permission).ToListAsync());
        await migrator.MigrateAsync();
    }

    [Fact]
    public async Task Search_over_thousands_of_versions_uses_the_index()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "TaxonomyCategories" ("Id", "ModuleKey", "Name", "Slug", "IsPublishable", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000c1', 'test-case-library', 'c', 'c', true, gen_random_uuid());
            INSERT INTO "Resources" ("Id", "ModuleKey", "CategoryId", "Availability", "PublishedVersionNumber", "CreatedAt", "Revision")
            SELECT gen_random_uuid(), 'test-case-library', '00000000-0000-0000-0000-0000000000c1', 'Active', 1, now(), gen_random_uuid()
            FROM generate_series(1, 5000);
            INSERT INTO "ResourceVersions" ("ResourceId", "Number", "Status", "Title", "Slug", "Language", "Origin", "AiAssisted",
                "CreatedAt", "UpdatedAt", "PublishedAt", "Revision", "Sources")
            SELECT "Id", 1, 'Published', 't', 't', 'pt-BR', 'Original', false, now(), now(), now(), gen_random_uuid(), '[]'
            FROM "Resources";
            INSERT INTO "VersionSearchTexts" ("ResourceId", "VersionNumber", "Text")
            SELECT "Id", 1, (SELECT string_agg(md5("Id"::text || n), ' ') FROM generate_series(1, 20) n) FROM "Resources";
            UPDATE "VersionSearchTexts" SET "Text" = "Text" || ' conexao recusada'
            WHERE "ResourceId" = (SELECT "Id" FROM "Resources" LIMIT 1);
            INSERT INTO "TaxonomyTerms" ("Id", "Type", "Name", "SearchName", "Slug", "IsActive", "Revision")
            VALUES ('00000000-0000-0000-0000-0000000000e1', 'Technology', 'Navegador', 'navegador', 'navegador', true, gen_random_uuid());
            INSERT INTO "VersionTerms" ("ResourceId", "VersionNumber", "TermId")
            SELECT "Id", 1, '00000000-0000-0000-0000-0000000000e1' FROM "Resources";
            """);
        await context.Database.ExecuteSqlRawAsync("VACUUM ANALYZE");
        const string scans = """
            SELECT pg_stat_get_numscans('"IX_VersionSearchTexts_Text"'::regclass) AS "Value"
            """;
        // A segunda busca tem uma palavra que só está no nome do termo.
        foreach (var words in new[] { "recusada%20conex%C3%A3o", "recusada%20navegador" })
        {
            var initial = await context.Database.SqlQueryRaw<long>(scans).SingleAsync();

            var page = await (await factory.CreateClient().GetAsync($"/api/v1/resources?q={words}")
                .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();

            Assert.Equal(1, page.GetProperty("items").GetArrayLength());
            // O PostgreSQL publica a contagem de uso do índice pouco depois da consulta.
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (await context.Database.SqlQueryRaw<long>(scans).SingleAsync() == initial)
            {
                Assert.True(DateTime.UtcNow < deadline, $"The search for {words} did not use the index.");
                await Task.Delay(100);
            }
        }
    }

    [Fact]
    public async Task Test_case_details_survive_the_move_to_their_own_table_and_back()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var migrator = context.GetService<IMigrator>();
        const string before = "TotpLastUsedStep";
        await migrator.MigrateAsync(before);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "TaxonomyCategories" ("Id", "ModuleKey", "Name", "Slug", "IsPublishable")
            VALUES ('00000000-0000-0000-0000-0000000000c1', 'test-case-library', 'c', 'c', true);

            INSERT INTO "Resources" ("Id", "ModuleKey", "CategoryId", "Availability", "PublishedVersionNumber", "CreatedAt", "Revision")
            SELECT id::uuid, 'test-case-library', '00000000-0000-0000-0000-0000000000c1', availability, published, now(), gen_random_uuid()
            FROM (VALUES
                ('00000000-0000-0000-0000-0000000000a1', 'Active', 2),
                ('00000000-0000-0000-0000-0000000000a2', 'Archived', 1),
                ('00000000-0000-0000-0000-0000000000a3', 'Active', NULL)) AS r (id, availability, published);

            INSERT INTO "ResourceVersions" ("ResourceId", "Number", "Status", "Title", "Slug", "Summary", "Language", "Origin",
                "AiAssisted", "ChangeSummary", "Priority", "Preconditions", "CreatedAt", "UpdatedAt", "PublishedAt", "Revision",
                "Sources", "Steps")
            SELECT id::uuid, number, status, 'Título ' || number, 'titulo', NULL, 'pt-BR', 'External', true, 'mudança',
                priority, preconditions, now(), now(), CASE WHEN status = 'Published' THEN now() END, gen_random_uuid(),
                '[{{"Url": "https://example.test", "Title": "fonte", "AccessedAt": "2026-01-01T00:00:00+00:00"}}]', steps::jsonb
            FROM (VALUES
                ('00000000-0000-0000-0000-0000000000a1', 1, 'Published', 'P0', ARRAY['um', 'aspas " e vírgula, ''x''']::text[],
                    '[{{"Order": 1, "Action": "Abrir", "ExpectedResult": "Aberto"}}]'),
                ('00000000-0000-0000-0000-0000000000a1', 2, 'Published', 'P1', ARRAY[]::text[],
                    '[{{"Order": 2, "Action": "b", "ExpectedResult": "2"}}, {{"Order": 1, "Action": "Ação \"ç\"", "ExpectedResult": "1\n"}}]'),
                ('00000000-0000-0000-0000-0000000000a1', 3, 'Rejected', 'P2', ARRAY['três'], '[]'),
                ('00000000-0000-0000-0000-0000000000a1', 4, 'Draft', 'P3', ARRAY['rascunho'], NULL),
                ('00000000-0000-0000-0000-0000000000a2', 1, 'Published', 'P3', ARRAY['arquivado'],
                    '[{{"Order": 1, "Action": "x", "ExpectedResult": "y"}}]'),
                ('00000000-0000-0000-0000-0000000000a2', 2, 'ChangesRequested', 'P0', ARRAY['a', 'b', 'c'],
                    '[{{"Order": 1, "Action": "z", "ExpectedResult": "w"}}]'),
                ('00000000-0000-0000-0000-0000000000a3', 1, 'InReview', 'P2', ARRAY['em revisão'],
                    '[{{"Order": 1, "Action": "r", "ExpectedResult": "s"}}]')
            ) AS v (id, number, status, priority, preconditions, steps);
            """);

        const string versions = """
            SELECT to_jsonb(v)::text AS "Value" FROM "ResourceVersions" v ORDER BY "ResourceId", "Number"
            """;
        // Única diferença esperada: passos ausentes viram lista vazia.
        const string expectedVersions = """
            SELECT (to_jsonb(v) || jsonb_build_object('Steps', COALESCE(v."Steps", '[]')))::text AS "Value"
            FROM "ResourceVersions" v ORDER BY "ResourceId", "Number"
            """;
        const string joinedVersions = """
            SELECT (to_jsonb(v) || COALESCE(to_jsonb(d) - ARRAY['VersionNumber', 'Objective', 'TestType', 'Risk'], '{}'))::text AS "Value"
            FROM "ResourceVersions" v
            LEFT JOIN "TestCaseDetails" d ON d."ResourceId" = v."ResourceId" AND d."VersionNumber" = v."Number"
            ORDER BY v."ResourceId", v."Number"
            """;
        const string columns = """
            SELECT concat_ws(' ', column_name, data_type, is_nullable, column_default) AS "Value"
            FROM information_schema.columns WHERE table_name = 'ResourceVersions' ORDER BY column_name
            """;
        // Comando direto: o EF interpretaria as chaves do JSON como parâmetros.
        async Task<List<string>> ReadAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(factory.ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync())
            {
                rows.Add(reader.GetString(0));
            }

            return rows;
        }

        var expected = await ReadAsync(expectedVersions);
        var originalColumns = await ReadAsync(columns);
        Assert.Equal(7, expected.Count);

        await migrator.MigrateAsync();

        Assert.Equal(expected, await ReadAsync(joinedVersions));
        Assert.Equal(originalColumns.Count - 3, (await ReadAsync(columns)).Count);
        var second = await context.ResourceVersions.AsNoTracking().Include(v => v.Details)
            .SingleAsync(v => v.ResourceId == Guid.Parse("00000000-0000-0000-0000-0000000000a1") && v.Number == 2);
        var details = Assert.IsType<TestCaseDetails>(second.Details);
        Assert.Equal(TestCasePriority.P1, details.Priority);
        Assert.Empty(details.Preconditions);
        Assert.Equal(
            [(2, "b", "2"), (1, "Ação \"ç\"", "1\n")],
            details.Steps.Select(s => (s.Order, s.Action, s.ExpectedResult)));

        await migrator.MigrateAsync(before);

        Assert.Equal(expected, await ReadAsync(versions));
        Assert.Equal(originalColumns, await ReadAsync(columns));

        // O modelo antigo não representa versão de outro módulo: a volta é recusada sem alterar nada.
        await migrator.MigrateAsync();
        await context.Database.ExecuteSqlRawAsync("""DELETE FROM "TestCaseDetails" WHERE "VersionNumber" = 4""");
        var remaining = await ReadAsync(joinedVersions);
        await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(before));
        Assert.Equal(remaining, await ReadAsync(joinedVersions));
    }
}
