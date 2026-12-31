using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Threading.RateLimiting;
using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Api.Bootstrap;
using BuildingBlock.Api.Logging;
using BuildingBlock.Api.OpenApi;
using BuildingBlock.Api.ProblemDetails;
using BuildingBlock.Api.Security;
using BuildingBlock.Domain.Results;
using BuildingBlock.Infrastructure.Bootstrap;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.Configuration;
using LawyerPlatform.Api.Errors;
using LawyerPlatform.Api.Middleware;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Resources;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Options;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

const string SyncCatalogArgument = "--sync-permission-catalog";
var syncCatalog = args.Contains(SyncCatalogArgument, StringComparer.Ordinal);
var hostArgs = args.Where(argument => !string.Equals(argument, SyncCatalogArgument, StringComparison.Ordinal)).ToArray();
EnvironmentFileLoader.LoadIfDevelopment(hostArgs);
JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

var builder = WebApplication.CreateBuilder(hostArgs);

builder.AddBuildingBlockSerilog("LawyerPlatform.Api");

builder.Services
    .AddControllers()
    .AddApplicationPart(typeof(BuildingBlock.Api.ProblemDetailsMappingMvc).Assembly);

builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    options.OperationFilter<ParameterDescriptionOperationFilter>();
    options.SchemaFilter<ConsultationTypeSchemaFilter>();
});

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = false;
    options.ReportApiVersions = true;

    options.ApiVersionReader =
        new UrlSegmentApiVersionReader();
})
.AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

builder.Services.AddBuildingBlockSwagger(options =>
{
    options.ApiTitle = "LawyerPlatform API";
});

builder.Services.AddSwaggerGen(options =>
{
    options.OperationFilter<AdministrationOperationFilter>();
    options.OperationFilter<SocialMediaOperationFilter>();
    options.SchemaFilter<SocialMediaSchemaFilter>();
    options.OperationFilter<AboutUsOperationFilter>();
    options.SchemaFilter<AboutUsSchemaFilter>();
    options.OperationFilter<LegalDocumentsOperationFilter>();
    options.OperationFilter<LegalAgreementOperationFilter>();
    options.SchemaFilter<LegalAgreementSchemaFilter>();
    options.SchemaFilter<LegalDocumentsSchemaFilter>();
});

builder.Services.PostConfigure<LogRedactionOptions>(options =>
    options.SensitivePropertyNames = [.. options.SensitivePropertyNames, "ManagementToken", "Otp", "OtpHash", "Comment", "ModerationReason", "Reason", "ReviewerIdentity"]);
builder.Services.AddBuildingBlockLocalization(builder.Configuration);
builder.Services.AddBuildingBlockProblemDetails();
builder.Services.Replace(
    ServiceDescriptor.Singleton<IProblemDetailsMapper, LawyerPlatformProblemDetailsMapper>());
builder.Services.AddBuildingBlockCurrentUser();
builder.Services.AddBuildingBlockTokenReader(builder.Configuration);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer()
    .AddJwtBearer(LawyerPlatformClaimTypes.Management, _ => { });

ConfigureBearer(JwtBearerDefaults.AuthenticationScheme, management: false);
ConfigureBearer(LawyerPlatformClaimTypes.Management, management: true);

void ConfigureBearer(string scheme, bool management)
{
    builder.Services.AddOptions<JwtBearerOptions>(scheme)
        .Configure<IOptions<JwtOptions>>((options, jwtOptionsAccessor) =>
        {
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            var jwtOptions = jwtOptionsAccessor.Value;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,

                ValidIssuer = jwtOptions.Issuer,
                ValidAudience = management ? jwtOptions.ManagementAudience : jwtOptions.Audience,

                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(jwtOptions.Key)),

                ClockSkew = management ? TimeSpan.Zero : TimeSpan.FromMinutes(1),

                NameClaimType = LawyerPlatformClaimTypes.PreferredUserName,
                RoleClaimType = LawyerPlatformClaimTypes.Role
            };

            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var subjectValue = context.Principal?
                        .FindFirst(LawyerPlatformClaimTypes.Subject)?.Value;
                    var credentialVersionValue = context.Principal?
                        .FindFirst(LawyerPlatformClaimTypes.CredentialVersion)?.Value;
                    if (!Guid.TryParse(subjectValue, out var userAccountId) ||
                        userAccountId == Guid.Empty ||
                        !int.TryParse(
                            credentialVersionValue,
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out var credentialVersion) ||
                        credentialVersion <= 0)
                    {
                        context.Fail("Invalid access token.");
                        return;
                    }

                    var stateReader = context.HttpContext.RequestServices
                        .GetRequiredService<IUserAuthenticationStateReader>();
                    var state = await stateReader.ReadAsync(
                        userAccountId,
                        context.HttpContext.RequestAborted);
                    var purpose = context.Principal?.FindFirst(LawyerPlatformClaimTypes.Purpose)?.Value;
                    var roleClaim = management ? LawyerPlatformClaimTypes.AccountKind : LawyerPlatformClaimTypes.Role;
                    if (state is null ||
                        purpose != (management ? LawyerPlatformClaimTypes.Management : null) ||
                        state.Status != (management ? AccountStatus.Inactive : AccountStatus.Active) ||
                        management && (!AccountLifecyclePolicy.IsOwnerRole(state.Role) || state.IsFirstLogin ||
                            context.Principal?.HasClaim(c => c.Type == LawyerPlatformClaimTypes.Role) == true) ||
                        state.CredentialVersion != credentialVersion ||
                        !string.Equals(context.Principal?.FindFirst(roleClaim)?.Value,
                            state.Role.ToString(), StringComparison.Ordinal) ||
                        (state.Role == AccountRole.Admin && state.IsFirstLogin &&
                         !string.Equals(context.Principal?.FindFirst(LawyerPlatformClaimTypes.PasswordChangeRequired)?.Value,
                             "true", StringComparison.OrdinalIgnoreCase)))
                    {
                        context.Fail("Invalid access token.");
                    }
                }
            };
        });
}

builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("BuildingBlockDiagnostics", policy =>
        policy.RequireAuthenticatedUser().RequireAssertion(context => !context.User.IsInRole(nameof(AccountRole.Admin))));

    options.AddPolicy("SuperAdminOnly", policy =>
        policy.RequireRole(AccountRole.SuperAdmin.ToString()));

    options.AddPolicy("AdministrativeUser", policy =>
        policy.RequireRole(nameof(AccountRole.SuperAdmin), nameof(AccountRole.Admin)));

    options.AddPolicy("AdminOnly", policy => policy.RequireRole(nameof(AccountRole.Admin)));

    options.AddPolicy("LawyerOnly", policy =>
        policy.RequireRole(AccountRole.Lawyer.ToString()));

    options.AddPolicy("AccountOwner", policy =>
        policy.RequireRole(nameof(AccountRole.Client), nameof(AccountRole.Lawyer)));

    options.AddPolicy("ManagementOnly", policy => policy
        .AddAuthenticationSchemes(LawyerPlatformClaimTypes.Management)
        .RequireAuthenticatedUser().RequireClaim(LawyerPlatformClaimTypes.Purpose, LawyerPlatformClaimTypes.Management));

    options.AddPolicy("LifecycleStatus", policy => policy
        .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, LawyerPlatformClaimTypes.Management)
        .RequireAuthenticatedUser().RequireAssertion(context =>
            context.User.IsInRole(nameof(AccountRole.Client)) || context.User.IsInRole(nameof(AccountRole.Lawyer)) ||
            context.User.HasClaim(LawyerPlatformClaimTypes.Purpose, LawyerPlatformClaimTypes.Management)));

    options.AddPolicy("LegalAgreementAccount", policy =>
        policy.RequireRole(nameof(AccountRole.Client), nameof(AccountRole.Lawyer)));

    options.AddPolicy("ClientOnly", policy =>
        policy.RequireRole(AccountRole.Client.ToString()));
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        context.Request.Path.StartsWithSegments("/api/v1/auth/change-password", out var remaining) && remaining.HasValue
            ? RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => AdminOtpLimit(60))
            : RateLimitPartition.GetNoLimiter("other"));
    var deletionWindow = TimeSpan.FromMinutes(builder.Configuration.GetValue("PasswordReset:DeletionRateWindowMinutes", 15));
    options.AddPolicy("review-write", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(LawyerPlatformClaimTypes.Subject)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("deletion-request", context => DeletionPartition(context, 5, deletionWindow));
    options.AddPolicy("deletion-confirm", context => DeletionPartition(context, 30, deletionWindow));
    options.AddPolicy("admin-otp-request", context => AdminOtpPartition(context, 8));
    options.AddPolicy("admin-otp-verify", context => AdminOtpPartition(context, 30));
    options.AddPolicy("admin-otp-confirm", context => AdminOtpPartition(context, 10));

    options.AddFixedWindowLimiter("auth", limiter =>
    {
        limiter.PermitLimit = 20;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });

    options.AddPolicy("password-recovery-request", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            }));

    options.AddPolicy("password-recovery-verify", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            }));

    options.AddPolicy("password-recovery-reset", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            }));

    options.AddFixedWindowLimiter("consultation-guest", limiter =>
    {
        limiter.PermitLimit = 20;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });

    options.AddFixedWindowLimiter("consultation-track", limiter =>
    {
        limiter.PermitLimit = 20;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });

    options.OnRejected = async (context, cancellationToken) =>
    {
        cancellationToken.ThrowIfCancellationRequested();

        var isConsultationRequest =
            context.HttpContext.Request.Path.StartsWithSegments(
                "/api/v1/public/consultation-requests",
                StringComparison.OrdinalIgnoreCase);

        var isPasswordRecoveryRequest =
            context.HttpContext.Request.Path.StartsWithSegments(
                "/api/v1/auth/forgot-password",
                StringComparison.OrdinalIgnoreCase) ||
            context.HttpContext.Request.Path.StartsWithSegments("/api/v1/auth/change-password", out var remaining) &&
            remaining.HasValue;

        var isContactInquiry =
            context.HttpContext.Request.Path.StartsWithSegments(
                "/api/v1/public/contact-us",
                StringComparison.OrdinalIgnoreCase);

        var retryAfter = context.Lease.TryGetMetadata(
            MetadataName.RetryAfter,
            out TimeSpan retryAfterMetadata)
            ? retryAfterMetadata
            : TimeSpan.FromMinutes(15);

        var error = context.HttpContext.Request.Path.StartsWithSegments("/api/v1/client")
            ? Error.RateLimit("Review.RateLimitExceeded", ErrorMessage.TooManyRequests, retryAfter)
            : context.HttpContext.Request.Path.StartsWithSegments("/api/v1/account/hard-delete")
            ? Error.RateLimit("AccountDeletion.RateLimitExceeded", ErrorMessage.TooManyRequests, retryAfter)
            : isPasswordRecoveryRequest
            ? PasswordResetErrors.RateLimitExceeded(retryAfter)
            : isContactInquiry
                ? Error.RateLimit(
                    "ContactInquiry.RateLimitExceeded",
                    ErrorMessage.ContactInquiryRateLimitExceeded,
                    TimeSpan.FromMinutes(1))
                : isConsultationRequest
                ? Error.RateLimit(
                    "ConsultationRequest.RateLimitExceeded",
                    ErrorMessage.ConsultationRateLimitExceeded,
                    TimeSpan.FromMinutes(1))
                : Error.RateLimit(
                    "Auth.RateLimitExceeded",
                    ErrorMessage.AuthenticationRateLimitExceeded,
                    TimeSpan.FromMinutes(1));

        await new[] { error }
            .ToProblem(context.HttpContext)
            .ExecuteAsync(context.HttpContext);
    };
});

builder.Services
    .AddHealthChecks()
    .AddDbContextCheck<LawyerPlatformDbContext>();

builder.Services.AddLawyerPlatformCors(builder.Configuration);
builder.Services.AddLawyerPlatformApplication();
builder.Services.AddLawyerPlatformInfrastructure(builder.Configuration);

var app = builder.Build();

if (syncCatalog)
{
    try
    {
        await app.Services.SynchronizePermissionCatalogAsync(CancellationToken.None);
    }
    finally
    {
        await app.DisposeAsync();
    }

    return;
}

app.UseMiddleware<BusinessExportPrivacyMiddleware>();
app.UseWhen(BusinessExportPrivacyMiddleware.IsExport, export =>
{
    export.UseBuildingBlockLocalization();
    export.UseMiddleware<BusinessExportCultureMiddleware>();
});
app.UseBuildingBlockSerilog();

app.UseWhen(context => !BusinessExportPrivacyMiddleware.IsExport(context),
    nonExport =>
    {
        nonExport.UseHttpsRedirection();
        nonExport.UseBuildingBlockLocalization();
    });

var profileImagesOptions = app.Services
    .GetRequiredService<IOptions<ProfileImagesOptions>>()
    .Value;
var mediaStorageRoot = app.Services.GetLawyerPlatformMediaStorageRoot();
var privateImages = Path.Combine(mediaStorageRoot, "about-us");
var relativeImages = Path.GetRelativePath(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), privateImages);
if (!Path.IsPathRooted(relativeImages) && relativeImages != ".." &&
    !relativeImages.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
    throw new InvalidOperationException("About Us media must be outside the public web root.");
Directory.CreateDirectory(mediaStorageRoot);
var profileImagesFileProvider = new PhysicalFileProvider(mediaStorageRoot);
app.Lifetime.ApplicationStopped.Register(profileImagesFileProvider.Dispose);

app.Map(profileImagesOptions.PublicPathBase, profileImageFiles =>
{
    profileImageFiles.Use(async (context, next) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ProfileImageStaticPathPolicy.CanServeAsync(context.Request.Path.Value,
                context.RequestServices.GetRequiredService<LawyerPlatformDbContext>(), context.RequestAborted))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(context);
    });
    profileImageFiles.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = profileImagesFileProvider
    });
    profileImageFiles.Run(context =>
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    });
});

// Serve Angular index.html automatically for "/".
app.UseDefaultFiles();

// Serve Angular JavaScript, CSS, images and assets from wwwroot.
app.UseStaticFiles();

app.UseRouting();
app.UseMiddleware<PrivateLawyerDocumentResponseMiddleware>();
app.UseWhen(context => context.GetEndpoint()?.Metadata.GetMetadata<AboutUsEndpointAttribute>() is not null,
    about => about.UseMiddleware<BusinessExportCultureMiddleware>());
app.UseMiddleware<LegalDocumentsResponseMiddleware>();

app.UseCors(CorsPolicyNames.Default);

app.UseAuthentication();

app.UseRateLimiter();

app.UseMiddleware<PasswordChangeRequiredMiddleware>();

app.UseAuthorization();

app.UseSwagger(options =>
{
    options.RouteTemplate =
        "swagger/{documentName}/swagger.json";
});

app.UseSwaggerUI(options =>
{
    options.RoutePrefix = "swagger";

    options.SwaggerEndpoint(
        "./v1/swagger.json",
        "LawyerPlatform API v1");
});

app.MapControllers();

app.MapHealthChecks("/health")
    .WithMetadata(new AllowPasswordChangeRequiredAttribute());

app.MapBuildingBlockLoggingDiagnostics();

// Angular SPA fallback.
// API, Swagger, Health and internal routes must never fall back to index.html.
app.MapFallback(async context =>
{
    var path = context.Request.Path;

    var isBackendPath =
        path.StartsWithSegments(
            "/api",
            StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments(
            "/swagger",
            StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments(
            "/health",
            StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments(
            "/internal",
            StringComparison.OrdinalIgnoreCase);

    if (isBackendPath)
    {
        context.Response.StatusCode =
            StatusCodes.Status404NotFound;

        return;
    }

    var fallbackWebRootPath =
        app.Environment.WebRootPath ??
        Path.Combine(
            app.Environment.ContentRootPath,
            "wwwroot");

    var indexFilePath =
        Path.Combine(
            fallbackWebRootPath,
            "index.html");

    if (!File.Exists(indexFilePath))
    {
        context.Response.StatusCode =
            StatusCodes.Status404NotFound;

        return;
    }

    context.Response.ContentType =
        "text/html; charset=utf-8";

    await context.Response.SendFileAsync(
        indexFilePath,
        context.RequestAborted);
})
.WithMetadata(new AllowPasswordChangeRequiredAttribute());

app.Run();

static RateLimitPartition<string> DeletionPartition(HttpContext context, int permits, TimeSpan window) =>
    RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0, AutoReplenishment = true });

static RateLimitPartition<string> AdminOtpPartition(HttpContext context, int permitLimit)
    => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(LawyerPlatformClaimTypes.Subject)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => AdminOtpLimit(permitLimit));

static FixedWindowRateLimiterOptions AdminOtpLimit(int permitLimit) => new()
{
    PermitLimit = permitLimit,
    Window = TimeSpan.FromMinutes(15),
    QueueLimit = 0,
    AutoReplenishment = true
};

public partial class Program
{
}
