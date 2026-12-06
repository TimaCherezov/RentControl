using Aspire.Hosting;
using Aspire.Hosting.Testing;
using RentControl.AppHost;
using Xunit;

namespace RentControl.E2ETests;

public sealed class TracingAppHostFixture : AppHostFixtureBase
{
	public HttpClient JaegerApi { get; private set; } = null!;

	protected override string[] EnabledServices =>
		[ServiceNames.MainApi, ServiceNames.MainWorker, ServiceNames.PaymentsApi, ServiceNames.RealtimeApi, ServiceNames.Jaeger];

	protected override void ValidateResources(IDistributedApplicationTestingBuilder builder)
	{
		Assert.Contains(builder.Resources, r => r.Name == ServiceNames.MainWorker);
		Assert.Contains(builder.Resources, r => r.Name == ServiceNames.RealtimeApi);
		Assert.Contains(builder.Resources, r => r.Name == ServiceNames.Jaeger);
		Assert.DoesNotContain(builder.Resources, r => r.Name == ServiceNames.Front);
	}

	protected override Task OnInitializedAsync(DistributedApplication app, CancellationToken cancellationToken)
	{
		JaegerApi = new HttpClient
		{
			BaseAddress = app.GetEndpoint(ServiceNames.Jaeger, "ui"),
			Timeout = TimeSpan.FromSeconds(30)
		};
		return Task.CompletedTask;
	}

	public override async ValueTask DisposeAsync()
	{
		JaegerApi?.Dispose();
		await base.DisposeAsync();
	}
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TracingAppHostCollection : ICollectionFixture<TracingAppHostFixture>
{
	public const string Name = "TracingAppHost";
}
