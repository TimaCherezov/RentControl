// Закомментируйте эту строку, чтобы полностью отключить тест и поднятие фикстуры
#define RUN_TRACING_TESTS

#if RUN_TRACING_TESTS
using Main.Model.Models;
using RentControl.E2ETests.Utils;
using Xunit;

namespace RentControl.E2ETests;

/// <summary>
/// Проверка сквозной трассировки:
/// экспорт спанов из всех сервисов, сохранение единого Trace ID через RabbitMQ/Outbox
/// и наличие спанов EF Core для работы с БД.
/// </summary>
[Collection(TracingAppHostCollection.Name)]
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

        var bookingTrace = await JaegerTraceClient.WaitForTraceAsync(
            fixture.JaegerApi,
            rootService: "Main.Api",
            operationName: "POST api/Bookings",
            minStartTime: bookingStart,
            expectedServices: ["Main.Api", "Payments.Api", "Main.Worker", "Realtime.Api"],
            failureDescription: $"В Jaeger не появился полный сквозной трейс создания брони {bookingId} по всем 4 сервисам");

        AssertHasDbAndMessagingSpans(
            bookingTrace,
            expectedDbNames: ["maindb", "paymentsdb"],
            expectedOperations: ["OrderCreated process", "InvoiceCreated process", "OrderChanged process"]);

        // Сценарий с фейк-оплатой счёта
        var paymentUrl = await TestPayments.GetPaymentUrlAsync(
            fixture.PaymentsApi, clientToken, bookingId, cancellationToken);
        var invoiceId = paymentUrl["/fake-pay/".Length..];

        var payStart = DateTimeOffset.UtcNow.AddSeconds(-1);
        await TestPayments.FakePayAsync(fixture.PaymentsApi, paymentUrl, cancellationToken);

        await TestBookings.WaitForStatusAsync(
            fixture.MainApi, clientToken, bookingId, BookingStatusEnum.Confirmed,
            $"Main не подтвердил бронь {bookingId} после оплаты");

        var paymentTrace = await JaegerTraceClient.WaitForTraceAsync(
            fixture.JaegerApi,
            rootService: "Payments.Api",
            operationName: "GET api/invoices/fake-pay/{invoiceId:guid}",
            minStartTime: payStart,
            expectedServices: ["Payments.Api", "Main.Worker", "Realtime.Api"],
            failureDescription: $"В Jaeger не появился полный сквозной трейс оплаты {invoiceId}",
            predicate: trace => HasUrlPathContaining(trace, invoiceId));

        AssertHasDbAndMessagingSpans(
            paymentTrace,
            expectedDbNames: ["paymentsdb", "maindb"],
            expectedOperations: ["PaymentSucceeded process", "OrderChanged process"]);
    }

    private static void AssertHasDbAndMessagingSpans(
        JaegerTrace trace,
        string[] expectedDbNames,
        string[] expectedOperations)
    {
        var operations = trace.Spans.Select(s => s.OperationName).ToList();

        var traceIds = trace.Spans.Select(s => s.TraceId).Distinct().ToList();
        Assert.Single(traceIds);

        Assert.DoesNotContain("postgresql", operations);
        foreach (var dbName in expectedDbNames)
            Assert.Contains(dbName, operations);

        foreach (var expectedOp in expectedOperations)
            Assert.Contains(expectedOp, operations);
    }

    private static bool HasUrlPathContaining(JaegerTrace trace, string substring)
    {
        return trace.Spans.Any(span =>
            span.Attributes.TryGetValue("url.path", out var urlPath) &&
            urlPath.Contains(substring, StringComparison.OrdinalIgnoreCase));
    }
}
#endif
