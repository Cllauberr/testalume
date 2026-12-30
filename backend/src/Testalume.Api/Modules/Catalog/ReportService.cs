using Microsoft.EntityFrameworkCore;
using Testalume.Infrastructure.Api;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.Catalog;

/// <summary>Avisos de conteúdo incorreto, encerrados por quem não é autor nem avisou; nunca alteram o conteúdo.</summary>
public sealed class ReportService(TestalumeDbContext context, IAccessService access, TimeProvider time)
{
    private const int Limit = 10;
    private static readonly TimeSpan LimitWindow = TimeSpan.FromHours(24);

    public async Task<ReportResponse> CreateAsync(
        Guid resourceId, ReportRequest request, Actor actor, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        // Avisos simultâneos da mesma conta rodam um de cada vez; sem isto, passariam juntos pelo limite.
        await context.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "AspNetUsers" WHERE "Id" = {actor.Id} FOR NO KEY UPDATE""", cancellationToken);

        var resource = await context.Resources.AsNoTracking().Include(r => r.Category)
            .SingleOrDefaultAsync(r => r.Id == resourceId, cancellationToken);
        if (resource is null || !resource.IsPublic())
        {
            throw ApiException.NotFound();
        }

        var own = context.ResourceReports.Where(r => r.ReporterUserId == actor.Id);
        if (await own.AnyAsync(r => r.ResourceId == resourceId && r.Status == ReportStatus.Open, cancellationToken))
        {
            throw ApiException.Conflict("You already have an open report on this resource.");
        }

        var now = time.GetUtcNow();
        // O décimo aviso mais recente libera a vaga ao completar 24 horas.
        var blocking = await own.OrderByDescending(r => r.CreatedAt).Skip(Limit - 1)
            .Select(r => (DateTimeOffset?)r.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (blocking + LimitWindow - now is { } wait && wait > TimeSpan.Zero)
        {
            throw ApiException.TooManyRequests($"Each account can send {Limit} reports in 24 hours.", wait);
        }

        var report = new ResourceReport
        {
            ResourceId = resourceId,
            VersionNumber = resource.PublishedVersionNumber!.Value,
            ReporterUserId = actor.Id,
            Reason = request.Reason,
            Comment = request.Comment,
            CreatedAt = now
        };
        context.ResourceReports.Add(report);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(report);
    }

    public async Task<PageResponse<ReportQueueItemResponse>> ListOpenAsync(
        PageQuery query, Actor actor, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(actor, Permissions.ReportResolve, cancellationToken);
        if (!scope.Any)
        {
            throw ApiException.Forbidden();
        }

        var modules = scope.Modules.ToList();
        return await context.ResourceReports.AsNoTracking()
            .Where(r => r.Status == ReportStatus.Open)
            .Where(r => scope.Global || modules.Contains(r.Version!.Resource!.ModuleKey))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Select(r => new ReportQueueItemResponse(
                r.Id, r.ResourceId, r.Version!.Title, r.VersionNumber, r.Version.Resource!.PublishedVersionNumber!.Value,
                r.Reason, r.Comment, r.CreatedAt))
            .ToPageAsync(query, cancellationToken);
    }

    public async Task<ReportResponse> ResolveAsync(
        Guid reportId, ReportResolutionRequest request, Actor actor, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(actor, Permissions.ReportResolve, cancellationToken);
        var modules = scope.Modules.ToList();
        var report = await context.ResourceReports
            .Where(r => scope.Global || modules.Contains(r.Version!.Resource!.ModuleKey))
            .SingleOrDefaultAsync(r => r.Id == reportId, cancellationToken)
            ?? throw ApiException.NotFound();
        if (report.ReporterUserId == actor.Id
            || await context.VersionContributors.AnyAsync(
                c => c.ResourceId == report.ResourceId && c.UserId == actor.Id, cancellationToken))
        {
            throw ApiException.Forbidden();
        }

        if (report.Status != ReportStatus.Open)
        {
            throw ApiException.Conflict("The report was already closed.");
        }

        report.Status = request.Resolution == "Resolved" ? ReportStatus.Resolved : ReportStatus.Dismissed;
        report.ResolvedByUserId = actor.Id;
        report.ResolvedAt = time.GetUtcNow();
        report.Note = request.Note;
        await context.SaveChangesAsync(cancellationToken);
        return ToResponse(report);
    }

    private static ReportResponse ToResponse(ResourceReport r) =>
        new(r.Id, r.ResourceId, r.VersionNumber, r.Reason, r.Comment, r.Status, r.CreatedAt);
}
