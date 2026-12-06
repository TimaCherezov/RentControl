using System.Net;
using System.Net.Http.Headers;
using Main.Model.Models;
using RentControl.E2ETests.Utils;
using Xunit;

namespace RentControl.E2ETests;

/// <summary>
/// Путь оплаты: Main создаёт бронь и публикует OrderCreated → Payments выставляет
/// счёт (InvoiceCreated) → Main отмечает бронь готовой к оплате → клиент получает
/// ссылку на оплату в Payments и оплачивается → PaymentSucceeded → Main
/// подтверждает бронь.
/// </summary>
[Collection(AppHostCollection.Name)]
public sealed class BookingPaymentFlowTests(AppHostFixture fixture)
{
    [Fact]
    public async Task Booking_BecomesConfirmedAfterFakePay()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var clientToken = await TestUsers.RegisterAndGetAccessTokenAsync(fixture.MainApi, cancellationToken);
        var adminToken = await fixture.GetAdminAccessTokenAsync(cancellationToken);
        var catalog = await TestCatalogCreator.CreateAsync(fixture.MainApi, adminToken, cancellationToken);

        var booking = await TestBookings.CreateAsync(fixture.MainApi, clientToken, catalog, cancellationToken);
        var bookingId = booking.GetProperty("id").GetGuid();

        Assert.True(
            (int)BookingStatusEnum.Pending == booking.GetProperty("bookingStatus").GetInt32(),
            "Только что созданная бронь должна быть в статусе Pending");
        Assert.False(
            booking.GetProperty("isInvoiceCreated").GetBoolean(),
            "Только что созданная бронь не должна иметь счёта");
        Assert.True(
            booking.GetProperty("depositAmount").GetDecimal() > 0,
            "У брони должен быть положительный депозит для выставления счёта");

        var readyBooking = await TestBookings.WaitForInvoiceCreatedAsync(fixture.MainApi, clientToken, bookingId);
        Assert.True(
            readyBooking.GetProperty("isInvoiceCreated").GetBoolean(),
            $"Payments не выставил счёт по брони {bookingId}: isInvoiceCreated не стал true");

        var paymentUrl = await TestPayments.GetPaymentUrlAsync(
            fixture.PaymentsApi, clientToken, bookingId, cancellationToken);
        Assert.Matches(
            @"^/fake-pay/[0-9a-f-]{36}$",
            paymentUrl);

        var paid = await TestPayments.FakePayAsync(fixture.PaymentsApi, paymentUrl, cancellationToken);
        Assert.True(
            "Paid" == paid.GetProperty("status").GetString(),
            "Оплата счёта не прошла");
        Assert.True(
            bookingId == paid.GetProperty("bookingId").GetGuid(),
            "Счёт оплачен не по той брони");

        var confirmedBooking = await TestBookings.WaitForStatusAsync(
            fixture.MainApi, clientToken, bookingId, BookingStatusEnum.Confirmed,
            $"Main не подтвердил бронь {bookingId} после оплаты счёта");
        Assert.True(
            (int)BookingStatusEnum.Confirmed == confirmedBooking.GetProperty("bookingStatus").GetInt32(),
            $"Бронь {bookingId} должна быть подтверждена после оплаты");
    }

    [Fact]
    public async Task Booking_RepeatedPaymentsAreRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var clientToken = await TestUsers.RegisterAndGetAccessTokenAsync(fixture.MainApi, cancellationToken);
        var adminToken = await fixture.GetAdminAccessTokenAsync(cancellationToken);
        var catalog = await TestCatalogCreator.CreateAsync(fixture.MainApi, adminToken, cancellationToken);

        var booking = await TestBookings.CreateAsync(fixture.MainApi, clientToken, catalog, cancellationToken);
        var bookingId = booking.GetProperty("id").GetGuid();

        await TestBookings.WaitForInvoiceCreatedAsync(fixture.MainApi, clientToken, bookingId);

        var paymentUrl = await TestPayments.GetPaymentUrlAsync(
            fixture.PaymentsApi, clientToken, bookingId, cancellationToken);
        var paid = await TestPayments.FakePayAsync(fixture.PaymentsApi, paymentUrl, cancellationToken);
        Assert.True(
            bookingId == paid.GetProperty("bookingId").GetGuid(),
            "Счёт оплачен не по той брони");

        using var repeatedPayRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/invoices/by-booking/{bookingId}/pay");
        repeatedPayRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clientToken);

        using var repeatedPay = await fixture.PaymentsApi.SendAsync(repeatedPayRequest, cancellationToken);
        Assert.True(
            HttpStatusCode.Conflict == repeatedPay.StatusCode,
            $"Повторный запрос ссылки на оплату оплаченного счёта должен вернуть 409, пришло {(int)repeatedPay.StatusCode}");

        var invoiceId = paymentUrl["/fake-pay/".Length..];
        using var repeatedFakePay = await fixture.PaymentsApi.GetAsync(
            $"api/invoices/fake-pay/{invoiceId}",
            cancellationToken);
        Assert.True(
            HttpStatusCode.Conflict == repeatedFakePay.StatusCode,
            $"Повторная оплата уже оплаченного счёта должна вернуть 409, пришло {(int)repeatedFakePay.StatusCode}");

        var confirmedBooking = await TestBookings.WaitForStatusAsync(
            fixture.MainApi, clientToken, bookingId, BookingStatusEnum.Confirmed,
            $"Main не подтвердил бронь {bookingId} после оплаты счёта");
        Assert.True(
            (int)BookingStatusEnum.Confirmed == confirmedBooking.GetProperty("bookingStatus").GetInt32(),
            $"Повторные оплаты не должны менять статус брони {bookingId}");
    }

    [Fact]
    public async Task Pay_ReturnsNotFoundForBookingWithoutInvoice()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var clientToken = await TestUsers.RegisterAndGetAccessTokenAsync(fixture.MainApi, cancellationToken);
        var unknownBookingId = Guid.NewGuid();

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/invoices/by-booking/{unknownBookingId}/pay");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clientToken);

        using var response = await fixture.PaymentsApi.SendAsync(request, cancellationToken);
        Assert.True(
            HttpStatusCode.NotFound == response.StatusCode,
            $"Payments должен вернуть 404 для брони {unknownBookingId} без счёта, пришло {(int)response.StatusCode}");
    }
}
