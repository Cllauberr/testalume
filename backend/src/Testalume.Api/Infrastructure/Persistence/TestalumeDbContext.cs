using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Identity.Domain;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Infrastructure.Persistence
{
    public class TestalumeDbContext(DbContextOptions<TestalumeDbContext> options)
        : IdentityUserContext<AppUser, Guid>(options)
    {
        public DbSet<AuthSession> AuthSessions => Set<AuthSession>();
        public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
        public DbSet<MfaChallenge> MfaChallenges => Set<MfaChallenge>();
        public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
        public DbSet<ScopedRoleAssignment> ScopedRoleAssignments => Set<ScopedRoleAssignment>();
        public DbSet<ScopedPermissionAssignment> ScopedPermissionAssignments => Set<ScopedPermissionAssignment>();
        public DbSet<AdministrativeAuditEvent> AdministrativeAuditEvents => Set<AdministrativeAuditEvent>();
        public DbSet<Category> Categories => Set<Category>();
        public DbSet<TaxonomyTerm> TaxonomyTerms => Set<TaxonomyTerm>();
        public DbSet<CatalogResource> Resources => Set<CatalogResource>();
        public DbSet<ResourceVersion> ResourceVersions => Set<ResourceVersion>();
        public DbSet<VersionContributor> VersionContributors => Set<VersionContributor>();
        public DbSet<Submission> Submissions => Set<Submission>();
        public DbSet<ReviewEvent> ReviewEvents => Set<ReviewEvent>();
        public DbSet<AvailabilityEvent> AvailabilityEvents => Set<AvailabilityEvent>();
        public DbSet<Appeal> Appeals => Set<Appeal>();
        public DbSet<ResourceReport> ResourceReports => Set<ResourceReport>();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.HasPostgresExtension("pg_trgm");
            builder.ApplyConfigurationsFromAssembly(typeof(TestalumeDbContext).Assembly);
        }
    }
}
