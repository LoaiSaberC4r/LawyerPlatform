using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.Contracts.Auth;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.Auth.ChangePassword;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Auth.Common;
using LawyerPlatform.Application.Features.Auth.PasswordChallenges;
using LawyerPlatform.Application.Features.Auth.ForgotPassword.RequestOtp;
using LawyerPlatform.Application.Features.Auth.ForgotPassword.ResetPassword;
using LawyerPlatform.Application.Features.Auth.ForgotPassword.VerifyOtp;
using LawyerPlatform.Application.Features.Auth.Login;
using LawyerPlatform.Application.Features.Auth.RegisterClient;
using LawyerPlatform.Application.Features.Auth.RegisterLawyer;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/auth")]
public sealed class AuthController(ISender sender) : ControllerBase
{
    [HttpPost("clients/register")]
    [LegalAgreementEndpoint(LegalAgreementOperation.ClientOrGuestSubmission)]
    [ProducesResponseType<RegisterClientResponse>(StatusCodes.Status201Created)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> RegisterClient(RegisterAccountRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RegisterClientCommand(
            request.FullName,
            request.UserName,
            request.Email,
            request.PhoneNumber,
            request.Password,
            LegalAgreementAcceptanceContract.Map(request.Agreements)), cancellationToken);

        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("lawyers/register")]
    [LegalAgreementEndpoint(LegalAgreementOperation.LawyerSubmission)]
    [ProducesResponseType<RegisterLawyerResponse>(StatusCodes.Status201Created)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> RegisterLawyer(RegisterAccountRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RegisterLawyerCommand(
            request.FullName,
            request.UserName,
            request.Email,
            request.PhoneNumber,
            request.Password,
            LegalAgreementAcceptanceContract.Map(request.Agreements)), cancellationToken);

        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("login")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(AuthTokenResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new LoginCommand(request.UserNameOrEmail, request.Password), cancellationToken);
        return result.ToIActionResult(cancellationToken);
    }

    [HttpPost("forgot-password/request-otp")]
    [AllowAnonymous]
    [EnableRateLimiting("password-recovery-request")]
    [ProducesResponseType(typeof(RequestPasswordResetOtpResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RequestPasswordResetOtp(
        RequestPasswordResetOtpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new RequestPasswordResetOtpCommand(request.Email),
            cancellationToken);

        return result.IsSuccess
            ? StatusCode(StatusCodes.Status202Accepted, result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("forgot-password/verify-otp")]
    [AllowAnonymous]
    [EnableRateLimiting("password-recovery-verify")]
    [ProducesResponseType(typeof(VerifyPasswordResetOtpResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> VerifyPasswordResetOtp(
        VerifyPasswordResetOtpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new VerifyPasswordResetOtpCommand(request.RequestId, request.Otp),
            cancellationToken);
        return result.ToIActionResult(cancellationToken);
    }

    [HttpPost("forgot-password/reset")]
    [AllowAnonymous]
    [EnableRateLimiting("password-recovery-reset")]
    [ProducesResponseType(typeof(ResetPasswordResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ResetPassword(
        ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new ResetPasswordCommand(
                request.RequestId,
                request.ResetToken,
                request.NewPassword,
                request.ConfirmPassword),
            cancellationToken);
        return result.ToIActionResult(cancellationToken);
    }

    [HttpPost("change-password")]
    [Authorize]
    [AllowPasswordChangeRequired]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(AuthTokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ChangePasswordCommand(request.CurrentPassword, request.NewPassword), cancellationToken);
        return result.ToIActionResult(cancellationToken);
    }

    [HttpGet("me")]
    [Authorize(Policy = "AdministrativeUser")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(CurrentAdministrativeUser), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
        => (await sender.Send(new GetCurrentAdministrativeUserQuery(), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost("change-password/request-otp")]
    [Authorize(Policy = "AdminOnly")]
    [AllowPasswordChangeRequired]
    [EnableRateLimiting("admin-otp-request")]
    [ProducesResponseType(typeof(RequestPasswordResetOtpResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RequestAdminPasswordOtp(RequestAdminPasswordOtpRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RequestAdminPasswordOtpCommand(request.CurrentPassword), cancellationToken);
        return result.IsSuccess ? Accepted(result.Value) : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("change-password/verify-otp")]
    [Authorize(Policy = "AdminOnly")]
    [AllowPasswordChangeRequired]
    [EnableRateLimiting("admin-otp-verify")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(VerifyAdminPasswordOtpResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> VerifyAdminPasswordOtp(VerifyPasswordResetOtpRequest request, CancellationToken cancellationToken)
        => (await sender.Send(new VerifyAdminPasswordOtpCommand(request.RequestId, request.Otp), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("change-password/confirm")]
    [Authorize(Policy = "AdminOnly")]
    [AllowPasswordChangeRequired]
    [EnableRateLimiting("admin-otp-confirm")]
    [ProducesResponseType(typeof(ConfirmAdminPasswordChangeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ConfirmAdminPasswordChange(ConfirmAdminPasswordChangeRequest request, CancellationToken cancellationToken)
        => (await sender.Send(new ConfirmAdminPasswordChangeCommand(request.RequestId, request.ChangeToken,
            request.NewPassword, request.ConfirmPassword), cancellationToken)).ToIActionResult(cancellationToken);
}
