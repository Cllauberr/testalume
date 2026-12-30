using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Testalume.Modules.Identity.Domain;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Infrastructure.Persistence;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("TaxonomyCategories");
        builder.Property(c => c.Name).HasMaxLength(100);
        builder.Property(c => c.Slug).HasMaxLength(100);
        builder.HasAlternateKey(c => new { c.Id, c.ModuleKey });
        builder.HasIndex(c => new { c.ModuleKey, c.Slug }).IsUnique();
        // A chave composta impede categoria-pai de outro módulo.
        builder.HasOne<Category>().WithMany()
            .HasForeignKey(c => new { c.ParentCategoryId, c.ModuleKey })
            .HasPrincipalKey(c => new { c.Id, c.ModuleKey })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TaxonomyTermConfiguration : IEntityTypeConfiguration<TaxonomyTerm>
{
    public void Configure(EntityTypeBuilder<TaxonomyTerm> builder)
    {
        builder.Property(t => t.Type).HasConversion<string>();
        builder.Property(t => t.Name).HasMaxLength(100);
        builder.Property(t => t.Slug).HasMaxLength(100);
        builder.Property(t => t.Revision).IsConcurrencyToken();
        builder.HasIndex(t => new { t.Type, t.Slug }).IsUnique();
    }
}

internal sealed class CatalogResourceConfiguration : IEntityTypeConfiguration<CatalogResource>
{
    public void Configure(EntityTypeBuilder<CatalogResource> builder)
    {
        builder.Property(r => r.Availability).HasConversion<string>();
        builder.Property(r => r.AvailabilityBeforeBlock).HasConversion<string>();
        builder.Property(r => r.Revision).IsConcurrencyToken();
        builder.HasOne(r => r.Category).WithMany()
            .HasForeignKey(r => new { r.CategoryId, r.ModuleKey })
            .HasPrincipalKey(c => new { c.Id, c.ModuleKey })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ResourceVersionConfiguration : IEntityTypeConfiguration<ResourceVersion>
{
    public const string OneOpenVersionIndex = "IX_ResourceVersions_OneOpenPerResource";

    public void Configure(EntityTypeBuilder<ResourceVersion> builder)
    {
        builder.ToTable(t => t.HasCheckConstraint("CK_ResourceVersions_Number", "\"Number\" > 0"));
        builder.HasKey(v => new { v.ResourceId, v.Number });
        builder.Property(v => v.Status).HasConversion<string>();
        builder.Property(v => v.Origin).HasConversion<string>();
        builder.Property(v => v.Title).HasMaxLength(200);
        builder.Property(v => v.Summary).HasMaxLength(2000);
        builder.Property(v => v.ChangeSummary).HasMaxLength(500);
        builder.Property(v => v.Revision).IsConcurrencyToken();
        builder.OwnsMany(v => v.Sources, sources => sources.ToJson());
        builder.HasIndex(v => v.ResourceId, OneOpenVersionIndex)
            .IsUnique()
            .HasFilter("\"Status\" IN ('Draft', 'InReview')");
        builder.HasOne(v => v.Resource).WithMany().HasForeignKey(v => v.ResourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(v => v.Details).WithOne()
            .HasForeignKey<VersionDetails>(d => new { d.ResourceId, d.VersionNumber })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(v => v.SearchText).WithOne()
            .HasForeignKey<VersionSearchText>(t => new { t.ResourceId, t.VersionNumber })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(v => v.Contributors).WithOne()
            .HasForeignKey(c => new { c.ResourceId, c.VersionNumber })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(v => v.Terms).WithMany().UsingEntity(
            "VersionTerms",
            right => right.HasOne(typeof(TaxonomyTerm)).WithMany()
                .HasForeignKey("TermId")
                .OnDelete(DeleteBehavior.Restrict),
            left => left.HasOne(typeof(ResourceVersion)).WithMany()
                .HasForeignKey("ResourceId", "VersionNumber")
                .OnDelete(DeleteBehavior.Restrict),
            join => join.HasKey("ResourceId", "VersionNumber", "TermId"));
    }
}

internal sealed class VersionDetailsConfiguration : IEntityTypeConfiguration<VersionDetails>
{
    public void Configure(EntityTypeBuilder<VersionDetails> builder)
    {
        // Uma tabela por módulo, sem tabela comum.
        builder.UseTpcMappingStrategy();
        builder.HasKey(d => new { d.ResourceId, d.VersionNumber });
    }
}

internal sealed class VersionSearchTextConfiguration : IEntityTypeConfiguration<VersionSearchText>
{
    public void Configure(EntityTypeBuilder<VersionSearchText> builder)
    {
        builder.ToTable("VersionSearchTexts");
        builder.HasKey(t => new { t.ResourceId, t.VersionNumber });
        builder.HasIndex(t => t.Text).HasMethod("gin").HasOperators("gin_trgm_ops");
    }
}

internal sealed class VersionContributorConfiguration : IEntityTypeConfiguration<VersionContributor>
{
    public void Configure(EntityTypeBuilder<VersionContributor> builder)
    {
        builder.HasKey(c => new { c.ResourceId, c.VersionNumber, c.UserId });
        builder.HasIndex(c => c.UserId);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SubmissionConfiguration : IEntityTypeConfiguration<Submission>
{
    public void Configure(EntityTypeBuilder<Submission> builder)
    {
        builder.HasIndex(s => new { s.ResourceId, s.VersionNumber }).IsUnique();
        builder.HasOne(s => s.Version).WithMany()
            .HasForeignKey(s => new { s.ResourceId, s.VersionNumber })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.SubmitterUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ReviewEventConfiguration : IEntityTypeConfiguration<ReviewEvent>
{
    public void Configure(EntityTypeBuilder<ReviewEvent> builder)
    {
        builder.Property(e => e.Decision).HasConversion<string>();
        builder.HasOne<Submission>().WithMany().HasForeignKey(e => e.SubmissionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(e => e.ReviewerUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AvailabilityEventConfiguration : IEntityTypeConfiguration<AvailabilityEvent>
{
    public void Configure(EntityTypeBuilder<AvailabilityEvent> builder)
    {
        builder.Property(e => e.From).HasConversion<string>();
        builder.Property(e => e.To).HasConversion<string>();
        builder.HasOne<CatalogResource>().WithMany().HasForeignKey(e => e.ResourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(e => e.ActorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AppealConfiguration : IEntityTypeConfiguration<Appeal>
{
    public void Configure(EntityTypeBuilder<Appeal> builder)
    {
        builder.Property(a => a.Target).HasConversion<string>();
        builder.Property(a => a.Status).HasConversion<string>();
        builder.Property(a => a.Revision).IsConcurrencyToken();
        builder.HasIndex(a => a.ContestedEventId).IsUnique();
        builder.HasOne(a => a.Resource).WithMany().HasForeignKey(a => a.ResourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Submission>().WithMany().HasForeignKey(a => a.SubmissionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(a => a.RequesterUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ResourceReportConfiguration : IEntityTypeConfiguration<ResourceReport>
{
    public void Configure(EntityTypeBuilder<ResourceReport> builder)
    {
        builder.Property(r => r.Reason).HasConversion<string>();
        // De dois encerramentos simultâneos, só o primeiro ainda encontra o aviso aberto.
        builder.Property(r => r.Status).HasConversion<string>().IsConcurrencyToken();
        builder.Property(r => r.Comment).HasMaxLength(1000);
        builder.Property(r => r.Note).HasMaxLength(2000);
        builder.HasIndex(r => new { r.ReporterUserId, r.ResourceId }, "IX_ResourceReports_OneOpenPerAccount")
            .IsUnique()
            .HasFilter("\"Status\" = 'Open'");
        builder.HasIndex(r => new { r.ReporterUserId, r.CreatedAt });
        builder.HasOne(r => r.Version).WithMany()
            .HasForeignKey(r => new { r.ResourceId, r.VersionNumber })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(r => r.ReporterUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(r => r.ResolvedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
