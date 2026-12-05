using FluentValidation;
using Main.Api;
using Main.Api.Features.Auth;
using Main.Api.Features.Auth.CurrentUser;
using Main.Api.Features.Auth.Login;
using Main.Api.Features.Auth.Logout;
using Main.Api.Features.Auth.Refresh;
using Main.Api.Features.Auth.Register;
using Main.Api.Features.Bookings;
using Main.Api.Features.Bookings.Cancel;
using Main.Api.Features.Bookings.Complete;
using Main.Api.Features.Bookings.Confirm;
using Main.Api.Features.Bookings.Create;
using Main.Api.Features.Bookings.Get;
using Main.Api.Features.Bookings.GetPage;
using Main.Api.Features.Bookings.Issue;
using Main.Api.Features.Bookings.Overdue;
using Main.Api.Features.Bookings.ReadyForPickup;
using Main.Api.Features.Bookings.Return;
using Main.Api.Features.Bookings.Update;
using Main.Api.Features.Locations.Create;
using Main.Api.Features.Locations.Delete;
using Main.Api.Features.Locations.Get;
using Main.Api.Features.Locations.GetPage;
using Main.Api.Features.Locations.Update;
using Main.Api.Features.ProductImages;
using Main.Api.Features.ProductImages.Create;
using Main.Api.Features.ProductImages.Delete;
using Main.Api.Features.ProductImages.Get;
using Main.Api.Features.ProductImages.GetAll;
using Main.Api.Features.ProductImages.GetMain;
using Main.Api.Features.ProductImages.Update;
using Main.Api.Features.Products.Create;
using Main.Api.Features.Products.Delete;
using Main.Api.Features.Products.Get;
using Main.Api.Features.Products.GetMaxAvailableDuration;
using Main.Api.Features.Products.GetPage;
using Main.Api.Features.Products.GetQuote;
using Main.Api.Features.Products.Update;
using Main.Api.Features.ProductUnits.Create;
using Main.Api.Features.ProductUnits.Delete;
using Main.Api.Features.ProductUnits.Get;
using Main.Api.Features.ProductUnits.Update;
using Main.Api.Features.Validation;
using Main.Model;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Npgsql;
using RentControl.ServiceDefaults.Exceptions;
using RentControl.ServiceDefaults.Logging;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresHealthCheck("maindb");
builder.AddRabbitMqHealthCheck();
builder.AddRabbitMqQueueMetrics();

builder.AddMainDatabase("maindb");

builder.Services.AddAuth(builder.Configuration);
builder.Services.AddMapster();
builder.Services.AddBookings(builder.Configuration);

builder.Services.AddProductImages(builder.Configuration);

builder.Services.AddValidatorsFromAssemblyContaining<RegisterUserValidator>();

builder.Services.AddOpenApi();
builder.Services.AddControllers();
builder.Services.AddApiExceptionHandler(exceptions =>
{
    exceptions.Unwrap<RequestException>();
    exceptions.Map<ValidationException>(ex => new ApiErrorResponse(
        StatusCodes.Status400BadRequest,
        ex.Errors.Select(error => new ApiError(error.PropertyName, error.ErrorMessage)).ToArray()));
    exceptions.Map<DbUpdateException>(ex =>
        ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.UniqueViolation
        }
            ? new ApiErrorResponse(
                StatusCodes.Status409Conflict,
                [new ApiError(string.Empty, "Resource cannot be modified or deleted because it is referenced or conflicts with existing data.")])
            : null);
});

builder.Services.AddMediator(cfg =>
{
    cfg.AddConsumer<RegisterUserConsumer>();
    cfg.AddConsumer<LoginUserConsumer>();
    cfg.AddConsumer<RefreshUserConsumer>();
    cfg.AddConsumer<LogoutUserConsumer>();
    cfg.AddConsumer<CurrentUserConsumer>();

    cfg.AddConsumer<CreateProductConsumer>();
    cfg.AddConsumer<UpdateProductConsumer>();
    cfg.AddConsumer<GetPageProductConsumer>();
    cfg.AddConsumer<GetProductConsumer>();
    cfg.AddConsumer<DeleteProductConsumer>();
    cfg.AddConsumer<GetMaxAvailableDurationConsumer>();
    cfg.AddConsumer<GetQuoteProductConsumer>();

    cfg.AddConsumer<CreateBookingConsumer>();
    cfg.AddConsumer<UpdateBookingConsumer>();
    cfg.AddConsumer<GetBookingConsumer>();
    cfg.AddConsumer<GetPageBookingConsumer>();
    cfg.AddConsumer<IssueBookingConsumer>();
    cfg.AddConsumer<ReturnBookingConsumer>();
    cfg.AddConsumer<ConfirmBookingConsumer>();
    cfg.AddConsumer<CancelBookingConsumer>();
    cfg.AddConsumer<ReadyForPickupBookingConsumer>();
    cfg.AddConsumer<OverdueBookingConsumer>();
    cfg.AddConsumer<CompleteBookingConsumer>();

    cfg.AddConsumer<CreateLocationConsumer>();
    cfg.AddConsumer<UpdateLocationConsumer>();
    cfg.AddConsumer<GetPageLocationConsumer>();
    cfg.AddConsumer<GetLocationConsumer>();
    cfg.AddConsumer<DeleteLocationConsumer>();

    cfg.AddConsumer<CreateProductUnitConsumer>();
    cfg.AddConsumer<GetProductUnitConsumer>();
    cfg.AddConsumer<UpdateProductUnitConsumer>();
    cfg.AddConsumer<DeleteProductUnitConsumer>();

    cfg.AddConsumer<CreateProductImageConsumer>();
    cfg.AddConsumer<GetProductImageConsumer>();
    cfg.AddConsumer<DeleteProductImageConsumer>();
    cfg.AddConsumer<GetMainProductImageConsumer>();
    cfg.AddConsumer<GetAllProductImageConsumer>();
    cfg.AddConsumer<UpdateProductImageConsumer>();

    cfg.ConfigureMediator(
        (context, mediatorCfg) =>
        {
            mediatorCfg.UseSendFilter(typeof(CommandValidationFilter<>), context);
        }
    );
});

builder.Services.AddMassTransit(cfg =>
{
    cfg.AddEntityFrameworkOutbox<MainDbContext>(outbox =>
    {
        outbox.UsePostgres();
        outbox.QueryDelay = TimeSpan.FromSeconds(1);
        outbox.UseBusOutbox(o => o.DisableDeliveryService());
    });

    cfg.UsingRabbitMq(
        (context, rmq) =>
        {
            rmq.Host(builder.Configuration.GetConnectionString("rabbitmq"));
            rmq.UseCorrelationId(context);
        }
    );
});

var app = builder.Build();

app.UseServiceDefaultsLogging();

if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<MainDbContext>();
    await dbContext.Database.MigrateAsync();
}

app.UseExceptionHandler();

var storageOptions = app.Services.GetRequiredService<IOptions<ImageStorageOptions>>().Value;
var uploadsPath = Path.GetFullPath(storageOptions.LocalPath, app.Environment.ContentRootPath);
Directory.CreateDirectory(uploadsPath);

app.UseStaticFiles(
    new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(uploadsPath),
        RequestPath = storageOptions.RequestPath,
    }
);

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Точка входа для WebApplicationFactory в интеграционных тестах.
public partial class Program { }
