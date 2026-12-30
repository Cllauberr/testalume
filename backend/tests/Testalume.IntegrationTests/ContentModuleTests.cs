using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Catalog;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.IntegrationTests;

/// <summary>Um módulo que só existe aqui passa pelo fluxo inteiro, sem mudar o núcleo.</summary>
public sealed class ContentModuleTests(ContentModuleTests.SampleFactory factory) : IClassFixture<ContentModuleTests.SampleFactory>
{
    private const string Module = "sample-module";
    private const string TestCases = "test-case-library";

    public sealed class SampleDetails : VersionDetails
    {
        public string Code { get; set; } = string.Empty;
    }

    public sealed record SampleDetailsDto : VersionDetailsDto
    {
        [Required, MaxLength(10)]
        public required string Code { get; init; }
    }

    private sealed class SampleModule() : ContentModule<SampleDetails, SampleDetailsDto>(Module, "sample")
    {
        protected override void Apply(SampleDetailsDto content, SampleDetails details) => details.Code = content.Code;

        protected override SampleDetailsDto ToDto(SampleDetails details) => new() { Code = details.Code };

        protected override IEnumerable<string> SearchableTexts(SampleDetails details) => [details.Code];
    }

    /// <summary>Faz o papel da configuração do EF e da migration, que um módulo real teria na API.</summary>
    private sealed class SampleModel(ModelCustomizerDependencies dependencies) : RelationalModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            modelBuilder.Entity<SampleDetails>().ToTable("SampleDetails");
        }
    }

    public sealed class SampleFactory : ApiFactory, IAsyncLifetime
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services
                .AddSingleton<ContentModule, SampleModule>()
                .ConfigureDbContext<TestalumeDbContext>(options => options
                    .ReplaceService<IModelCustomizer, SampleModel>()
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))));
        }

        async Task IAsyncLifetime.InitializeAsync()
        {
            await InitializeAsync();
            using var scope = Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<TestalumeDbContext>().Database.ExecuteSqlRawAsync("""
                CREATE TABLE "SampleDetails" (
                    "ResourceId" uuid, "VersionNumber" integer, "Code" text NOT NULL,
                    PRIMARY KEY ("ResourceId", "VersionNumber"),
                    FOREIGN KEY ("ResourceId", "VersionNumber") REFERENCES "ResourceVersions" ("ResourceId", "Number"));
                """);
        }
    }

    private static object Sample(string code) => new { kind = "sample", code };

    private static readonly object TestCase = new
    {
        kind = "test-case",
        objective = (string?)null,
        testType = (string?)null,
        risk = (string?)null,
        priority = "P2",
        preconditions = Array.Empty<string>(),
        steps = new[] { new { order = 1, action = "a", expectedResult = "b" } }
    };

    private static object Content(object details, params string[] termIds) => new
    {
        title = "Item",
        summary = (string?)null,
        language = "pt-BR",
        changeSummary = (string?)null,
        origin = "Original",
        aiAssisted = false,
        sources = Array.Empty<object>(),
        termIds,
        details
    };

    private async Task<(TestUser Author, string CategoryId)> CreateAuthorAsync(string module)
    {
        var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, module))).EnableMfaAsync();
        var slug = $"c-{Guid.NewGuid():N}";
        var category = await (await admin.Client.PostAsJsonAsync(
                $"/api/v1/taxonomies/{module}/categories", new { name = slug, slug, parentCategoryId = (string?)null, isPublishable = true })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        return (await factory.CreateUserAsync((Roles.Contributor, module)), category.GetProperty("categoryId").GetString()!);
    }

    [Fact]
    public async Task Terms_are_managed_by_the_editorial_admin_of_any_module()
    {
        foreach (var module in new[] { Module, TestCases })
        {
            var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, module))).EnableMfaAsync();
            var slug = $"t-{Guid.NewGuid():N}";
            await admin.Client.PostAsJsonAsync("/api/v1/terms", new { type = "Tag", name = slug, slug })
                .EnsureStatusAsync(HttpStatusCode.Created);
        }
    }

    private static Task<HttpResponseMessage> CreateAsync(TestUser author, string moduleKey, string categoryId, object details) =>
        author.Client.PostAsJsonAsync("/api/v1/resources", new { moduleKey, categoryId, initialVersion = Content(details) });

    private static async Task<JsonElement> GetAsync(HttpClient client, string url) =>
        await (await client.GetAsync(url).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();

    private static void AssertSample(string code, JsonElement details) =>
        Assert.Equal(JsonSerializer.Serialize(Sample(code)), JsonSerializer.Serialize(details));

    [Fact]
    public async Task New_module_is_created_reviewed_and_published()
    {
        var (author, categoryId) = await CreateAuthorAsync(Module);
        var reviewer = await factory.CreateUserAsync((Roles.Reviewer, Module));
        // Os termos são da plataforma toda: este foi criado por quem administra outro módulo.
        var admin = await (await factory.CreateUserAsync((Roles.EditorialAdmin, TestCases))).EnableMfaAsync();
        var term = await (await admin.Client.PostAsJsonAsync("/api/v1/terms", new { type = "Tag", name = "Comum", slug = $"t-{Guid.NewGuid():N}" })
            .EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
        var created = await CreateAsync(author, Module, categoryId, Sample("E-1")).EnsureStatusAsync(HttpStatusCode.Created);
        var versionUrl = created.Headers.Location!.ToString();
        var resourceId = (await created.ReadJsonAsync()).GetProperty("resourceId").GetString();

        var edit = new HttpRequestMessage(HttpMethod.Put, versionUrl) { Content = JsonContent.Create(Content(Sample("E-2"), term.GetProperty("termId").GetString()!)) };
        edit.Headers.IfMatch.Add(created.Headers.ETag!);
        var edited = await author.Client.SendAsync(edit).EnsureStatusAsync(HttpStatusCode.OK);
        var submit = new HttpRequestMessage(HttpMethod.Post, $"{versionUrl}/submissions");
        submit.Headers.IfMatch.Add(edited.Headers.ETag!);
        await author.Client.SendAsync(submit).EnsureStatusAsync(HttpStatusCode.Created);

        var queued = Assert.Single(
            (await GetAsync(reviewer.Client, $"/api/v1/moderation/queue?moduleKey={Module}")).GetProperty("items").EnumerateArray());
        Assert.Equal(Module, queued.GetProperty("moduleKey").GetString());
        var submissionUrl = $"/api/v1/moderation/submissions/{queued.GetProperty("submissionId").GetString()}";
        AssertSample("E-2", (await GetAsync(reviewer.Client, submissionUrl)).GetProperty("content").GetProperty("details"));
        await reviewer.Client.PostAsync($"{submissionUrl}/approve", null).EnsureStatusAsync(HttpStatusCode.OK);

        var anonymous = factory.CreateClient();
        var published = await GetAsync(anonymous, $"/api/v1/resources/{resourceId}");
        AssertSample("E-2", published.GetProperty("details"));
        Assert.Equal("Comum", Assert.Single(published.GetProperty("terms").EnumerateArray()).GetProperty("name").GetString());
        Assert.Single((await GetAsync(anonymous, "/api/v1/resources?q=e-2")).GetProperty("items").EnumerateArray());
        Assert.Empty((await GetAsync(anonymous, "/api/v1/resources?q=e-1")).GetProperty("items").EnumerateArray());
        Assert.Single((await GetAsync(anonymous, $"/api/v1/resources?moduleKey={Module}")).GetProperty("items").EnumerateArray());
        Assert.Empty((await GetAsync(anonymous, $"/api/v1/resources?moduleKey={TestCases}&categoryId={categoryId}"))
            .GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Details_must_match_the_module_of_the_resource()
    {
        foreach (var (module, right, wrong) in new[] { (Module, Sample("E-1"), TestCase), (TestCases, TestCase, Sample("E-1")) })
        {
            var (author, categoryId) = await CreateAuthorAsync(module);
            await CreateAsync(author, module, categoryId, wrong).EnsureStatusAsync(HttpStatusCode.BadRequest);

            var created = await CreateAsync(author, module, categoryId, right).EnsureStatusAsync(HttpStatusCode.Created);
            var versionUrl = created.Headers.Location!.ToString();
            var edit = new HttpRequestMessage(HttpMethod.Put, versionUrl) { Content = JsonContent.Create(Content(wrong)) };
            edit.Headers.IfMatch.Add(created.Headers.ETag!);
            await author.Client.SendAsync(edit).EnsureStatusAsync(HttpStatusCode.BadRequest);

            var submit = new HttpRequestMessage(HttpMethod.Post, $"{versionUrl}/submissions");
            submit.Headers.IfMatch.Add(created.Headers.ETag!);
            var submission = await (await author.Client.SendAsync(submit).EnsureStatusAsync(HttpStatusCode.Created)).ReadJsonAsync();
            var reviewer = await factory.CreateUserAsync((Roles.Reviewer, module));
            await reviewer.Client.PostAsJsonAsync(
                    $"/api/v1/moderation/submissions/{submission.GetProperty("submissionId").GetString()}/reject",
                    new { justification = "x" })
                .EnsureStatusAsync(HttpStatusCode.OK);
            var versionsUrl = versionUrl[..versionUrl.LastIndexOf('/')];
            await author.Client.PostAsJsonAsync(versionsUrl, Content(wrong)).EnsureStatusAsync(HttpStatusCode.BadRequest);
            await author.Client.PostAsJsonAsync(versionsUrl, Content(right)).EnsureStatusAsync(HttpStatusCode.Created);
        }
    }

    [Theory]
    [InlineData("12345678901")]
    [InlineData("a\0b")]
    [InlineData(" ")]
    public async Task Rules_of_the_new_module_are_applied(string code)
    {
        var (author, categoryId) = await CreateAuthorAsync(Module);

        var problem = await (await CreateAsync(author, Module, categoryId, Sample(code))
            .EnsureStatusAsync(HttpStatusCode.BadRequest)).ReadJsonAsync();

        Assert.True(problem.GetProperty("errors").TryGetProperty("initialVersion.details.code", out _));
    }

    [Fact]
    public async Task Swagger_offers_the_details_of_every_module()
    {
        var schemas = (await GetAsync(factory.CreateClient(), "/swagger/v1/swagger.json"))
            .GetProperty("components").GetProperty("schemas");

        Assert.Equal(
            ["test-case", "sample"],
            schemas.GetProperty(nameof(VersionDetailsDto)).GetProperty("discriminator").GetProperty("mapping")
                .EnumerateObject().Select(kind => kind.Name));
        Assert.Equal(2, schemas.GetProperty(nameof(VersionDetailsDto)).GetProperty("oneOf").GetArrayLength());

        // Só o formato de cada módulo proíbe campos: no esquema comum, a proibição recusaria os campos do módulo.
        Assert.False(schemas.GetProperty(nameof(VersionDetailsDto)).TryGetProperty("additionalProperties", out _));
        Assert.False(schemas.GetProperty(nameof(SampleDetailsDto)).GetProperty("additionalProperties").GetBoolean());
    }
}
