using MassTransit;
using Microsoft.Extensions.Logging;

namespace RentControl.ServiceDefaults;

public static class FaultLoggingExtensions
{
    public static void LogConsumeFault<TMessage>(
        this ILogger logger,
        ConsumeContext<Fault<TMessage>> context,
        string consumerName,
        Guid bookingId)
        where TMessage : class
    {
        var fault = context.Message;
        var exceptions = string.Join(
            " | ",
            fault.Exceptions.Select(exception => $"{exception.ExceptionType}: {exception.Message}"));

        logger.LogError(
            "Сообщение {MessageId} для {ConsumerName} исчерпало повторы и перемещено в error queue. " +
            "Бронь {BookingId}. Исключения: {Exceptions}",
            fault.FaultedMessageId,
            consumerName,
            bookingId,
            exceptions);
    }
}
