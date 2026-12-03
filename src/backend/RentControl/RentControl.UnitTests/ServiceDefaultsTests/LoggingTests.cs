using System.Diagnostics;
using System.Net;
using System.Text.Json;
using MassTransit;
using Microsoft.AspNetCore.Http;
using Moq;
using RentControl.ServiceDefaults.Logging;
using Serilog.Events;
using Serilog.Formatting.Json;
using Serilog.Parsing;

namespace RentControl.UnitTests.ServiceDefaultsTests;

public class LoggingTests
{
    public sealed record DummyMessage(string Value);

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(handler(request));
    }

    private sealed class CapturingPipe<T> : IPipe<T>
        where T : class, PipeContext
    {
        public string? CapturedCorrelationId { get; private set; }
        private readonly ICorrelationIdAccessor? _accessor;

        public CapturingPipe(ICorrelationIdAccessor? accessor = null)
        {
            _accessor = accessor;
        }

        public Task Send(T context)
        {
            CapturedCorrelationId = _accessor?.CorrelationId;
            return Task.CompletedTask;
        }

        public void Probe(ProbeContext context) { }
    }

    [Fact]
    public async Task AsyncLocalCorrelationIdAccessor_RestoresScopeAndIsolatesAsyncFlows()
    {
        var accessor = new AsyncLocalCorrelationIdAccessor();
        Assert.Null(accessor.CorrelationId);

        using (accessor.BeginScope("outer-id"))
        {
            Assert.Equal("outer-id", accessor.CorrelationId);

            using (accessor.BeginScope("inner-id"))
            {
                Assert.Equal("inner-id", accessor.CorrelationId);
            }

            Assert.Equal("outer-id", accessor.CorrelationId);
        }

        Assert.Null(accessor.CorrelationId);

        var task1 = Task.Run(async () =>
        {
            using var _ = accessor.BeginScope("task-1");
            await Task.Delay(20);
            return accessor.CorrelationId;
        });

        var task2 = Task.Run(async () =>
        {
            using var _ = accessor.BeginScope("task-2");
            await Task.Delay(20);
            return accessor.CorrelationId;
        });

        var results = await Task.WhenAll(task1, task2);
        Assert.Equal(new string?[] { "task-1", "task-2" }, results);
    }

    [Fact]
    public async Task CorrelationIdMiddleware_UsesIncomingHeader_AndSetsScopeAndResponseHeader()
    {
        var accessor = new AsyncLocalCorrelationIdAccessor();
        string? observedInside = null;

        var middleware = new CorrelationIdMiddleware(
            _ =>
            {
                observedInside = accessor.CorrelationId;
                return Task.CompletedTask;
            },
            accessor
        );

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers[CorrelationConstants.HeaderName] = "incoming-corr-123";

        await middleware.InvokeAsync(httpContext);

        Assert.Equal("incoming-corr-123", observedInside);
        Assert.Equal("incoming-corr-123", httpContext.TraceIdentifier);
        Assert.Equal(
            "incoming-corr-123",
            httpContext.Response.Headers[CorrelationConstants.HeaderName].ToString()
        );
        Assert.Null(accessor.CorrelationId);
    }

    [Fact]
    public async Task CorrelationIdMiddleware_GeneratesNewId_WhenHeaderMissing()
    {
        var accessor = new AsyncLocalCorrelationIdAccessor();
        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask, accessor);
        var httpContext = new DefaultHttpContext();

        await middleware.InvokeAsync(httpContext);

        var responseHeader = httpContext.Response.Headers[CorrelationConstants.HeaderName].ToString();
        Assert.False(string.IsNullOrWhiteSpace(responseHeader));
        Assert.Equal(responseHeader, httpContext.TraceIdentifier);
    }

    [Fact]
    public async Task CorrelationIdDelegatingHandler_PropagatesCorrelationIdWhenPresent()
    {
        var accessor = new AsyncLocalCorrelationIdAccessor();
        string? sentHeader = null;

        var handler = new CorrelationIdDelegatingHandler(accessor)
        {
            InnerHandler = new StubHttpMessageHandler(req =>
            {
                sentHeader = req.Headers.TryGetValues(CorrelationConstants.HeaderName, out var vals)
                    ? vals.FirstOrDefault()
                    : null;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
        };

        using var invoker = new HttpMessageInvoker(handler);

        using (accessor.BeginScope("http-corr-42"))
        {
            await invoker.SendAsync(
                new HttpRequestMessage(HttpMethod.Get, "http://localhost/test"),
                CancellationToken.None
            );
        }

        Assert.Equal("http-corr-42", sentHeader);

        // When no scope is active, header is not added
        sentHeader = null;
        await invoker.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "http://localhost/test"),
            CancellationToken.None
        );
        Assert.Null(sentHeader);
    }

    [Fact]
    public async Task MassTransitFilters_PropagateAndRestoreCorrelationId()
    {
        var accessor = new AsyncLocalCorrelationIdAccessor();
        var propagator = new CorrelationHeaderPropagator(accessor);

        var sendHeaders = new TestSendHeaders();
        var publishContext = new Mock<PublishContext<DummyMessage>>();
        publishContext.SetupGet(x => x.Headers).Returns(sendHeaders);

        var publishFilter = new CorrelationPublishFilter<DummyMessage>(propagator);
        using (accessor.BeginScope("mq-corr-777"))
        {
            await publishFilter.Send(publishContext.Object, new CapturingPipe<PublishContext<DummyMessage>>());
        }

        Assert.True(sendHeaders.TryGetHeader(CorrelationConstants.HeaderName, out var headerVal));
        Assert.Equal("mq-corr-777", headerVal);

        var consumeHeaders = new Mock<Headers>();
        object? outObj = "mq-corr-777";
        consumeHeaders
            .Setup(x => x.TryGetHeader(CorrelationConstants.HeaderName, out outObj))
            .Returns(true);

        var consumeContext = new Mock<ConsumeContext<DummyMessage>>();
        consumeContext.SetupGet(x => x.Headers).Returns(consumeHeaders.Object);
        consumeContext.SetupGet(x => x.CorrelationId).Returns((Guid?)null);

        var nextPipe = new CapturingPipe<ConsumeContext<DummyMessage>>(accessor);
        var consumeFilter = new CorrelationConsumeFilter<DummyMessage>(propagator, accessor);

        await consumeFilter.Send(consumeContext.Object, nextPipe);

        Assert.Equal("mq-corr-777", nextPipe.CapturedCorrelationId);
        Assert.Null(accessor.CorrelationId);
    }

    [Fact]
    public void EnrichersAndJsonFormatter_ProduceExpectedJson()
    {
        var accessor = new AsyncLocalCorrelationIdAccessor();
        using var _ = accessor.BeginScope("corr-json-1");

        using var activity = new Activity("test-op");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();

        var parser = new MessageTemplateParser();
        var template = parser.Parse("Booking {BookingId} confirmed");
        var logEvent = new LogEvent(
            DateTimeOffset.Parse("2026-12-03T10:00:00Z"),
            LogEventLevel.Information,
            new InvalidOperationException("boom"),
            template,
            [new LogEventProperty("BookingId", new ScalarValue(42))]
        );

        var factory = new LogEventPropertyFactoryStub();
        new ServiceNameEnricher("Main.Api").Enrich(logEvent, factory);
        new TraceIdEnricher().Enrich(logEvent, factory);
        new CorrelationIdEnricher(accessor).Enrich(logEvent, factory);

        var formatter = new JsonFormatter(renderMessage: true);
        using var sw = new StringWriter();
        formatter.Format(logEvent, sw);

        var line = sw.ToString().TrimEnd();
        Assert.DoesNotContain('\n', line);

        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        var props = root.GetProperty("Properties");

        Assert.Equal("Information", root.GetProperty("Level").GetString());
        Assert.Equal("Booking 42 confirmed", root.GetProperty("RenderedMessage").GetString());
        Assert.Contains("InvalidOperationException", root.GetProperty("Exception").GetString());
        Assert.Equal("Main.Api", props.GetProperty("service").GetString());
        Assert.Equal(activity.TraceId.ToString(), props.GetProperty("traceId").GetString());
        Assert.Equal("corr-json-1", props.GetProperty("correlationId").GetString());
        Assert.Equal(42, props.GetProperty("BookingId").GetInt32());
    }
    private sealed class LogEventPropertyFactoryStub : Serilog.Core.ILogEventPropertyFactory
    {
        public LogEventProperty CreateProperty(
            string name,
            object? value,
            bool destructureObjects = false
        ) => new(name, new ScalarValue(value));
    }

    private sealed class TestSendHeaders : SendHeaders
    {
        private readonly Dictionary<string, object?> _headers = new(StringComparer.OrdinalIgnoreCase);

        public void Set(string key, string? value) => _headers[key] = value;

        public void Set(string key, object? value, bool overwrite = true)
        {
            if (overwrite || !_headers.ContainsKey(key))
                _headers[key] = value;
        }

        public bool TryGetHeader(string key, out object value) =>
            _headers.TryGetValue(key, out value!);

        public IEnumerable<KeyValuePair<string, object>> GetAll() =>
            _headers
                .Where(kv => kv.Value is not null)
                .Select(kv => new KeyValuePair<string, object>(kv.Key, kv.Value!));

        public T? Get<T>(string key, T? defaultValue = default) where T : class =>
            _headers.TryGetValue(key, out var val) && val is T typed ? typed : defaultValue;

        public T? Get<T>(string key, T? defaultValue = null) where T : struct =>
            _headers.TryGetValue(key, out var val) && val is T typed ? typed : defaultValue;

        public System.Collections.Generic.IReadOnlyDictionary<string, object> Dictionary =>
            _headers
                .Where(kv => kv.Value is not null)
                .ToDictionary(kv => kv.Key, kv => kv.Value!);

        public System.Collections.IEnumerator GetEnumerator() => _headers.GetEnumerator();

        IEnumerator<HeaderValue> IEnumerable<HeaderValue>.GetEnumerator() =>
            _headers
                .Where(kv => kv.Value is not null)
                .Select(kv => new HeaderValue(kv.Key, kv.Value!))
                .GetEnumerator();
    }
}
