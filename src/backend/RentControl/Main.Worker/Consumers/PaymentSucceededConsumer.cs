using Main.Model.Models;
using Main.Model.UnitOfWork;
using MassTransit;
using RentControl.Common.IntegrationEvents;

namespace Main.Worker.Consumers;

public class PaymentSucceededConsumer(
    IMainUnitOfWork uow,
    ILogger<PaymentSucceededConsumer> logger) : IConsumer<PaymentSucceeded>
{
    public async Task Consume(ConsumeContext<PaymentSucceeded> context)
    {
        var message = context.Message;
        var ct = context.CancellationToken;

        var booking = await uow.Bookings.GetByIdAsync(message.BookingId, ct)
            ?? throw new InvalidOperationException(
                $"Бронь {message.BookingId} не найдена — PaymentSucceeded не может быть обработан");

        if (booking.BookingStatus == BookingStatusEnum.Confirmed)
        {
            logger.LogDebug(
                "Бронь {BookingId} уже подтверждена, PaymentSucceeded пропущен",
                message.BookingId);
            return;
        }

        if (booking.BookingStatus != BookingStatusEnum.Pending)
        {
            logger.LogWarning(
                "Бронь {BookingId} в статусе {BookingStatus} не может быть подтверждена через PaymentSucceeded, сообщение пропущено",
                message.BookingId,
                booking.BookingStatus);
            return;
        }

        booking.BookingStatus = BookingStatusEnum.Confirmed;
        booking.StatusChangedAt = DateTimeOffset.UtcNow;
        await uow.SaveChangesAsync(ct);
        await context.Publish(
            new OrderChanged(
                booking.Id,
                booking.UserId,
                booking.BookingStatus.ToString()),
            ct);

        logger.LogInformation("Бронь {BookingId} подтверждена: счёт оплачен", booking.Id);
    }
}
