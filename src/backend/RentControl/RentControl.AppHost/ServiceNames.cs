namespace RentControl.AppHost;

public static class ServiceNames
{
    public const string MainApi = "main-api";
    public const string MainWorker = "main-worker";
    public const string PaymentsApi = "payments-api";
    public const string RealtimeApi = "realtime-api";
    public const string Front = "front";
    public const string Jaeger = "jaeger";

    public static readonly string[] All = [MainApi, MainWorker, PaymentsApi, RealtimeApi, Front, Jaeger];
}