using LawyerPlatform.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LawyerPlatform.Infrastructure.Media;

internal sealed partial class FileCleanupBackgroundService(IServiceScopeFactory scopes, IOptions<FileCleanupOptions> options,
    ILogger<FileCleanupBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        while (settings.Enabled && !stoppingToken.IsCancellationRequested)
        {
            var processed = 0;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                processed = await scope.ServiceProvider.GetRequiredService<FileCleanupProcessor>().ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                CycleFailed(logger, ex.GetType().Name);
            }

            await Task.Delay(processed == settings.BatchSize ? TimeSpan.FromMilliseconds(250) :
                TimeSpan.FromSeconds(settings.PollingIntervalSeconds), stoppingToken);
        }
    }

    [LoggerMessage(4362, LogLevel.Error, "File cleanup cycle failed with {ExceptionType}.")]
    private static partial void CycleFailed(ILogger logger, string exceptionType);
}
