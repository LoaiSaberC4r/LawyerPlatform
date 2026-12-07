using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Localization;

namespace LawyerPlatform.Api.Middleware;

internal sealed class BusinessExportPrivacyMiddleware(RequestDelegate next)
{
    private static readonly HashSet<string> Reports = new(StringComparer.OrdinalIgnoreCase)
    {
        "lawyers", "clients", "consultation-requests"
    };

    internal static bool IsExport(HttpContext context)
        => context.Items.ContainsKey(typeof(BusinessExportPrivacyMiddleware));

    public async Task InvokeAsync(HttpContext context)
    {
        var parts = context.Request.Path.Value?.Trim('/').Split('/');
        if (parts is not { Length: 5 } || !parts[0].Equals("api", StringComparison.OrdinalIgnoreCase) ||
            !parts[1].StartsWith("v", StringComparison.OrdinalIgnoreCase) ||
            !parts[2].Equals("admin", StringComparison.OrdinalIgnoreCase) || !Reports.Contains(parts[3]) ||
            !parts[4].Equals("export", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        // Preserve parsed parameters for MVC while keeping the raw URL out of downstream logs and telemetry.
        var query = context.Request.Query;
        context.Request.QueryString = QueryString.Empty;
        context.Features.Set<IQueryFeature>(new ExportQueryFeature(query));
        if (context.Features.Get<IHttpRequestFeature>() is { } request)
        {
            request.RawTarget = context.Request.PathBase + context.Request.Path;
        }

        var activity = Activity.Current;
        activity?.SetTag("url.query", null);
        activity?.SetTag("http.target", null);
        activity?.SetTag("http.url", null);
        activity?.SetTag("url.full", null);

        context.Response.Headers.CacheControl = "no-store, private";
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store, private";
            return Task.CompletedTask;
        });

        context.Items[typeof(BusinessExportPrivacyMiddleware)] = true;
        await next(context);
    }

    private sealed class ExportQueryFeature(IQueryCollection query) : IQueryFeature
    {
        public IQueryCollection Query { get; set; } = query;
    }
}

internal sealed class BusinessExportCultureMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Features.Get<IRequestCultureFeature>()?.Provider is not null)
        {
            await next(context);
            return;
        }

        // The application's default is Arabic. Exports default to English while honoring negotiated cultures.
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        var previousFeature = context.Features.Get<IRequestCultureFeature>();
        var english = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = english;
        CultureInfo.CurrentUICulture = english;
        context.Features.Set<IRequestCultureFeature>(new RequestCultureFeature(new RequestCulture(english), null));
        try
        {
            await next(context);
        }
        finally
        {
            context.Features.Set(previousFeature);
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}
