using System.Globalization;
using Microsoft.Extensions.Options;
using Npgsql;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TransitPulse.Infrastructure.Alerts;
using TransitPulse.Infrastructure.Database;

namespace TransitPulse.Worker.Alerts;

/// <summary>
/// Long-polling Telegram bot for subscription commands. Runs only when <see cref="TelegramOptions.BotToken"/> is set
/// (no public webhook URL required).
/// </summary>
internal sealed partial class TelegramBotService(
    IOptions<TelegramOptions> options,
    ITelegramBotClient bot,
    AlertSubscriptionStore subscriptions,
    NpgsqlDataSource dataSource,
    ILogger<TelegramBotService> logger) : BackgroundService
{
    private readonly string _token = options.Value.BotToken;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_token))
        {
            LogDisabled();
            return;
        }

        await SchemaMigrator.MigrateAsync(dataSource, stoppingToken);
        LogStarted();

        var offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var updates = await bot.GetUpdates(
                    offset,
                    timeout: 30,
                    allowedUpdates: [UpdateType.Message],
                    cancellationToken: stoppingToken);
                foreach (var update in updates)
                {
                    offset = update.Id + 1;
                    await HandleUpdateAsync(update, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPollFailed(ex.GetType().Name, ex.Message);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleUpdateAsync(Update update, CancellationToken cancellationToken)
    {
        if (update.Message is not { Text: { } text, Chat.Id: var chatId } message)
        {
            return;
        }

        var chat = chatId.ToString(CultureInfo.InvariantCulture);
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return;
        }

        var command = parts[0].Split('@', 2)[0].ToLowerInvariant();
        var reply = command switch
        {
            "/start" => HelpText(),
            "/help" => HelpText(),
            "/subscribe" => await SubscribeAsync(chat, parts, cancellationToken),
            "/list" => await ListAsync(chat, cancellationToken),
            "/unsubscribe" => await UnsubscribeAsync(chat, parts, cancellationToken),
            _ => "Unknown command. Try /help.",
        };

        await bot.SendMessage(message.Chat.Id, reply, cancellationToken: cancellationToken);
    }

    private async Task<string> SubscribeAsync(string chatId, string[] parts, CancellationToken cancellationToken)
    {
        // /subscribe <feed> <route> <stop|-> <days> <HH:mm-HH:mm> <thresholdSec>
        if (parts.Length != 7)
        {
            return "Usage: /subscribe <feed> <route> <stop|-> <days> <HH:mm-HH:mm> <thresholdSec>\n"
                + "Example: /subscribe hsl 55 - 1-5 07:00-09:00 180";
        }

        var feed = parts[1];
        var route = parts[2];
        var stop = parts[3] == "-" ? null : parts[3];
        if (!TryParseDays(parts[4], out var days))
        {
            return "Days must look like 1-5 or 1,2,3 (1=Mon … 7=Sun, UTC).";
        }

        if (!TryParseWindow(parts[5], out var start, out var end))
        {
            return "Window must look like 07:00-09:00 (UTC).";
        }

        if (!int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold)
            || threshold < 0)
        {
            return "Threshold must be a non-negative integer (seconds).";
        }

        var id = await subscriptions.UpsertAsync(chatId, feed, route, stop, days, start, end, threshold, cancellationToken);
        return $"Subscribed ({id:N}).";
    }

    private async Task<string> ListAsync(string chatId, CancellationToken cancellationToken)
    {
        var rows = await subscriptions.ListByChatAsync(chatId, cancellationToken);
        if (rows.Count == 0)
        {
            return "No subscriptions.";
        }

        return string.Join(
            "\n",
            rows.Select(r =>
            {
                var stop = r.StopId ?? "-";
                var days = string.Join(',', r.DaysOfWeek);
                return $"{r.Id:N} {r.FeedId} {r.RouteId} {stop} {days} "
                    + $"{r.WindowStartUtc:HH\\:mm}-{r.WindowEndUtc:HH\\:mm} ≥{r.DelayThresholdSec}s";
            }));
    }

    private async Task<string> UnsubscribeAsync(string chatId, string[] parts, CancellationToken cancellationToken)
    {
        if (parts.Length != 2 || !Guid.TryParse(parts[1], out var id))
        {
            return "Usage: /unsubscribe <subscription-id>";
        }

        return await subscriptions.DeleteAsync(id, chatId, cancellationToken)
            ? "Removed."
            : "Not found (or not yours).";
    }

    private static string HelpText() =>
        """
        TransitPulse alerts
        /subscribe <feed> <route> <stop|-> <days> <HH:mm-HH:mm> <thresholdSec>
        /list
        /unsubscribe <id>
        Days: 1=Mon … 7=Sun (UTC). Window and threshold are UTC / seconds.
        """;

    private static bool TryParseDays(string text, out int[] days)
    {
        days = [];
        if (text.Contains('-', StringComparison.Ordinal) && !text.Contains(',', StringComparison.Ordinal))
        {
            var ends = text.Split('-', 2, StringSplitOptions.TrimEntries);
            if (ends.Length != 2
                || !int.TryParse(ends[0], out var from)
                || !int.TryParse(ends[1], out var to)
                || from < 1
                || to > 7
                || from > to)
            {
                return false;
            }

            days = Enumerable.Range(from, to - from + 1).ToArray();
            return true;
        }

        var parsed = new List<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out var day) || day < 1 || day > 7)
            {
                return false;
            }

            parsed.Add(day);
        }

        if (parsed.Count == 0)
        {
            return false;
        }

        days = parsed.Distinct().OrderBy(d => d).ToArray();
        return true;
    }

    private static bool TryParseWindow(string text, out TimeOnly start, out TimeOnly end)
    {
        start = default;
        end = default;
        var parts = text.Split('-', 2, StringSplitOptions.TrimEntries);
        return parts.Length == 2
            && TimeOnly.TryParseExact(parts[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out start)
            && TimeOnly.TryParseExact(parts[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out end);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Telegram bot disabled (Telegram:BotToken empty)")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Telegram bot long polling started")]
    private partial void LogStarted();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram poll failed: {ErrorType}: {Reason}")]
    private partial void LogPollFailed(string errorType, string reason);
}
