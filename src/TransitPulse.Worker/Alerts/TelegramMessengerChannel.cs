using Telegram.Bot;
using TransitPulse.Domain;

namespace TransitPulse.Worker.Alerts;

/// <summary><see cref="IMessengerChannel"/> backed by Telegram Bot API <c>sendMessage</c>.</summary>
internal sealed class TelegramMessengerChannel(ITelegramBotClient bot) : IMessengerChannel
{
    /// <inheritdoc />
    public async Task SendAsync(MessengerMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!long.TryParse(message.Recipient, out var chatId))
        {
            throw new ArgumentException(
                $"Telegram recipient must be a numeric chat id, got '{message.Recipient}'.",
                nameof(message));
        }

        await bot.SendMessage(chatId, message.Body, cancellationToken: cancellationToken);
    }
}
