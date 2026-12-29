using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Testalume.Infrastructure.Persistence;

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
}
