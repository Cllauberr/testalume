using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Testalume.Modules.TestCases.Domain;

namespace Testalume.Modules.TestCases;

internal sealed class TestCaseDetailsConfiguration : IEntityTypeConfiguration<TestCaseDetails>
{
    public void Configure(EntityTypeBuilder<TestCaseDetails> builder)
    {
        builder.ToTable("TestCaseDetails");
        builder.Property(d => d.TestType).HasConversion<string>();
        builder.Property(d => d.Risk).HasConversion<string>();
        builder.Property(d => d.Priority).HasConversion<string>();
        // ToJson não serve aqui: OwnsMany é recusado com uma tabela por módulo, e ComplexCollection gera
        // consulta inválida quando há mais de um módulo (EF Core 10).
        builder.Property(d => d.Steps).HasColumnType("jsonb").HasConversion(
            steps => JsonSerializer.Serialize(steps, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<List<TestStep>>(json, JsonSerializerOptions.Default)!,
            new ValueComparer<List<TestStep>>(
                (a, b) => a!.SequenceEqual(b!),
                steps => steps.Aggregate(0, (hash, step) => HashCode.Combine(hash, step)),
                steps => steps.ToList()));
    }
}
