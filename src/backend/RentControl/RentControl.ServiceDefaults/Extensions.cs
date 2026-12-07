using MassTransit.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RentControl.ServiceDefaults.Logging;
using RabbitMQ.Client;
using RentControl.ServiceDefaults;
using Serilog;
using Serilog.Enrichers.Span;
using Serilog.Events;
using Serilog.Formatting.Json;
using System.Text;

namespace Microsoft.Extensions.Hosting;

// Adds common Aspire services: service discovery, resilience, health checks, and OpenTelemetry.
// This project should be referenced by each service project in your solution.
// To learn more about using this project, see https://aka.ms/dotnet/aspire/service-defaults
public static class Extensions
{
    private const string HealthEndpointPath = "/health";
    private const string AlivenessEndpointPath = "/alive";
    private const string JaegerOtlpEndpointEnvVar = "JAEGER_OTLP_ENDPOINT";
    private const string NpgsqlActivitySourceName = "Npgsql";

    public static IServiceCollection AddCorrelationContext(this IServiceCollection services)
    {
        services.TryAddSingleton<ICorrelationContext, AsyncLocalCorrelationContext>();
        services.TryAddSingleton<IMessageHeaderPropagator, CorrelationHeaderPropagator>();
        services.TryAddTransient<CorrelationIdDelegatingHandler>();

        return services;
    }

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddCorrelationContext();

        builder.Logging.ClearProviders();
        builder.ConfigureOpenTelemetry();
        builder.ConfigureSerilog();

        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Turn on resilience by default
            http.AddStandardResilienceHandler();

            // Turn on service discovery by default
            http.AddServiceDiscovery();

            http.AddHttpMessageHandler<CorrelationIdDelegatingHandler>();
        });

        // Uncomment the following to restrict the allowed schemes for service discovery.
        // builder.Services.Configure<ServiceDiscoveryOptions>(options =>
        // {
        //     options.AllowedSchemes = ["https"];
        // });

        return builder;
    }

    public static TBuilder ConfigureSerilog<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddSerilog(
            (_, loggerConfiguration) =>
            {
                loggerConfiguration
                    .MinimumLevel.Information()
                    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
                    .MinimumLevel.Override(
                        "Microsoft.EntityFrameworkCore.Database.Command",
                        LogEventLevel.Warning
                    )
                    .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
                    .MinimumLevel.Override("Polly", LogEventLevel.Warning)
                    .MinimumLevel.Override("MassTransit", LogEventLevel.Information)
                    .ReadFrom.Configuration(builder.Configuration)
                    .Enrich.FromLogContext()
                    .Enrich.WithProperty(
                        CorrelationConstants.ServicePropertyName,
                        builder.Environment.ApplicationName
                    )
                    .Enrich.WithSpan()
                    .WriteTo.Console(new JsonFormatter(renderMessage: true));
            },
            writeToProviders: true
        );

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(builder.Environment.ApplicationName))
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(MeterNames.Worker)
                    .AddMeter(MeterNames.Queue)
                    .AddMeter("Npgsql")
                    .AddMeter("MassTransit");

                if (builder is WebApplicationBuilder)
                    metrics.AddPrometheusExporter();
            })

            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddSource(DiagnosticHeaders.DefaultListenerName)
                    .AddSource(NpgsqlActivitySourceName)
                    .AddAspNetCoreInstrumentation(tracing =>
                        // Exclude health check requests from tracing
                        tracing.Filter = context =>
                            !context.Request.Path.StartsWithSegments(HealthEndpointPath)
                            && !context.Request.Path.StartsWithSegments(AlivenessEndpointPath)
                    )
                    // Uncomment the following line to enable gRPC instrumentation (requires the OpenTelemetry.Instrumentation.GrpcNetClient package)
                    //.AddGrpcClientInstrumentation()
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        if (useOtlpExporter)
        {
            builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddOtlpExporter());
            builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddOtlpExporter());
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddOtlpExporter());
        }

        builder.AddJaegerExporter();

        // Uncomment the following lines to enable the Azure Monitor exporter (requires the Azure.Monitor.OpenTelemetry.AspNetCore package)
        //if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        //{
        //    builder.Services.AddOpenTelemetry()
        //       .UseAzureMonitor();
        //}

        return builder;
    }

    private static TBuilder AddJaegerExporter<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var jaegerEndpoint = builder.Configuration[JaegerOtlpEndpointEnvVar];
        if (!string.IsNullOrWhiteSpace(jaegerEndpoint))
        {
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing =>
                tracing.AddOtlpExporter(options =>
                {
                    options.Endpoint = new Uri(jaegerEndpoint);
                    options.Protocol = OtlpExportProtocol.Grpc;
                }));
        }

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks()
            // Add a default liveness check to ensure app is responsive
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        return builder;
    }

    public static WebApplication UseServiceDefaultsLogging(this WebApplication app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseSerilogRequestLogging(options =>
        {
            options.GetLevel = (httpContext, _, ex) =>
            {
                if (ex is not null || httpContext.Response.StatusCode >= 500)
                    return LogEventLevel.Error;

                var path = httpContext.Request.Path;
                if (
                    path.StartsWithSegments(HealthEndpointPath)
                    || path.StartsWithSegments(AlivenessEndpointPath)
                )
                {
                    return LogEventLevel.Verbose;
                }

                return LogEventLevel.Information;
            };
        });

        return app;
    }

    public static TBuilder AddPostgresHealthCheck<TBuilder>(
        this TBuilder builder,
        string connectionName)
        where TBuilder : IHostApplicationBuilder
    {
        var connectionString = builder.Configuration.GetConnectionString(connectionName)
            ?? throw new InvalidOperationException(
                $"Connection string '{connectionName}' is required for the PostgreSQL health check.");

        builder.Services.AddHealthChecks()
            .AddCheck(
                connectionName,
                new PostgresHealthCheck(connectionString),
                tags: ["ready"],
                timeout: TimeSpan.FromSeconds(3));

        return builder;
    }

    public static TBuilder AddRabbitMqHealthCheck<TBuilder>(
        this TBuilder builder,
        string connectionName = "rabbitmq")
        where TBuilder : IHostApplicationBuilder
    {
        var connectionString = builder.Configuration.GetConnectionString(connectionName)
            ?? throw new InvalidOperationException(
                $"Connection string '{connectionName}' is required for the RabbitMQ health check.");

        builder.Services.AddHealthChecks()
            .AddCheck(
                connectionName,
                new RabbitMqHealthCheck(connectionString),
                tags: ["ready"],
                timeout: TimeSpan.FromSeconds(3));

        return builder;
    }

    public static TBuilder AddQueueMetrics<TBuilder>(
        this TBuilder builder,
        string connectionName = "rabbitmq")
        where TBuilder : IHostApplicationBuilder 
    {
        var connectionString = builder.Configuration.GetConnectionString(connectionName);
    
        var mgmtUrl = builder.Configuration["RabbitMq:ManagementUrl"];

        // Poller опционален: без management URL (напр. интеграционные тесты) просто не включаем.
        if (string.IsNullOrWhiteSpace(mgmtUrl) || string.IsNullOrWhiteSpace(connectionString))
            return builder;
        
        builder.Services.AddHttpClient(QueueMetricsBackgroundService.ClientName, client 
                => client.ConfigureForQueue(connectionString, mgmtUrl));
        builder.Services.AddSingleton<QueueMetrics>();
        builder.Services.AddHostedService(sp => new QueueMetricsBackgroundService(
                    sp.GetRequiredService<ILogger<QueueMetricsBackgroundService>>(), 
                    sp.GetRequiredService<QueueMetrics>(),
                    sp.GetRequiredService<IHttpClientFactory>())
        );

        return builder;
    }

    private static HttpClient ConfigureForQueue(
        this HttpClient client,
        string connectionString,
        string mgmtUrl
    )
    {
        if (
            !Uri.TryCreate(connectionString, UriKind.Absolute, out var uri)
            || string.IsNullOrEmpty(uri.UserInfo)
        )
            throw new InvalidOperationException(
                "Connection string must be a valid absolute URI containing user credentials (userinfo)."
            );

        if (
            !Uri.TryCreate(
                mgmtUrl.EndsWith('/') ? mgmtUrl : mgmtUrl + "/",
                UriKind.Absolute,
                out var baseUri
            )
        )
            throw new InvalidOperationException(
                "RabbitMQ Management URL must be a valid absolute URI."
            );

        var userInfo = Uri.UnescapeDataString(uri.UserInfo);

        client.BaseAddress = baseUri;

        client.DefaultRequestHeaders.Authorization = new(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(userInfo))
        );
        return client;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks(HealthEndpointPath, new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("ready")
        });

        app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("live")
        });

        app.UseOpenTelemetryPrometheusScrapingEndpoint();

        return app;
    }

    private sealed class PostgresHealthCheck(string connectionString) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);

            return HealthCheckResult.Healthy();
        }
    }

    private sealed class RabbitMqHealthCheck(string connectionString) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            var factory = new ConnectionFactory { Uri = new Uri(connectionString) };
            await using var connection = await factory.CreateConnectionAsync(cancellationToken);

            return HealthCheckResult.Healthy();
        }
    }
}
