using System.Data;
using System.Globalization;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace LawyerPlatform.Infrastructure.LegalDocuments;

internal sealed partial class LegalAgreementPublicationGuard(
    LawyerPlatformDbContext db, ILogger<LegalAgreementPublicationGuard> logger) : ILegalAgreementPublicationGuard
{
    private const int TimeoutMilliseconds = 10_000;

    public async Task<Error?> AcquireSharedAsync(IReadOnlyList<LegalDocumentType> types, CancellationToken cancellationToken)
    {
        foreach (var type in types.Order())
        {
            var error = await AcquireAsync(PublicationResource(type), "Shared", cancellationToken);
            if (error is not null)
            {
                return error;
            }
        }
        return null;
    }

    public Task<Error?> AcquireExclusiveAsync(LegalDocumentType type, CancellationToken cancellationToken) =>
        AcquireAsync(PublicationResource(type), "Exclusive", cancellationToken);

    public Task<Error?> AcquireAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        AcquireAsync($"Avokatoo:LegalAgreementAccount:{accountId:N}", "Exclusive", cancellationToken);

    private static string PublicationResource(LegalDocumentType type) =>
        $"Avokatoo:LegalDocumentPublication:{((int)type).ToString(CultureInfo.InvariantCulture)}";

    private async Task<Error?> AcquireAsync(string resource, string mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (db.Database.CurrentTransaction is not { } transaction)
        {
            MissingTransaction(logger);
            return LegalAgreementAcceptanceErrors.TemporarilyUnavailable;
        }

        // The SQLite fixture starts immediate write transactions which serialize writers on the database.
        if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            return null;
        }
        if (!db.Database.IsSqlServer())
        {
            return LegalAgreementAcceptanceErrors.TemporarilyUnavailable;
        }

        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandTimeout = 15;
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = @resourceName, @LockMode = @mode,
                @LockOwner = N'Transaction', @LockTimeout = @timeout, @DbPrincipal = N'public';
            SELECT @result;
            """;
        command.Parameters.Add(new SqlParameter("@resourceName", SqlDbType.NVarChar, 255) { Value = resource });
        command.Parameters.Add(new SqlParameter("@mode", SqlDbType.NVarChar, 32) { Value = mode });
        command.Parameters.Add(new SqlParameter("@timeout", SqlDbType.Int) { Value = TimeoutMilliseconds });
        try
        {
            var result = await command.ExecuteScalarAsync(cancellationToken);
            if (result is 0 or 1)
            {
                return null;
            }
            LockRejected(logger, result as int?);
        }
        catch (SqlException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LockFailed(logger, exception.Number);
        }
        return LegalAgreementAcceptanceErrors.TemporarilyUnavailable;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Legal agreement publication guard requires an active database transaction")]
    private static partial void MissingTransaction(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Legal agreement database lock returned {LockResult}")]
    private static partial void LockRejected(ILogger logger, int? lockResult);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Legal agreement database lock failed with SQL error {SqlErrorNumber}")]
    private static partial void LockFailed(ILogger logger, int sqlErrorNumber);
}
