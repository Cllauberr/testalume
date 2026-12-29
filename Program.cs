using System.Reflection;
using api_rest.Infrastructure.Api;
using api_rest.Modules.Authorization;
using api_rest.Modules.Identity;
using api_rest.Modules.Library;
using api_rest.Testalume.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Testalume");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("ConnectionStrings:Testalume is required.");
var postgresConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
{
    SslMode = builder.Environment.IsDevelopment() ? SslMode.Prefer : SslMode.Require
}.ConnectionString;

builder.Services.AddApiConventions();
builder.Services.AddDbContext<TestalumeDbContext>(options => options.UseNpgsql(postgresConnectionString));
builder.Services.AddIdentityModule(builder.Configuration, builder.Environment);
builder.Services.AddScoped<IAccessService, AccessService>();
builder.Services.AddScoped<GrantService>();
builder.Services.AddLibraryModule();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "TESTALUME API",
        Version = "v1",
        Description = "Plataforma de conhecimento para QA."
    });
    options.AddSecurityDefinition(IdentityModule.AuthenticationScheme, new OpenApiSecurityScheme
    {
        Description = "Informe o accessToken retornado por POST /api/v1/identity/sessions.",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = IdentityModule.AuthenticationScheme
                }
            },
            []
        }
    });
    options.IncludeXmlComments(Assembly.GetExecutingAssembly());
});

var app = builder.Build();

if (await AdminCli.TryRunAsync(app.Services, args))
    return;

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "TESTALUME API v1");
    options.RoutePrefix = string.Empty;
});

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program;
