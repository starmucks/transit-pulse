using Microsoft.Extensions.Options;
using Npgsql;
using TransitPulse.Infrastructure.Database;

namespace TransitPulse.Worker.Alerts;

/// <summary>Background poll of <c>alert_outbox</c> → Redis dedup → <c>IMessengerChannel</c> (stage 5.4 / C4).</summary>
internal sealed partial class AlertDispatchService(
    IOptions<AlertDispatchOptions> options,
    NpgsqlDataSource dataSource,
    AlertDispatcher dispatcher,
    TimeProvider timeProvider,
    ILogger<AlertDispatchService> logger) : BackgroundService
{
    private readonly AlertDispatchOptions _options = options.Value;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var applied = await SchemaMigrator.MigrateAsync(dataSource, stoppingToken);
        LogMigrated(applied.Count == 0 ? "none" : string.Join(", ", applied));

        using var timer = new PeriodicTimer(_options.Interval, timeProvider);
        await TickAsync(stoppingToken);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await TickAsync(stoppingToken);
        }
    }

    private async Task TickAsync(CancellationToken stoppingToken)
    {
        try
        {
            var processed = await dispatcher.DispatchDueAsync(stoppingToken);
            if (processed > 0)
            {
                LogDispatched(processed);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogTickFailed(ex.GetType().Name, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema migrations applied: {Applied}")]
    private partial void LogMigrated(string applied);

    [LoggerMessage(Level = LogLevel.Information, Message = "Alert dispatch tick processed {Count} due row(s)")]
    private partial void LogDispatched(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert dispatch tick failed: {ErrorType}: {Reason}")]
    private partial void LogTickFailed(string errorType, string reason);
}
