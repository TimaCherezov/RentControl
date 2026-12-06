using Main.Model.Models;
using RentControl.E2ETests.Utils;
using Xunit;

namespace RentControl.E2ETests;

/// <summary>
/// Проверка сквозной трассировки:
/// экспорт спанов из всех сервисов, сохранение единого Trace ID через RabbitMQ/Outbox
/// и наличие спанов Npgsql для работы с БД.
/// </summary>
[Collection(TracingAppHostCollection.Name)]
[Trait("Category", "Tracing")]
public sealed class TracingTests(TracingAppHostFixture fixture)
{
    [Fact]
    public async Task BookingAndPaymentFlow_ProducesConnectedTracesInJaeger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var clientToken = await TestUsers.RegisterAndGetAccessTokenAsync(fixture.MainApi, cancellationToken);
        var adminToken = await fixture.GetAdminAccessTokenAsync(cancellationToken);
        var catalog = await TestCatalogCreator.CreateAsync(fixture.MainApi, adminToken, cancellationToken);

        // Сценарий с созданием бронирования
        var bookingStart = DateTimeOffset.UtcNow.AddSeconds(-1);
        var booking = await TestBookings.CreateAsync(fixture.MainApi, clientToken, catalog, cancellationToken);
        var bookingId = booking.GetProperty("id").GetGuid();

        await TestBookings.WaitForInvoiceCreatedAsync(fixture.MainApi, clientToken, bookingId);

        (string ServiceName, string DbName)[] bookingDbCalls =
        [
            ("Main.Api", "maindb"),
            ("Payments.Api", "paymentsdb"),
            ("Main.Worker", "maindb")
        ];
        (string ServiceName, string OperationName)[] bookingOperations =
        [
            ("Payments.Api", "OrderCreated process"),
            ("Main.Worker", "InvoiceCreated process"),
            ("Realtime.Api", "OrderChanged process")
        ];

        await JaegerTraceClient.WaitForTraceAsync(
            fixture.JaegerApi,
            rootService: "Main.Api",
            operationName: "POST api/Bookings",
            minStartTime: bookingStart,
            expectedServices: ["Main.Api", "Payments.Api", "Main.Worker", "Realtime.Api"],
            failureDescription: $"В Jaeger не появился полный сквозной трейс создания брони {bookingId} по всем 4 сервисам",
            predicate: trace => HasCreatedBookingSpan(trace) && HasExpectedSpans(trace, bookingDbCalls, bookingOperations));

        // Сценарий с фейк-оплатой счёта
        var paymentUrl = await TestPayments.GetPaymentUrlAsync(
            fixture.PaymentsApi, clientToken, bookingId, cancellationToken);
        var invoiceId = paymentUrl.Split('/', StringSplitOptions.RemoveEmptyEntries).Last();

        var payStart = DateTimeOffset.UtcNow.AddSeconds(-1);
        await TestPayments.FakePayAsync(fixture.PaymentsApi, paymentUrl, cancellationToken);

        await TestBookings.WaitForStatusAsync(
            fixture.MainApi, clientToken, bookingId, BookingStatusEnum.Confirmed,
            $"Main не подтвердил бронь {bookingId} после оплаты");

        (string ServiceName, string DbName)[] paymentDbCalls =
        [
            ("Payments.Api", "paymentsdb"),
            ("Main.Worker", "maindb")
        ];
        (string ServiceName, string OperationName)[] paymentOperations =
        [
            ("Main.Worker", "PaymentSucceeded process"),
            ("Realtime.Api", "OrderChanged process")
        ];

        await JaegerTraceClient.WaitForTraceAsync(
            fixture.JaegerApi,
            rootService: "Payments.Api",
            operationName: "GET api/invoices/fake-pay/{invoiceId:guid}",
            minStartTime: payStart,
            expectedServices: ["Payments.Api", "Main.Worker", "Realtime.Api"],
            failureDescription: $"В Jaeger не появился полный сквозной трейс оплаты {invoiceId}",
            predicate: trace => HasUrlPathContaining(trace, invoiceId) && HasExpectedSpans(trace, paymentDbCalls, paymentOperations));
    }

    private static bool HasExpectedSpans(
        JaegerTrace trace,
        (string ServiceName, string DbName)[] expectedDbCalls,
        (string ServiceName, string OperationName)[] expectedOperations)
    {
        var hasAllDbCalls = expectedDbCalls.All(expected =>
            trace.Spans.Any(s =>
                s.ServiceName == expected.ServiceName &&
                s.OperationName == "postgresql" &&
                s.Attributes.TryGetValue("db.namespace", out var attrNs) &&
                string.Equals(attrNs, expected.DbName, StringComparison.OrdinalIgnoreCase)));

        var hasAllOperations = expectedOperations.All(expected =>
            trace.Spans.Any(s =>
                s.ServiceName == expected.ServiceName &&
                s.OperationName == expected.OperationName));

        return hasAllDbCalls && hasAllOperations;
    }

    private static bool HasUrlPathContaining(JaegerTrace trace, string substring)
    {
        return trace.Spans.Any(span =>
            span.Attributes.TryGetValue("url.path", out var urlPath) &&
            urlPath.Contains(substring, StringComparison.OrdinalIgnoreCase));
    }
    
    private static bool HasCreatedBookingSpan(JaegerTrace trace)
    {
        return trace.Spans.Any(span =>
            span is { ServiceName: "Main.Api", OperationName: "POST api/Bookings" } 
            && span.Attributes.TryGetValue("http.response.status_code", out var statusCode) 
            && statusCode == "201");
    }
}
