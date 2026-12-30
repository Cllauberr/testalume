using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Testalume.Modules.Identity;

namespace Testalume.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class ApiConventionTests(ApiFactory factory)
{
    [Fact]
    public async Task Unknown_route_returns_problem_details_with_code_and_trace()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("not_found", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Unsupported_method_has_its_own_code()
    {
        var response = await factory.CreateClient().DeleteAsync("/api/v1/resources")
            .EnsureStatusAsync(HttpStatusCode.MethodNotAllowed);

        Assert.Equal("method_not_allowed", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Blank_connection_string_prevents_startup(string connectionString)
    {
        await using var misconfigured = factory.WithWebHostBuilder(
            builder => builder.UseSetting("ConnectionStrings:Testalume", connectionString));

        var error = Assert.ThrowsAny<InvalidOperationException>(() => misconfigured.CreateClient());
        Assert.Contains("ConnectionStrings:Testalume", error.Message);
    }

    [Fact]
    public async Task Validation_errors_use_the_json_field_names()
    {
        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/v1/identity/registrations", new { email = "invalid" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);

        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.ReadJsonAsync();
        Assert.Equal("validation_error", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("email", out _));
    }

    [Fact]
    public async Task Json_errors_do_not_expose_internal_types()
    {
        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/v1/identity/registrations", new { email = "a@example.test", extra = true })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);

        Assert.DoesNotContain(typeof(EmailRequest).Namespace!, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Every_body_names_all_the_missing_required_fields()
    {
        var user = await factory.CreateUserAsync();
        var swagger = (await factory.CreateClient().GetFromJsonAsync<JsonNode>("/swagger/v1/swagger.json"))!;
        var bodies = 0;
        foreach (var (path, operations) in swagger["paths"]!.AsObject())
        {
            foreach (var (method, operation) in operations!.AsObject())
            {
                if (operation!["requestBody"]?["content"]!["application/json"]!["schema"] is not { } body)
                {
                    continue;
                }

                var reference = (body["allOf"]?[0] ?? body)["$ref"]!.GetValue<string>();
                if (swagger["components"]!["schemas"]![reference.Split('/')[^1]]!["required"] is not JsonArray required)
                {
                    continue;
                }

                var url = path.Replace("{versionNumber}", "1").Replace("{moduleKey}", "test-case-library");
                using var request = new HttpRequestMessage(
                    new HttpMethod(method.ToUpperInvariant()), Regex.Replace(url, @"\{\w+\}", Guid.NewGuid().ToString()))
                {
                    Content = JsonContent.Create(new { })
                };
                var response = await (await user.Client.SendAsync(request)).Content.ReadAsStringAsync();

                var errors = JsonNode.Parse(response)!["errors"];
                Assert.True(errors is not null, $"{method} {path}: {response}");
                Assert.Equal(required.Select(f => f!.GetValue<string>()).Order(), errors.AsObject().Select(e => e.Key).Order());
                Assert.DoesNotContain("Testalume", response);
                bodies++;
            }
        }

        Assert.True(bodies > 15, $"{bodies}");
    }

    [Theory]
    [InlineData("/api/Category")]
    [InlineData("/api/Product")]
    [InlineData("/api/Authentication/login")]
    public async Task Book_catalog_routes_no_longer_exist(string path)
    {
        await factory.CreateClient().GetAsync(path).EnsureStatusAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Swagger_describes_only_the_testalume_api()
    {
        var document = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");

        Assert.Equal("TESTALUME API", document.GetProperty("info").GetProperty("title").GetString());
        Assert.All(document.GetProperty("paths").EnumerateObject(), path => Assert.StartsWith("/api/v1/", path.Name));
        var scheme = Assert.Single(document.GetProperty("components").GetProperty("securitySchemes").EnumerateObject());
        Assert.Equal("bearer", scheme.Value.GetProperty("scheme").GetString());
    }
}
