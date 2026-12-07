using MassTransit;
using Realtime.Api.Consumers;
using Realtime.Api.Hubs;
using RentControl.ServiceDefaults;
using RentControl.ServiceDefaults.Logging;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddRabbitMqHealthCheck();

builder.Services.AddJwtAuthorizationFromJwks(builder.Configuration);
builder.Services.AddSignalR();
builder.Services.AddOpenApi();

builder.Services.AddMassTransit(configurator =>
{
    configurator.AddConsumer<OrderChangedConsumer>();
    configurator.AddConsumer<OrderChangedFaultConsumer>();
    configurator.AddConfigureEndpointsCallback((_, _, endpoint) =>
    {
        endpoint.UseStandardMessageRetry();
    });

    configurator.UsingRabbitMq((context, rabbitMq) =>
    {
        rabbitMq.Host(
            builder.Configuration.GetConnectionString("rabbitmq"));
        rabbitMq.UseCorrelationId(context);
        rabbitMq.ConfigureEndpoints(context);
    });
});

var app = builder.Build();

app.UseServiceDefaultsLogging();

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapHub<BookingHub>("/hubs/bookings")
    .RequireAuthorization();

app.Run();

public partial class Program;
