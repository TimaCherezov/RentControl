using Aspire.Hosting.Testing;
using RentControl.AppHost;
using Xunit;

namespace RentControl.E2ETests;

public sealed class AppHostFixture : AppHostFixtureBase
{
	protected override string[] EnabledServices =>
		[ServiceNames.MainApi, ServiceNames.MainWorker, ServiceNames.PaymentsApi];

	protected override void ValidateResources(IDistributedApplicationTestingBuilder builder)
	{
		Assert.Contains(
			builder.Resources, 
			r => r.Name == ServiceNames.MainWorker);
		Assert.DoesNotContain(
			builder.Resources,
			r => r.Name is ServiceNames.RealtimeApi or ServiceNames.Front or ServiceNames.Jaeger);
	}
}

[CollectionDefinition(Name)]
public sealed class AppHostCollection : ICollectionFixture<AppHostFixture>
{
	public const string Name = "AppHost";
}
