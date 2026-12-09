using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LawyerPlatform.Application.Features.BusinessExports;

internal sealed class BusinessExportPermit(IOptions<BusinessExportOptions> options) : IDisposable
{
    private readonly SemaphoreSlim _slots = new(options.Value.MaxConcurrentExports, options.Value.MaxConcurrentExports);
    public Task<bool> TryAcquireAsync(CancellationToken cancellationToken) => _slots.WaitAsync(0, cancellationToken);
    public void Release() => _slots.Release();
    public void Dispose() => _slots.Dispose();
}

internal sealed partial class BusinessExportHandler(
    IBusinessExportDataReader reader,
    IBusinessExportWriter writer,
    BusinessExportPermit permit,
    IOptions<BusinessExportOptions> options,
    IServiceScopeFactory scopeFactory,
    IDateTimeProvider clock,
    ILogger<BusinessExportHandler> logger)
    : IQueryHandler<ExportLawyersQuery, BusinessExportFile>,
      IQueryHandler<ExportClientsQuery, BusinessExportFile>,
      IQueryHandler<ExportConsultationsQuery, BusinessExportFile>
{
    private static readonly Meter Meter = new("LawyerPlatform.BusinessExport");
    private static readonly Counter<long> Operations = Meter.CreateCounter<long>("business_export.operations");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("business_export.duration", "s");

    public Task<Result<BusinessExportFile>> Handle(ExportLawyersQuery request, CancellationToken cancellationToken)
        => ExportAsync(request, request.Filters, Permissions.Lawyers.Export, "Lawyers",
            (limit, arabic, ct) => reader.ReadLawyersAsync(request.Filters, limit, arabic, ct),
            BusinessExportSheets.Lawyers, cancellationToken);

    public Task<Result<BusinessExportFile>> Handle(ExportClientsQuery request, CancellationToken cancellationToken)
        => ExportAsync(request, request.Filters, Permissions.Clients.Export, "Clients",
            (limit, _, ct) => reader.ReadClientsAsync(request.Filters, limit, ct),
            BusinessExportSheets.Clients, cancellationToken);

    public Task<Result<BusinessExportFile>> Handle(ExportConsultationsQuery request, CancellationToken cancellationToken)
        => ExportAsync(request, request.Filters, Permissions.Consultations.Export, "Consultation_Requests",
            (limit, arabic, ct) => reader.ReadConsultationsAsync(request.Filters, limit, arabic, ct),
            BusinessExportSheets.Consultations, cancellationToken);

    private async Task<Result<BusinessExportFile>> ExportAsync<T>(
        IMultiplePermissionRequest request, BusinessExportFilters filters, string action, string report,
        Func<int, bool, CancellationToken, Task<IReadOnlyList<T>>> read,
        Func<IReadOnlyList<T>, ExportContext, ExportSheet<T>> build,
        CancellationToken cancellationToken)
    {
        var format = ExportFiltersValidator<BusinessExportFilters>.ParseFormat(filters.Format ?? "xlsx")!.Value;
        var formatName = format == BusinessExportFormat.Xlsx ? "xlsx" : "csv";
        var arabic = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var started = Stopwatch.GetTimestamp();
        var outcome = "cancelled";
        var acquired = false;

        Result<BusinessExportFile> Fail(Error error)
        {
            outcome = error.Code;
            return Result<BusinessExportFile>.Fail(error);
        }

        try
        {
            acquired = await permit.TryAcquireAsync(cancellationToken);
            if (!acquired)
            {
                return Fail(BusinessExportErrors.Busy);
            }

            var generatedOn = clock.UtcNow;
            var dimensions = BusinessExportSheets.AppliedDimensions(filters);
            var max = options.Value.MaxRecords;
            byte[] bytes;
            int count;
            try
            {
                if (filters is IExportLocationFilters location &&
                    await reader.ValidateReferencesAsync(location, cancellationToken) is { } referenceError)
                {
                    return Fail(referenceError);
                }

                var rows = await read(max + 1, arabic, cancellationToken);
                count = rows.Count;
                if (count > max)
                {
                    return Fail(BusinessExportErrors.Limit);
                }

                cancellationToken.ThrowIfCancellationRequested();
                var context = new ExportContext(arabic, generatedOn, dimensions);
                var sheet = build(rows, context);
                bytes = writer.Write(sheet, format, cancellationToken);
                if (bytes.Length == 0)
                {
                    LogFailure(logger, report, "empty_file");
                    return Fail(BusinessExportErrors.Generation);
                }

                if (context.InvalidDurations > 0)
                {
                    LogInvalidDurations(logger, context.InvalidDurations);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailure(logger, report, "generation");
                return Fail(BusinessExportErrors.Generation);
            }

            cancellationToken.ThrowIfCancellationRequested();
            // Use a fresh scope for release so neither cached authorization nor unrelated tracked changes are reused.
            await using var releaseScope = scopeFactory.CreateAsyncScope();
            try
            {
                var authorization = releaseScope.ServiceProvider.GetRequiredService<AdministrativeAuthorization>();
                if (await authorization.CheckAllAsync(request.RequiredPermissions, cancellationToken) is { } error)
                {
                    return Fail(error);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailure(logger, report, "authorization");
                return Fail(BusinessExportErrors.Generation);
            }

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var audit = releaseScope.ServiceProvider.GetRequiredService<AdministrativeAuditWriter>();
                var unitOfWork = releaseScope.ServiceProvider.GetRequiredService<IUnitOfWork<LawyerPlatformWritePersistence>>();
                await audit.AddAsync(action, report, Guid.NewGuid(), cancellationToken, newValues: new
                {
                    Report = report,
                    Format = formatName,
                    Locale = arabic ? "ar" : "en",
                    RowCount = count,
                    AppliedFilters = dimensions,
                    FileSize = bytes.Length
                });
                if (await unitOfWork.SaveChangesAsync(cancellationToken) < 1)
                {
                    LogFailure(logger, report, "audit");
                    return Fail(BusinessExportErrors.Audit);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailure(logger, report, "audit");
                return Fail(BusinessExportErrors.Audit);
            }

            cancellationToken.ThrowIfCancellationRequested();
            outcome = "success";
            return Result<BusinessExportFile>.Ok(new BusinessExportFile(
                $"Avokatoo_{report}_{generatedOn.ToString("yyyyMMdd_HHmmss'Z'", CultureInfo.InvariantCulture)}.{formatName}",
                format == BusinessExportFormat.Xlsx ? BusinessExportFile.ExcelContentType : BusinessExportFile.CsvContentType,
                bytes, format));
        }
        finally
        {
            if (acquired)
            {
                permit.Release();
            }

            var tags = new TagList { { "dataset", report }, { "format", formatName }, { "outcome", outcome } };
            Operations.Add(1, tags);
            Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Business export for {Report} failed during {Stage}.")]
    private static partial void LogFailure(ILogger logger, string report, string stage);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consultation export omitted {Count} negative elapsed intervals.")]
    private static partial void LogInvalidDurations(ILogger logger, int count);
}
