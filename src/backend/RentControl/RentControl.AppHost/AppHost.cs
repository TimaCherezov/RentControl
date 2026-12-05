using RentControl.AppHost;
using RentControl.Common;

var builder = DistributedApplication.CreateBuilder(args);

var requested = (builder.Configuration["Services"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

var unknown = requested.Except(ServiceNames.All).ToArray();
if (unknown.Length > 0)
{
    throw new InvalidOperationException(
        $"Неизвестные сервисы в Services: {string.Join(", ", unknown)}. Доступные: {string.Join(", ", ServiceNames.All)}");
}

var enabled = requested.Length == 0 ? ServiceNames.All : requested;

// Фронт ходит в оба API — они должны подниматься вместе с ним.
if (enabled.Contains(ServiceNames.Front))
{
    enabled = enabled.Union([ServiceNames.MainApi, ServiceNames.PaymentsApi]).ToArray();
}

bool IsEnabled(string name) => enabled.Contains(name);

var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithDataVolume()
    .WithManagementPlugin()
    .WithLifetime(ContainerLifetime.Persistent);

IResourceBuilder<ContainerResource>? jaeger = null;

if (IsEnabled(ServiceNames.Jaeger))
{
    // Jaeger принимает traces по OTLP/gRPC и предоставляет UI для их просмотра
    jaeger = builder.AddContainer("jaeger", "jaegertracing/all-in-one", "1.76.0")
        .WithHttpEndpoint(targetPort: 16686, name: "ui")
        .WithEndpoint(targetPort: 4317, name: Constants.JaegerOtlpGrpcEndpointName, scheme: "http")
        .WithEnvironment("COLLECTOR_OTLP_ENABLED", "true")
        .WithHttpHealthCheck("/api/services", endpointName: "ui");
}

IResourceBuilder<ProjectResource>? mainApi = null;
IResourceBuilder<ProjectResource>? paymentsApi = null;

if (IsEnabled(ServiceNames.MainApi) || IsEnabled(ServiceNames.MainWorker))
{
    var mainDb = postgres.AddDatabase("maindb");

    if (IsEnabled(ServiceNames.MainApi))
    {
        mainApi = builder.AddProject<Projects.Main_Api>(ServiceNames.MainApi)
            .WithReference(mainDb).WaitFor(mainDb)
            .WithReference(rabbitmq).WaitFor(rabbitmq);
        if (jaeger is not null)
        {
            mainApi
                .WithEnvironment(Constants.JaegerOtlpEndpointEnvVar, jaeger.GetEndpoint(Constants.JaegerOtlpGrpcEndpointName))
                .WaitFor(jaeger);
        }
    }

    if (IsEnabled(ServiceNames.MainWorker))
    {
        var mainWorker = builder.AddProject<Projects.Main_Worker>(ServiceNames.MainWorker)
            .WithReference(mainDb).WaitFor(mainDb)
            .WithReference(rabbitmq).WaitFor(rabbitmq);
        if (jaeger is not null)
        {
            mainWorker
                .WithEnvironment(Constants.JaegerOtlpEndpointEnvVar, jaeger.GetEndpoint(Constants.JaegerOtlpGrpcEndpointName))
                .WaitFor(jaeger);
        }
    }
}

if (IsEnabled(ServiceNames.PaymentsApi))
{
    var paymentsDb = postgres.AddDatabase("paymentsdb");

    paymentsApi = builder.AddProject<Projects.Payments_Api>(ServiceNames.PaymentsApi)
        .WithReference(paymentsDb).WaitFor(paymentsDb)
        .WithReference(rabbitmq).WaitFor(rabbitmq);
    if (jaeger is not null)
    {
        paymentsApi
            .WithEnvironment(Constants.JaegerOtlpEndpointEnvVar, jaeger.GetEndpoint(Constants.JaegerOtlpGrpcEndpointName))
            .WaitFor(jaeger);
    }

    if (mainApi is not null)
    {
        paymentsApi
            .WithReference(mainApi)
            .WaitFor(mainApi);
    }
}

if (IsEnabled(ServiceNames.RealtimeApi))
{
    var realtimeApi = builder.AddProject<Projects.Realtime_Api>(ServiceNames.RealtimeApi)
        .WithReference(rabbitmq).WaitFor(rabbitmq);
    if (jaeger is not null)
    {
        realtimeApi
            .WithEnvironment(Constants.JaegerOtlpEndpointEnvVar, jaeger.GetEndpoint(Constants.JaegerOtlpGrpcEndpointName))
            .WaitFor(jaeger);
    }

    if (mainApi is not null)
    {
        realtimeApi
            .WithReference(mainApi)
            .WaitFor(mainApi);
    }
}

if (IsEnabled(ServiceNames.Front))
{
    builder.AddViteApp(ServiceNames.Front, "../../../frontend/RentControl")
        .WithExternalHttpEndpoints()
        .WithReference(mainApi!).WaitFor(mainApi!)
        .WithReference(paymentsApi!).WaitFor(paymentsApi!);
}

builder.Build().Run();
