using BuildingBlock.Application.Abstraction.Encryption;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Common.Validation;
using LawyerPlatform.Application.Features.Auth.Common;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Application.Features.Administration;

internal static class AdministrationValidation
{
    public static IRuleBuilderOptions<T, TProperty> WithError<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule, Func<Error> error)
        => rule.WithErrorCode(error().Code).WithMessage((_, _) => error().Message);

    public static void ValidateVersion<T>(this IRuleBuilder<T, string> rule)
        => rule.Must(value => value?.Length <= 32 && RowVersionCodec.TryDecode(value, out var bytes) && bytes.Length == 8)
            .WithError(() => AccountErrors.InvalidRowVersion);

    public static void ValidateIds<T>(this IRuleBuilderInitial<T, Guid[]> rule, bool allowEmpty, Func<Error> required)
        => rule.Cascade(CascadeMode.Stop).NotNull().WithError(required)
            .Must(ids => allowEmpty || ids.Length > 0).WithError(required)
            .Must(ids => ids.Length <= 100 && Array.IndexOf(ids, Guid.Empty) < 0 && ids.Distinct().Count() == ids.Length)
            .WithError(() => AdministrationErrors.InvalidSelection);

    public static void ValidatePassword<T>(this IRuleBuilderInitial<T, string> rule, IPasswordService passwords, Func<Error> invalid)
        => rule.Cascade(CascadeMode.Stop).NotEmpty().WithError(invalid)
            .MaximumLength(1024).WithError(invalid).Must(passwords.IsStrongPassword).WithError(invalid);
}

internal sealed class AdministratorIdentityValidator : AbstractValidator<AdministratorIdentity>
{
    public AdministratorIdentityValidator()
    {
        RuleFor(item => item.FullName).Cascade(CascadeMode.Stop)
            .NotEmpty().WithError(() => AdministrationErrors.FullNameRequired)
            .MaximumLength(200).WithError(() => AccountErrors.FullNameTooLong);
        RuleFor(item => item.UserName).Cascade(CascadeMode.Stop)
            .NotEmpty().WithError(() => AccountErrors.UserNameRequired)
            .MinimumLength(UserNameRules.MinimumLength).WithError(() => AccountErrors.UserNameTooShort)
            .MaximumLength(UserNameRules.MaximumLength).WithError(() => AccountErrors.UserNameTooLong)
            .Must(UserNameRules.IsValid).WithError(() => AccountErrors.UserNameInvalid);
        RuleFor(item => item.Email).Cascade(CascadeMode.Stop)
            .NotEmpty().WithError(() => AccountErrors.EmailRequired)
            .MaximumLength(200).WithError(() => AccountErrors.EmailInvalid)
            .EmailAddress().WithError(() => AccountErrors.EmailInvalid);
        RuleFor(item => item.PhoneNumber).Cascade(CascadeMode.Stop)
            .NotEmpty().WithError(() => AccountErrors.PhoneNumberRequired)
            .EgyptianMobileNumber().WithErrorCode("Account.PhoneNumberInvalid").WithMessage((_, _) => ErrorMessage.PhoneNumberInvalid);
    }
}

internal sealed class AdministrativeRoleIdentityValidator : AbstractValidator<AdministrativeRoleIdentity>
{
    public AdministrativeRoleIdentityValidator()
    {
        RuleFor(item => item.NameAr).Cascade(CascadeMode.Stop)
            .NotEmpty().WithError(() => AdministrationErrors.RoleNameRequired)
            .MaximumLength(150).WithError(() => AdministrationErrors.RoleNameRequired);
        RuleFor(item => item.NameEn).Cascade(CascadeMode.Stop)
            .NotEmpty().WithError(() => AdministrationErrors.RoleNameRequired)
            .MaximumLength(150).WithError(() => AdministrationErrors.RoleNameRequired);
        RuleFor(item => item.DescriptionAr).MaximumLength(1000).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(item => item.DescriptionEn).MaximumLength(1000).WithError(() => AdministrationErrors.InvalidSelection);
    }
}

internal sealed class CreateAdministratorValidator : AbstractValidator<CreateAdministratorCommand>
{
    public CreateAdministratorValidator(IPasswordService passwords)
    {
        RuleFor(command => command.Identity).NotNull().SetValidator(new AdministratorIdentityValidator());
        RuleFor(command => command.InitialPassword).ValidatePassword(passwords, () => AccountErrors.PasswordInvalid);
        RuleFor(command => command.ConfirmPassword).Equal(command => command.InitialPassword)
            .WithErrorCode("PasswordReset.PasswordConfirmationMismatch").WithMessage((_, _) => ErrorMessage.PasswordConfirmationMismatch);
        RuleFor(command => command.RoleIds).ValidateIds(false, () => AdministrationErrors.ActiveRoleRequired);
    }
}

internal sealed class UpdateAdministratorValidator : AbstractValidator<UpdateAdministratorCommand>
{
    public UpdateAdministratorValidator()
    {
        RuleFor(command => command.Identity).NotNull().SetValidator(new AdministratorIdentityValidator());
        RuleFor(command => command.RowVersion).ValidateVersion();
    }
}

internal sealed class ReplaceAdministratorRolesValidator : AbstractValidator<ReplaceAdministratorRolesCommand>
{
    public ReplaceAdministratorRolesValidator()
    {
        RuleFor(command => command.RoleIds).ValidateIds(true, () => AdministrationErrors.InvalidSelection);
        RuleFor(command => command.RowVersion).ValidateVersion();
    }
}

internal sealed class ChangeAdministratorStatusValidator : AbstractValidator<ChangeAdministratorStatusCommand>
{
    public ChangeAdministratorStatusValidator()
    {
        RuleFor(command => command.Operation).IsInEnum().WithError(() => AccountErrors.InvalidStatusTransition);
        RuleFor(command => command.Reason).NotEmpty().WithErrorCode("Administration.ReasonRequired")
            .WithMessage((_, _) => Domain.Resources.ErrorMessage.AdministrationReasonRequired)
            .When(command => command.Operation is AdministratorStatusOperation.Deactivate or AdministratorStatusOperation.Suspend);
        RuleFor(command => command.Reason).MaximumLength(500).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(command => command.RowVersion).ValidateVersion();
    }
}

internal sealed class ResetAdministratorPasswordValidator : AbstractValidator<ResetAdministratorPasswordCommand>
{
    public ResetAdministratorPasswordValidator(IPasswordService passwords)
    {
        RuleFor(command => command.InitialPassword).ValidatePassword(passwords, () => AccountErrors.NewPasswordInvalid);
        RuleFor(command => command.ConfirmPassword).Equal(command => command.InitialPassword)
            .WithErrorCode("PasswordReset.PasswordConfirmationMismatch").WithMessage((_, _) => ErrorMessage.PasswordConfirmationMismatch);
        RuleFor(command => command.RowVersion).ValidateVersion();
    }
}

internal sealed class RevokeAdministratorSessionsValidator : AbstractValidator<RevokeAdministratorSessionsCommand>
{
    public RevokeAdministratorSessionsValidator()
    {
        RuleFor(command => command.Reason).MaximumLength(500).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(command => command.RowVersion).ValidateVersion();
    }
}

internal sealed class CreateAdministrativeRoleValidator : AbstractValidator<CreateAdministrativeRoleCommand>
{
    public CreateAdministrativeRoleValidator()
    {
        RuleFor(command => command.Identity).NotNull().SetValidator(new AdministrativeRoleIdentityValidator());
        RuleFor(command => command.PermissionIds).ValidateIds(false, () => AdministrationErrors.PermissionRequired);
    }
}

internal sealed class UpdateAdministrativeRoleValidator : AbstractValidator<UpdateAdministrativeRoleCommand>
{
    public UpdateAdministrativeRoleValidator()
    {
        RuleFor(command => command.Identity).NotNull().SetValidator(new AdministrativeRoleIdentityValidator());
        RuleFor(command => command.RowVersion).ValidateVersion();
    }
}

internal sealed class ReplaceAdministrativeRolePermissionsValidator : AbstractValidator<ReplaceAdministrativeRolePermissionsCommand>
{
    public ReplaceAdministrativeRolePermissionsValidator()
    {
        RuleFor(command => command.PermissionIds).ValidateIds(false, () => AdministrationErrors.PermissionRequired);
        RuleFor(command => command.RowVersion).ValidateVersion();
    }
}

internal sealed class ChangeAdministrativeRoleStatusValidator : AbstractValidator<ChangeAdministrativeRoleStatusCommand>
{
    public ChangeAdministrativeRoleStatusValidator()
        => RuleFor(command => command.RowVersion).ValidateVersion();
}

internal sealed class AdministratorFiltersValidator : AbstractValidator<AdministratorFilters>
{
    public AdministratorFiltersValidator()
    {
        RuleFor(filters => filters.PageNumber).GreaterThan(0).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(filters => filters.PageSize).InclusiveBetween(1, 100).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(filters => filters.SearchText).MaximumLength(200).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(filters => filters.Status).IsInEnum().WithError(() => AdministrationErrors.InvalidSelection);
    }
}

internal sealed class ListAdministratorsValidator : AbstractValidator<ListAdministratorsQuery>
{
    public ListAdministratorsValidator() => RuleFor(query => query.Filters).SetValidator(new AdministratorFiltersValidator());
}

internal sealed class ListAssignedAdministratorsValidator : AbstractValidator<ListAssignedAdministratorsQuery>
{
    public ListAssignedAdministratorsValidator() => RuleFor(query => query.Filters).SetValidator(new AdministratorFiltersValidator());
}

internal sealed class ListAdministrativeRolesValidator : AbstractValidator<ListAdministrativeRolesQuery>
{
    public ListAdministrativeRolesValidator()
    {
        RuleFor(query => query.Filters.PageNumber).GreaterThan(0).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters.PageSize).InclusiveBetween(1, 100).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters.SearchText).MaximumLength(150).WithError(() => AdministrationErrors.InvalidSelection);
    }
}

internal sealed class ListAdministrativeAuditValidator : AbstractValidator<ListAdministrativeAuditQuery>
{
    public ListAdministrativeAuditValidator()
    {
        RuleFor(query => query.Filters.PageNumber).GreaterThan(0).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters.PageSize).InclusiveBetween(1, 100).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters.ActorRole).IsInEnum().WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters.Action).MaximumLength(100).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters.EntityType).MaximumLength(80).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters.EntityId).MaximumLength(64).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(query => query.Filters).Must(filters => filters.FromUtc <= filters.ToUtc ||
            filters.FromUtc is null || filters.ToUtc is null).WithError(() => AdministrationErrors.InvalidSelection);
    }
}
