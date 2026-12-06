namespace RentControl.AppHost;

internal static class JaegerResourceExtensions
{
    public const string JaegerOtlpGrpcEndpointName = "otlp-grpc";
    private const string JaegerOtlpEndpointEnvVar = "JAEGER_OTLP_ENDPOINT";

    public static IResourceBuilder<T> WithJaeger<T>(
        this IResourceBuilder<T> builder,
        IResourceBuilder<ContainerResource>? jaeger) where T : IResourceWithEnvironment
    {
        if (jaeger is not null)
        {
            builder.WithEnvironment(
                JaegerOtlpEndpointEnvVar,
                jaeger.GetEndpoint(JaegerOtlpGrpcEndpointName));
        }

        return builder;
    }
}
