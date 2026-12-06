using Main.Model;
using Main.Worker.Consumers;
using MassTransit;
using RentControl.ServiceDefaults;
using RentControl.ServiceDefaults.Logging;

namespace Main.Worker;

public static class MainWorkerExtensions
{
    public static IHostApplicationBuilder AddMainWorkerBus(this IHostApplicationBuilder builder)
    {
        builder.Services.AddCorrelationContext();
        builder.Services.AddScoped<IWorkerTaskStateStore, WorkerTaskStateStore>();
        builder.Services.AddScoped<StaleBookingProcessor>();
        builder.Services.AddHostedService<StaleBookingCanceller>();

        builder.Services.AddMassTransit(cfg =>
        {
            cfg.AddConsumer<InvoiceCreatedConsumer>();
            cfg.AddConsumer<PaymentSucceededConsumer>();
            cfg.AddConsumer<WorkerMessageFaultConsumer>();
            cfg.AddEntityFrameworkOutbox<MainDbContext>(outbox =>
            {
                outbox.UsePostgres();
                outbox.QueryDelay = TimeSpan.FromSeconds(1);
                outbox.UseBusOutbox();
            });

            cfg.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                endpoint.UseEntityFrameworkOutbox<MainDbContext>(context);
                endpoint.UseStandardMessageRetry();
            });

            cfg.UsingRabbitMq((context, rmq) =>
            {
                rmq.Host(builder.Configuration.GetConnectionString("rabbitmq"));
                rmq.UseCorrelationId(context);
                rmq.ConfigureEndpoints(context);
            });
        });

        return builder;
    }

    public static IHostApplicationBuilder AddMainWorkerMetrics(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<WorkerMetrics>();

        return builder;
    }
}
