using System.Diagnostics;
using System.Globalization;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.LegalDocuments;
using Microsoft.Extensions.Logging;

namespace LawyerPlatform.Application.Features.LegalAgreementAcceptances;

internal sealed partial class LegalAgreementAcceptanceService(
    ILegalAgreementAcceptanceStore store,
    ILegalAgreementPublicationGuard guard,
    IUserAuthenticationStateReader accounts,
    ICurrentUser currentUser,
    IDateTimeProvider clock,
    ILogger<LegalAgreementAcceptanceService> logger)
{
    public async Task<Result<(Guid Id, LegalAgreementActorType Actor)>> GetActorAsync(
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } id || id == Guid.Empty ||
            !int.TryParse(currentUser.GetClaimValue(LawyerPlatformClaimTypes.CredentialVersion), NumberStyles.None,
                CultureInfo.InvariantCulture, out var credentialVersion))
        {
            return Result<(Guid, LegalAgreementActorType)>.Fail(
                Error.Unauthorized(ErrorCodes.Common.Unauthorized, string.Empty));
        }

        var account = await accounts.ReadAsync(id, cancellationToken);
        if (account is null || account.Status != AccountStatus.Active || account.CredentialVersion != credentialVersion ||
            currentUser.GetClaimValue(LawyerPlatformClaimTypes.Role) != account.Role.ToString())
        {
            return Result<(Guid, LegalAgreementActorType)>.Fail(
                Error.Unauthorized(ErrorCodes.Common.Unauthorized, string.Empty));
        }

        if (LegalAgreementRules.ForRole(account.Role) is not { } actor)
        {
            return Result<(Guid, LegalAgreementActorType)>.Fail(LegalAgreementAcceptanceErrors.InvalidActor);
        }

        if (account.IsFirstLogin || !string.Equals(currentUser.GetClaimValue(LawyerPlatformClaimTypes.PasswordChangeRequired),
                "false", StringComparison.OrdinalIgnoreCase))
        {
            return Result<(Guid, LegalAgreementActorType)>.Fail(AccountErrors.PasswordChangeRequired);
        }

        return Result<(Guid, LegalAgreementActorType)>.Ok((id, actor));
    }

    public async Task<Error?> RequireCurrentAsync(LegalAgreementActorType expectedActor, CancellationToken cancellationToken)
    {
        var owner = await GetActorAsync(cancellationToken);
        if (owner.IsFailure)
        {
            return owner.Errors[0];
        }
        if (owner.Value.Actor != expectedActor)
        {
            return LegalAgreementAcceptanceErrors.InvalidActor;
        }

        var current = await LockAndReadAsync(expectedActor, null, cancellationToken);
        if (current.IsFailure)
        {
            return current.Errors[0];
        }

        var accepted = await store.ReadAcceptedVersionsAsync(owner.Value.Id, current.Value, cancellationToken);
        return accepted.Count == current.Value.Length ? null : LegalAgreementAcceptanceErrors.AcceptanceRequired;
    }

    public async Task<Result<IReadOnlyList<LegalAgreementAcceptanceInput>>> ValidateSubmissionAsync(
        LegalAgreementActorType actor, Guid? accountId, IReadOnlyList<LegalAgreementAcceptanceInput?>? inputs,
        CancellationToken cancellationToken)
    {
        var types = LegalAgreementRules.RequiredTypes(actor);
        var error = LegalAgreementInputValidation.Check(inputs, accountId.HasValue ? 0 : types.Count, types.Count);
        if (error is not null)
        {
            return Result<IReadOnlyList<LegalAgreementAcceptanceInput>>.Fail(error);
        }

        var current = await LockAndReadAsync(actor, accountId, cancellationToken);
        if (current.IsFailure)
        {
            return Result<IReadOnlyList<LegalAgreementAcceptanceInput>>.Fail(current.Errors);
        }

        var submitted = inputs!.Select(item => item!).ToArray();
        var otherIds = submitted.Select(item => item.VersionId).Except(current.Value).ToArray();
        if (otherIds.Length > 0)
        {
            var stale = await store.ContainsHistoricalPublicationAsync(types, otherIds, clock.UtcNow, cancellationToken);
            return Result<IReadOnlyList<LegalAgreementAcceptanceInput>>.Fail(stale
                ? LegalAgreementAcceptanceErrors.VersionOutdated
                : LegalAgreementAcceptanceErrors.AcceptanceSetInvalid);
        }

        var accepted = accountId is { } id
            ? await store.ReadAcceptedVersionsAsync(id, current.Value, cancellationToken)
            : new HashSet<Guid>();
        var pending = submitted.Where(item => !accepted.Contains(item.VersionId)).ToArray();
        return pending.Length == current.Value.Length - accepted.Count
            ? Result<IReadOnlyList<LegalAgreementAcceptanceInput>>.Ok(pending)
            : Result<IReadOnlyList<LegalAgreementAcceptanceInput>>.Fail(LegalAgreementAcceptanceErrors.AcceptanceSetInvalid);
    }

    public Error? StageAccount(UserAccount account, LegalAgreementAcceptanceSource source,
        IReadOnlyList<LegalAgreementAcceptanceInput> inputs)
        => LegalAgreementRules.ForRole(account.Role) is { } actor
            ? Stage(account.Id, null, actor, source, inputs)
            : LegalAgreementAcceptanceErrors.InvalidActor;

    public Error? StageReAcceptance(Guid accountId, LegalAgreementActorType actor,
        IReadOnlyList<LegalAgreementAcceptanceInput> inputs)
        => Stage(accountId, null, actor, LegalAgreementAcceptanceSource.ReAcceptance, inputs);

    public Error? StageGuest(ConsultationRequest request, IReadOnlyList<LegalAgreementAcceptanceInput> inputs)
        => request.ClientProfileId is null && request.GuestPhoneNumber is not null
            ? Stage(null, request.Id, LegalAgreementActorType.Guest, LegalAgreementAcceptanceSource.GuestConsultation, inputs)
            : LegalAgreementAcceptanceErrors.InvalidActor;

    public async Task<LegalAgreementStatus> ReadStatusAsync(
        Guid accountId, LegalAgreementActorType actor, string language, CancellationToken cancellationToken)
    {
        var required = LegalAgreementRules.RequiredTypes(actor);
        var rows = await store.ReadStatusAsync(accountId, required, clock.UtcNow, cancellationToken);
        var agreements = required.Select(type =>
        {
            var row = rows.SingleOrDefault(fact => fact.Type == type);
            var current = row?.Current;
            var useEnglish = language == "en" && !string.IsNullOrWhiteSpace(current?.TitleEn);
            return new LegalAgreementStatusItem(type.ToString(), LegalAgreementRules.Action(type), current is not null,
                current?.Id, current?.Number, useEnglish ? current?.TitleEn : current?.TitleAr,
                current is null ? null : useEnglish ? "en" : "ar", current?.EffectiveFromUtc,
                row?.IsAccepted == true, row?.Latest);
        }).ToArray();

        var status = required.Count == 0 ? LegalAgreementComplianceStatus.NotApplicable
            : agreements.Any(item => !item.IsAvailable) ? LegalAgreementComplianceStatus.ConfigurationUnavailable
            : agreements.Any(item => !item.IsAccepted) ? LegalAgreementComplianceStatus.AcceptanceRequired
            : LegalAgreementComplianceStatus.UpToDate;
        return new(actor.ToString(), status.ToString(), status == LegalAgreementComplianceStatus.UpToDate, agreements);
    }

    private async Task<Result<Guid[]>> LockAndReadAsync(
        LegalAgreementActorType actor, Guid? accountId, CancellationToken cancellationToken)
    {
        var types = LegalAgreementRules.RequiredTypes(actor);
        if (types.Count == 0)
        {
            return Result<Guid[]>.Fail(LegalAgreementAcceptanceErrors.InvalidActor);
        }

        var error = await guard.AcquireSharedAsync(types, cancellationToken);
        if (error is null && accountId is { } id)
        {
            error = await guard.AcquireAccountAsync(id, cancellationToken);
        }
        if (error is not null)
        {
            return Result<Guid[]>.Fail(error);
        }

        var current = await store.ReadCurrentAsync(types, clock.UtcNow, cancellationToken);
        if (current.Count != types.Count)
        {
            PublicationUnavailable(logger, actor);
            return Result<Guid[]>.Fail(LegalAgreementAcceptanceErrors.RequiredDocumentUnavailable);
        }

        return Result<Guid[]>.Ok(current.Select(item => item.Id).ToArray());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Required legal agreement publication unavailable for {AgreementActor}")]
    private static partial void PublicationUnavailable(ILogger logger, LegalAgreementActorType agreementActor);

    private Error? Stage(Guid? accountId, Guid? requestId, LegalAgreementActorType actor,
        LegalAgreementAcceptanceSource source, IReadOnlyList<LegalAgreementAcceptanceInput> inputs)
    {
        var now = clock.UtcNow;
        // The server span or a generated ID avoids persisting caller-controlled correlation headers.
        var correlation = Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity
            ? activity.SpanId.ToString()
            : Guid.NewGuid().ToString("N");
        var evidence = new List<LegalAgreementAcceptance>(inputs.Count);
        foreach (var input in inputs)
        {
            var record = LegalAgreementAcceptance.Create(accountId, requestId, input.VersionId, actor, source,
                input.Language, now, correlation);
            if (record.IsFailure)
            {
                return record.Errors[0];
            }
            evidence.Add(record.Value);
        }

        store.Append(evidence);
        return null;
    }
}

internal static class LegalAgreementInputValidation
{
    public static Error? Check(IReadOnlyList<LegalAgreementAcceptanceInput?>? items, int minimum, int maximum)
    {
        if (items is null || items.Count < minimum || items.Count > maximum ||
            items.Any(item => item is null || item.VersionId == Guid.Empty) ||
            items.Select(item => item!.VersionId).Distinct().Count() != items.Count)
        {
            return LegalAgreementAcceptanceErrors.AcceptanceSetInvalid;
        }

        return items.Any(item => item!.Language is not ("ar" or "en"))
            ? LegalAgreementAcceptanceErrors.InvalidLanguage
            : null;
    }

    public static void Validate<T>(ValidationContext<T> context, IReadOnlyList<LegalAgreementAcceptanceInput?>? items,
        int minimum, int maximum)
    {
        if (Check(items, minimum, maximum) is { } error)
        {
            context.AddFailure(new FluentValidation.Results.ValidationFailure("Agreements", error.Message)
            {
                ErrorCode = error.Code
            });
        }
    }
}
