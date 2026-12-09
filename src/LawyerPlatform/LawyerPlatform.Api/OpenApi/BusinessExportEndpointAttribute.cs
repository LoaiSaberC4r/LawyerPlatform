using System.Globalization;
using System.Reflection;
using BuildingBlock.Api;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.BusinessExports;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LawyerPlatform.Api.OpenApi;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class BusinessExportEndpointAttribute(Type filterType) : Attribute, IResourceFilter
{
    public const string ExcelFileName = "X-Excel-File-Name";
    public const string ExcelSize = "X-Excel-Size";
    public const string CsvFileName = "X-Csv-File-Name";
    public const string CsvSize = "X-Csv-Size";
    private readonly PropertyInfo[] _properties = filterType.GetProperties();

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var query = context.HttpContext.Request.Query;
        foreach (var property in _properties)
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var isArray = type.IsArray;
            var elementType = type.GetElementType() ?? type;
            // Only repeated query keys are accepted for arrays. MVC also accepts index syntax by default.
            if (isArray && query.Keys.Any(key => key.StartsWith(property.Name + "[", StringComparison.OrdinalIgnoreCase)))
            {
                Reject(context, BusinessExportErrors.InvalidFilter);
                return;
            }

            if (!query.TryGetValue(property.Name, out var values))
            {
                continue;
            }

            if (property.Name == nameof(BusinessExportFilters.Format))
            {
                if (values.Count != 1 || values[0] is not { } format ||
                    !(format.Equals("xlsx", StringComparison.OrdinalIgnoreCase) || format.Equals("csv", StringComparison.OrdinalIgnoreCase)))
                {
                    Reject(context, BusinessExportErrors.InvalidFormat);
                    return;
                }

                continue;
            }

            if ((!isArray && values.Count != 1) || (isArray && values.Count > 100) ||
                values.Any(value => !ValidToken(elementType, value)))
            {
                Reject(context, BusinessExportErrors.InvalidFilter);
                return;
            }
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }

    private static bool ValidToken(Type type, string? value)
    {
        if (type == typeof(string))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (type == typeof(DateOnly))
        {
            return DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        }

        return !type.IsEnum ||
            Enum.GetNames(type).Contains(value, StringComparer.OrdinalIgnoreCase) ||
            (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) &&
             Enum.IsDefined(type, number));
    }

    private static void Reject(ResourceExecutingContext context, Error error)
        => context.Result = Result<BusinessExportFile>.Fail(error).ToIActionResult(context.HttpContext.RequestAborted);

    public static IActionResult Download(ControllerBase controller, Result<BusinessExportFile> result, CancellationToken cancellationToken)
    {
        if (result.IsFailure)
        {
            return result.ToIActionResult(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var file = result.Value;
        var excel = file.Format == BusinessExportFormat.Xlsx;
        controller.Response.Headers[excel ? ExcelFileName : CsvFileName] = file.FileName;
        controller.Response.Headers[excel ? ExcelSize : CsvSize] = file.Content.Length.ToString(CultureInfo.InvariantCulture);
        return controller.File(file.Content, file.ContentType, file.FileName);
    }
}
