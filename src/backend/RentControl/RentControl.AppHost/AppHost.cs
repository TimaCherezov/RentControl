using RentControl.AppHost;

var builder = DistributedApplication.CreateBuilder(args);

var requested = (builder.Configuration["Services"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

var validServices = ServiceNames.All.Append(ServiceNames.Jaeger).ToArray();
var unknown = requested.Except(validServices).ToArray();
if (unknown.Length > 0)
{
    throw new InvalidOperationException(
        $"Неизвестные сервисы в Services: {string.Join(", ", unknown)}. Доступные: {string.Join(", ", validServices)}");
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
    jaeger = builder.AddContainer("jaeger", "jaegertracing/jaeger", "2.23.0")
        .WithHttpEndpoint(targetPort: 16686, name: "ui")
        .WithHttpEndpoint(targetPort: 13133, name: "health")
        .WithEndpoint(targetPort: 4317, name: JaegerResourceExtensions.JaegerOtlpGrpcEndpointName, scheme: "http")
        .WithHttpHealthCheck("/status", endpointName: "health");
}

IResourceBuilder<ProjectResource>? mainApi = null;
IResourceBuilder<ProjectResource>? paymentsApi = null;
IResourceBuilder<ProjectResource>? realtimeApi = null;
IResourceBuilder<ProjectResource>? mainWorker = null;

if (IsEnabled(ServiceNames.MainApi) || IsEnabled(ServiceNames.MainWorker))
{
    var mainDb = postgres.AddDatabase("maindb");

    if (IsEnabled(ServiceNames.MainApi))
    {
        mainApi = builder.AddProject<Projects.Main_Api>(ServiceNames.MainApi)
            .WithReference(mainDb).WaitFor(mainDb)
            .WithReference(rabbitmq).WaitFor(rabbitmq)
            .WithEnvironment("RabbitMq__ManagementUrl", rabbitmq.GetEndpoint("management"))
            .WithJaeger(jaeger);
    }

    if (IsEnabled(ServiceNames.MainWorker))
    {
        mainWorker = builder.AddProject<Projects.Main_Worker>(ServiceNames.MainWorker)
            .WithReference(mainDb).WaitFor(mainDb)
            .WithReference(rabbitmq).WaitFor(rabbitmq)
            .WithJaeger(jaeger);
    }
}

if (IsEnabled(ServiceNames.PaymentsApi))
{
    var paymentsDb = postgres.AddDatabase("paymentsdb");

    paymentsApi = builder.AddProject<Projects.Payments_Api>(ServiceNames.PaymentsApi)
        .WithReference(paymentsDb).WaitFor(paymentsDb)
        .WithReference(rabbitmq).WaitFor(rabbitmq)
        .WithJaeger(jaeger);

    if (mainApi is not null)
    {
        paymentsApi
            .WithReference(mainApi)
            .WaitFor(mainApi);
    }
}

if (IsEnabled(ServiceNames.RealtimeApi))
{
    realtimeApi = builder.AddProject<Projects.Realtime_Api>(ServiceNames.RealtimeApi)
        .WithReference(rabbitmq).WaitFor(rabbitmq)
        .WithJaeger(jaeger);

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

var prometheus = builder.AddContainer("prometheus", "prom/prometheus:v2.53.0")
    .WithContainerRuntimeArgs("--add-host=host.docker.internal:host-gateway")
    .WithEntrypoint("/etc/prometheus/entrypoint.sh")
    .WithBindMount("prometheus/entrypoint.sh", "/etc/prometheus/entrypoint.sh")
    .WithHttpEndpoint(port: 9090, targetPort: 9090, name: "ui");

if (mainApi is not null) prometheus.WithReference(mainApi);
if (realtimeApi is not null) prometheus.WithReference(realtimeApi);
if (paymentsApi is not null) prometheus.WithReference(paymentsApi);
if (mainWorker is not null) prometheus.WithReference(mainWorker);

builder.AddContainer("grafana", "grafana/grafana:11.4.0")
    .WithBindMount("grafana/datasources.yml", "/etc/grafana/provisioning/datasources/datasources.yml")
    .WithHttpEndpoint(port: 3000, targetPort: 3000, name: "ui");

builder.Build().Run();
