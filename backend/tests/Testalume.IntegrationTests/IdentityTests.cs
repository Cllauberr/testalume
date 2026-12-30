using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization.Domain;

namespace Testalume.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class IdentityTests(ApiFactory factory)
{
    private const string Sessions = "/api/v1/identity/sessions";
    private const string Me = "/api/v1/identity/me";
    private const string Totp = "/api/v1/identity/me/mfa/totp";

    [Fact]
    public async Task Verified_account_becomes_member_and_can_end_its_session()
    {
        var user = await factory.CreateUserAsync();

        var me = await (await user.Client.GetAsync(Me).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        Assert.Equal(user.Email, me.GetProperty("email").GetString());
        Assert.Equal("Member", Assert.Single(me.GetProperty("roles").EnumerateArray()).GetProperty("role").GetString());

        await user.Client.DeleteAsync($"{Sessions}/current").EnsureStatusAsync(HttpStatusCode.NoContent);
        await user.Client.GetAsync(Me).EnsureStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Registration_and_reset_do_not_reveal_whether_an_account_exists()
    {
        var existing = await factory.CreateUserAsync();
        var client = factory.CreateClient();
        factory.Emails.Forget(existing.Email);

        await client.PostAsJsonAsync("/api/v1/identity/registrations", new { email = existing.Email })
            .EnsureStatusAsync(HttpStatusCode.Accepted);
        Assert.False(factory.Emails.HasMessage(existing.Email));

        var unknown = TestAccounts.NewEmail();
        await client.PostAsJsonAsync("/api/v1/identity/password-resets", new { email = unknown })
            .EnsureStatusAsync(HttpStatusCode.Accepted);
        Assert.False(factory.Emails.HasMessage(unknown));
    }

    [Fact]
    public async Task Login_failures_look_the_same_and_five_attempts_lock_the_account()
    {
        var user = await factory.CreateUserAsync();
        var client = factory.CreateClient();

        var unknown = await client.PostAsJsonAsync(Sessions, new { email = TestAccounts.NewEmail(), password = "wrong-password-value" });
        var wrong = await client.PostAsJsonAsync(Sessions, new { email = user.Email, password = "wrong-password-value" });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        var unknownProblem = await unknown.ReadJsonAsync();
        var wrongProblem = await wrong.ReadJsonAsync();
        Assert.Equal(unknownProblem.GetProperty("title").GetString(), wrongProblem.GetProperty("title").GetString());

        for (var attempt = 0; attempt < 4; attempt++)
        {
            await client.PostAsJsonAsync(Sessions, new { email = user.Email, password = "wrong-password-value" })
                .EnsureStatusAsync(HttpStatusCode.Unauthorized);
        }

        await client.PostAsJsonAsync(Sessions, new { email = user.Email, password = user.Password })
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_rotates_and_reuse_revokes_the_whole_session()
    {
        var user = await factory.CreateUserAsync();
        var client = factory.CreateClient();
        const string refresh = $"{Sessions}/current/refresh";

        var rotated = await (await client.PostAsJsonAsync(refresh, new { refreshToken = user.RefreshToken })
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        var newClient = factory.ClientFor(rotated.GetProperty("accessToken").GetString()!);
        await newClient.GetAsync(Me).EnsureStatusAsync(HttpStatusCode.OK);

        await client.PostAsJsonAsync(refresh, new { refreshToken = user.RefreshToken })
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);

        await newClient.GetAsync(Me).EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await client.PostAsJsonAsync(refresh, new { refreshToken = rotated.GetProperty("refreshToken").GetString() })
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Password_reset_token_works_once_and_ends_open_sessions()
    {
        var user = await factory.CreateUserAsync();
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/v1/identity/password-resets", new { email = user.Email })
            .EnsureStatusAsync(HttpStatusCode.Accepted);
        var reset = new { token = factory.Emails.LastToken(user.Email), newPassword = "a-brand-new-passphrase" };
        const string confirmations = "/api/v1/identity/password-resets/confirmations";

        await client.PostAsJsonAsync(confirmations, reset).EnsureStatusAsync(HttpStatusCode.NoContent);
        await client.PostAsJsonAsync(confirmations, reset).EnsureStatusAsync(HttpStatusCode.BadRequest);

        await user.Client.GetAsync(Me).EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await factory.LoginAsync(user.Email, "a-brand-new-passphrase");
    }

    [Fact]
    public async Task Password_reset_unlocks_the_account_despite_a_simultaneous_failure()
    {
        var user = await factory.CreateUserAsync();
        const string newPassword = "a-brand-new-passphrase";
        await factory.CreateClient().PostAsJsonAsync("/api/v1/identity/password-resets", new { email = user.Email })
            .EnsureStatusAsync(HttpStatusCode.Accepted);

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
            // Reproduz erros de login registrados entre a troca da senha e o desbloqueio.
            var trigger = $"""
                CREATE FUNCTION fail_on_reset() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW."LockoutEnd" := now() + interval '5 minutes';
                    NEW."AccessFailedCount" := 4;
                    NEW."ConcurrencyStamp" := 'changed-by-another-request';
                    RETURN NEW;
                END $$;
                CREATE TRIGGER fail_on_reset BEFORE UPDATE ON "AspNetUsers" FOR EACH ROW
                WHEN (OLD."Email" = '{user.Email}' AND OLD."PasswordHash" IS DISTINCT FROM NEW."PasswordHash")
                EXECUTE FUNCTION fail_on_reset();
                """;
            await context.Database.ExecuteSqlRawAsync(trigger);
            try
            {
                await factory.CreateClient().PostAsJsonAsync(
                        "/api/v1/identity/password-resets/confirmations",
                        new { token = factory.Emails.LastToken(user.Email), newPassword })
                    .EnsureStatusAsync(HttpStatusCode.NoContent);
            }
            finally
            {
                await context.Database.ExecuteSqlRawAsync("DROP FUNCTION fail_on_reset CASCADE");
            }
        }

        // A contagem também recomeça: um único erro não bloqueia de novo.
        await SignInAsync(user.Email, "wrong-password-value").EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await factory.LoginAsync(user.Email, newPassword);
    }

    [Fact]
    public async Task Confirmation_token_cannot_be_replayed_to_change_the_password()
    {
        var email = TestAccounts.NewEmail();
        await factory.RegisterAsync(email);

        await factory.CreateClient().PostAsJsonAsync(
                "/api/v1/identity/email-verifications/confirmations",
                new { token = factory.Emails.LastToken(email), password = "attacker-chosen-passphrase" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Invalid_payloads_are_rejected_with_json_field_names()
    {
        var client = factory.CreateClient();

        var missing = await client.PostAsJsonAsync("/api/v1/identity/registrations", new { email = "not-an-email" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
        Assert.True((await missing.ReadJsonAsync()).GetProperty("errors").TryGetProperty("email", out _));

        await client.PostAsJsonAsync("/api/v1/identity/registrations", new { email = TestAccounts.NewEmail(), role = "PlatformAdmin" })
            .EnsureStatusAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Administrator_needs_totp_and_codes_cannot_be_reused()
    {
        var admin = await factory.CreateUserAsync((Roles.PlatformAdmin, null));

        var enrollment = await (await admin.Client.PostAsync("/api/v1/identity/me/mfa/totp", null)
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        var key = enrollment.GetProperty("sharedKey").GetString()!;
        var code = TestAccounts.Totp(key);
        var recovery = (await (await admin.Client.PostAsJsonAsync("/api/v1/identity/me/mfa/totp/confirmations", new { code })
                .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync())
            .GetProperty("recoveryCodes")[0].GetString()!;

        async Task<string> ChallengeAsync()
        {
            var challenge = await factory.LoginAsync(admin.Email);
            Assert.Equal("mfaRequired", challenge.GetProperty("status").GetString());
            return challenge.GetProperty("challengeToken").GetString()!;
        }

        var client = factory.CreateClient();
        // O código usado na ativação não vale de novo.
        await client.PostAsJsonAsync($"{Sessions}/mfa", new { challengeToken = await ChallengeAsync(), code, method = "totp" })
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);

        var token = await ChallengeAsync();
        var login = new { challengeToken = token, code = recovery, method = "recoveryCode" };
        await client.PostAsJsonAsync($"{Sessions}/mfa", login).EnsureStatusAsync(HttpStatusCode.OK);
        await client.PostAsJsonAsync($"{Sessions}/mfa", login).EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await client.PostAsJsonAsync($"{Sessions}/mfa", new { challengeToken = await ChallengeAsync(), code = recovery, method = "recoveryCode" })
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var stored = await context.UserTokens.Select(t => t.Value!).ToListAsync();
        Assert.DoesNotContain(stored, value => value.Contains(key) || value.Contains(recovery));
    }

    private sealed record MfaUser(TestUser User, string Key, string ActivationCode, string RecoveryCode);

    private async Task<MfaUser> CreateMfaUserAsync()
    {
        var user = await factory.CreateUserAsync();
        var enrollment = await (await user.Client.PostAsync(Totp, null).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        var key = enrollment.GetProperty("sharedKey").GetString()!;
        var code = TestAccounts.Totp(key);
        var confirmed = await (await user.Client.PostAsJsonAsync($"{Totp}/confirmations", new { code })
            .EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        return new MfaUser(user, key, code, confirmed.GetProperty("recoveryCodes")[0].GetString()!);
    }

    private async Task<string> ChallengeAsync(MfaUser account) =>
        (await factory.LoginAsync(account.User.Email)).GetProperty("challengeToken").GetString()!;

    private async Task<List<string>> ChallengesAsync(MfaUser account, int count)
    {
        var challenges = new List<string>();
        while (challenges.Count < count)
        {
            challenges.Add(await ChallengeAsync(account));
        }

        return challenges;
    }

    private Task<HttpResponseMessage> CompleteMfaAsync(string challengeToken, string code, string method = "totp") =>
        factory.CreateClient().PostAsJsonAsync($"{Sessions}/mfa", new { challengeToken, code, method });

    private Task<HttpResponseMessage> SignInAsync(string email, string password) =>
        factory.CreateClient().PostAsJsonAsync(Sessions, new { email, password });

    private async Task ExpireLockoutAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
        var expired = await context.Users
            .Where(u => u.Email == email && u.LockoutEnd > DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.LockoutEnd, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(1, expired);
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{0} ")]
    [InlineData(" {0}")]
    [InlineData("+{0}")]
    [InlineData("0{0}")]
    [InlineData("{0}\n")]
    public async Task Used_totp_code_is_refused_in_any_format(string format)
    {
        var account = await CreateMfaUserAsync();

        await CompleteMfaAsync(await ChallengeAsync(account), string.Format(format, account.ActivationCode))
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await CompleteMfaAsync(await ChallengeAsync(account), TestAccounts.Totp(account.Key, 1))
            .EnsureStatusAsync(HttpStatusCode.OK);
        // Um código mais novo não libera de novo o anterior, que ainda está na janela de validade.
        await CompleteMfaAsync(await ChallengeAsync(account), account.ActivationCode)
            .EnsureStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("{0} ")]
    [InlineData("+{0}")]
    [InlineData("0{0}")]
    public async Task Totp_enrollment_accepts_only_six_digits(string format)
    {
        var user = await factory.CreateUserAsync();
        var enrollment = await (await user.Client.PostAsync(Totp, null).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        var code = string.Format(format, TestAccounts.Totp(enrollment.GetProperty("sharedKey").GetString()!));

        await user.Client.PostAsJsonAsync($"{Totp}/confirmations", new { code }).EnsureStatusAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Totp_confirmation_on_a_locked_account_has_its_own_error()
    {
        var user = await factory.CreateUserAsync();
        var enrollment = await (await user.Client.PostAsync(Totp, null).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        var code = TestAccounts.Totp(enrollment.GetProperty("sharedKey").GetString()!);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await SignInAsync(user.Email, "wrong-password-value").EnsureStatusAsync(HttpStatusCode.Unauthorized);
        }

        var locked = await (await user.Client.PostAsJsonAsync($"{Totp}/confirmations", new { code })
            .EnsureStatusAsync(HttpStatusCode.Conflict)).ReadJsonAsync();
        Assert.Equal("account_locked", locked.GetProperty("code").GetString());

        // O código recusado pelo bloqueio não é gasto.
        await ExpireLockoutAsync(user.Email);
        await user.Client.PostAsJsonAsync($"{Totp}/confirmations", new { code }).EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Theory]
    [Trait("Category", "Concurrency")]
    [InlineData("totp")]
    [InlineData("recoveryCode")]
    public async Task Simultaneous_logins_with_the_same_code_open_one_session(string method)
    {
        var account = await CreateMfaUserAsync();
        var challenges = await ChallengesAsync(account, 10);
        var code = method == "totp" ? TestAccounts.Totp(account.Key, 1) : account.RecoveryCode;

        var responses = await Task.WhenAll(challenges.Select(challenge => CompleteMfaAsync(challenge, code, method)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_totp_confirmations_enable_it_once()
    {
        var user = await factory.CreateUserAsync();
        var enrollment = await (await user.Client.PostAsync(Totp, null).EnsureStatusAsync(HttpStatusCode.OK)).ReadJsonAsync();
        var key = enrollment.GetProperty("sharedKey").GetString()!;

        // Códigos vizinhos: ambos são válidos, mas só uma confirmação pode emitir códigos de recuperação.
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            user.Client.PostAsJsonAsync($"{Totp}/confirmations", new { code = TestAccounts.Totp(key, i % 2) })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses, r => Assert.True((int)r.StatusCode < 500));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_wrong_passwords_lock_the_account()
    {
        var user = await factory.CreateUserAsync();

        // 401 em todas mostra que o limite por IP (429) não interferiu.
        var failures = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SignInAsync(user.Email, "wrong-password-value")));
        Assert.All(failures, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));

        var locked = await (await SignInAsync(user.Email, user.Password).EnsureStatusAsync(HttpStatusCode.Unauthorized)).ReadJsonAsync();
        var unknown = await (await SignInAsync(TestAccounts.NewEmail(), user.Password)
            .EnsureStatusAsync(HttpStatusCode.Unauthorized)).ReadJsonAsync();
        Assert.Equal(WithoutTrace(unknown), WithoutTrace(locked));

        await ExpireLockoutAsync(user.Email);
        await factory.LoginAsync(user.Email);
    }

    [Fact]
    public async Task Recovery_code_survives_a_lockout_during_its_redemption()
    {
        var account = await CreateMfaUserAsync();
        var challenges = await ChallengesAsync(account, 2);

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();
            // Bloqueia a conta entre o resgate do código e a confirmação do acerto.
            var trigger = $"""
                CREATE FUNCTION lock_on_redeem() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN NEW."LockoutEnd" := now() + interval '5 minutes'; RETURN NEW; END $$;
                CREATE TRIGGER lock_on_redeem BEFORE UPDATE ON "AspNetUsers" FOR EACH ROW
                WHEN (OLD."Email" = '{account.User.Email}') EXECUTE FUNCTION lock_on_redeem();
                """;
            await context.Database.ExecuteSqlRawAsync(trigger);
            try
            {
                await CompleteMfaAsync(challenges[0], account.RecoveryCode, "recoveryCode")
                    .EnsureStatusAsync(HttpStatusCode.Unauthorized);
            }
            finally
            {
                await context.Database.ExecuteSqlRawAsync("DROP FUNCTION lock_on_redeem CASCADE");
            }
        }

        await ExpireLockoutAsync(account.User.Email);
        await CompleteMfaAsync(challenges[1], account.RecoveryCode, "recoveryCode").EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_wrong_second_factors_lock_the_account()
    {
        var account = await CreateMfaUserAsync();
        var challenges = await ChallengesAsync(account, 22);

        var failures = await Task.WhenAll(challenges.Take(20).Select((challenge, i) =>
            CompleteMfaAsync(challenge, "not-a-code", i % 2 == 0 ? "totp" : "recoveryCode")));
        Assert.All(failures, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));

        await CompleteMfaAsync(challenges[20], TestAccounts.Totp(account.Key, 1)).EnsureStatusAsync(HttpStatusCode.Unauthorized);
        await SignInAsync(account.User.Email, account.User.Password).EnsureStatusAsync(HttpStatusCode.Unauthorized);

        await ExpireLockoutAsync(account.User.Email);
        await CompleteMfaAsync(challenges[21], account.RecoveryCode, "recoveryCode").EnsureStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Correct_login_clears_previous_failures()
    {
        var user = await factory.CreateUserAsync();

        for (var round = 0; round < 2; round++)
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                await SignInAsync(user.Email, "wrong-password-value").EnsureStatusAsync(HttpStatusCode.Unauthorized);
            }

            await factory.LoginAsync(user.Email);
        }
    }

    private static string WithoutTrace(System.Text.Json.JsonElement problem) => string.Join(
        '\n', problem.EnumerateObject().Where(p => p.Name != "traceId").Select(p => p.ToString()));

    [Fact]
    public async Task Audit_records_cannot_be_changed()
    {
        await factory.CreateUserAsync((Roles.PlatformAdmin, null));
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();

        await Assert.ThrowsAnyAsync<Exception>(() => context.AdministrativeAuditEvents.ExecuteDeleteAsync());
    }
}

[Collection(ApiCollection.Name)]
public sealed class LastPlatformAdminTests
{
    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Simultaneous_revocations_keep_one_platform_admin()
    {
        // Banco próprio: administradores criados por outros testes esconderiam a falha.
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var admins = new[]
        {
            await factory.CreateUserAsync((Roles.PlatformAdmin, null)),
            await factory.CreateUserAsync((Roles.PlatformAdmin, null))
        };
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestalumeDbContext>();

        // O PostgreSQL congela pg_stat_activity dentro de uma transação; por isso, uma conexão trava e outra observa.
        using var blockerScope = factory.Services.CreateScope();
        var blocker = blockerScope.ServiceProvider.GetRequiredService<TestalumeDbContext>();

        // Segura a gravação das concessões até as duas revogações estarem em andamento, paradas em alguma trava.
        Task<Exception?>[] revocations;
        await using (var transaction = await blocker.Database.BeginTransactionAsync())
        {
            await blocker.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "ScopedRoleAssignments" WHERE "Role" = {Roles.PlatformAdmin} FOR UPDATE""");
            revocations = [.. admins.Select(admin => Record.ExceptionAsync(() => factory.GrantAsync(grants =>
                grants.RevokeRoleAsync(admin.Email, Roles.PlatformAdmin, null, "integration test"))))];
            await WaitForBlockedConnectionsAsync(context, revocations.Length);
            await transaction.CommitAsync();
        }

        var refusal = Assert.Single(await Task.WhenAll(revocations), e => e is not null);
        Assert.Equal("The last active PlatformAdmin cannot be removed.", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Equal(1, await context.ScopedRoleAssignments.CountAsync(a => a.Role == Roles.PlatformAdmin && a.RevokedAt == null));
        Assert.Equal(1, await context.AdministrativeAuditEvents.CountAsync(e => e.Action == "role.revoke"));
    }

    private static async Task WaitForBlockedConnectionsAsync(TestalumeDbContext context, int expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (await context.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_stat_activity
            WHERE datname = current_database() AND wait_event_type = 'Lock'
            """).SingleAsync(timeout.Token) < expected)
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}

public sealed class RateLimitedApiFactory : ApiFactory
{
    protected override int IdentityRequestsPerMinute => 2;

}

[Collection(ApiCollection.Name)]
public sealed class RateLimitTests
{
    [Fact]
    public async Task Identity_endpoints_answer_429_with_retry_after()
    {
        await using var factory = new RateLimitedApiFactory();
        await factory.InitializeAsync();
        var client = factory.CreateClient();
        var request = new { email = "nobody@example.test", password = "wrong-password-value" };

        HttpResponseMessage response = null!;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            response = await client.PostAsJsonAsync("/api/v1/identity/sessions", request);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.Equal("rate_limited", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }
}
