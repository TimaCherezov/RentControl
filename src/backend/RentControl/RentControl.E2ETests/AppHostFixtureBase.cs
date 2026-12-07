using Aspire.Hosting;
using Aspire.Hosting.Testing;
using Main.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using System.Net.Security;
using RentControl.AppHost;
using RentControl.E2ETests.Utils;
using Xunit;

namespace RentControl.E2ETests;

public abstract class AppHostFixtureBase : IAsyncLifetime
{
    protected DistributedApplication? App { get; private set; }

    public HttpClient MainApi { get; private set; } = null!;

    public HttpClient PaymentsApi { get; private set; } = null!;

    public AdminCredentials Admin { get; private set; } = null!;

    protected abstract string[] EnabledServices { get; }

    public async ValueTask InitializeAsync()
    {
        var builder = await DistributedApplicationTestingBuilder
            .CreateAsync<Projects.RentControl_AppHost>(
                [$"Services={string.Join(',', EnabledServices)}"],
                (_, settings) => settings.EnvironmentName = Environments.Development);

        ValidateResources(builder);

        App = await builder.BuildAsync();
        await App.StartAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var cancellationToken = cts.Token;

        foreach (var service in EnabledServices)
        {
            await App.ResourceNotifications.WaitForResourceHealthyAsync(service, cancellationToken);
        }

        await MigrateMainDatabaseAsync(cancellationToken);

        MainApi = CreateHttpsClient(App, ServiceNames.MainApi);
        PaymentsApi = CreateHttpsClient(App, ServiceNames.PaymentsApi);

        await OnInitializedAsync(App, cancellationToken);

        Admin = await AdminSeeder.SeedAsync(this, cancellationToken);
    }

    public virtual async ValueTask DisposeAsync()
    {
        MainApi?.Dispose();
        PaymentsApi?.Dispose();

        if (App is not null)
        {
            await App.DisposeAsync();
        }
    }

    protected virtual void ValidateResources(IDistributedApplicationTestingBuilder builder) { }

    protected virtual Task OnInitializedAsync(DistributedApplication app, CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <summary>Выполняет действие на прямом подключении к maindb (аранжировка тестовых данных).</summary>
    public async Task<T> WithMainDbAsync<T>(
        Func<MainDbContext, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        var connectionString = await App!.GetConnectionStringAsync("maindb", cancellationToken)
                               ?? throw new InvalidOperationException("Не удалось получить строку подключения maindb");

        var options = new DbContextOptionsBuilder<MainDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var context = new MainDbContext(options);
        return await action(context, cancellationToken);
    }

    public async Task<string> GetAdminAccessTokenAsync(CancellationToken cancellationToken)
    {
        return await TestUsers.GetAccessTokenAsync(
            MainApi, Admin.Email, Admin.Password, cancellationToken);
    }

    private async Task MigrateMainDatabaseAsync(CancellationToken cancellationToken)
    {
        await WithMainDbAsync(async (context, token) =>
        {
            await context.Database.MigrateAsync(token);
            return true;
        }, cancellationToken);
    }

    protected static HttpClient CreateHttpsClient(DistributedApplication app, string resourceName)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, _, _, _) => true
            }
        };

        return new HttpClient(handler)
        {
            BaseAddress = app.GetEndpoint(resourceName, "https"),
            Timeout = TimeSpan.FromMinutes(1)
        };
    }
}
