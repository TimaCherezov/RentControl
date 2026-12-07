using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RentControl.E2ETests.Utils;

public sealed record JaegerSpan(
	string TraceId,
	string ServiceName,
	string OperationName,
	IReadOnlyDictionary<string, string> Attributes);

public sealed record JaegerTrace(
	IReadOnlySet<string> Services,
	IReadOnlyList<JaegerSpan> Spans);

public static class JaegerTraceClient
{
	/// <summary>
	/// Ожидает появления в Jaeger v2 сквозного трейса через API v3, содержащего все указанные сервисы.
	/// </summary>
	public static async Task<JaegerTrace> WaitForTraceAsync(
		HttpClient jaegerApi,
		string rootService,
		string operationName,
		DateTimeOffset minStartTime,
		string[] expectedServices,
		string failureDescription,
		Func<JaegerTrace, bool>? predicate = null)
	{
		var startTimeMinIso = Uri.EscapeDataString(minStartTime.UtcDateTime.ToString("O"));

		return (await Polling.WaitUntilAsync<JaegerTrace?>(
			async ct =>
			{
				var startTimeMaxIso = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(5).UtcDateTime.ToString("O"));
				var query = $"/api/v3/traces?query.service_name={Uri.EscapeDataString(rootService)}" +
				            $"&query.operation_name={Uri.EscapeDataString(operationName)}" +
				            $"&query.start_time_min={startTimeMinIso}" +
				            $"&query.start_time_max={startTimeMaxIso}" +
				            $"&query.search_depth=20";

				using var httpResponse = await jaegerApi.GetAsync(query, ct);
				if (httpResponse.StatusCode == HttpStatusCode.NotFound)
				{
					// Трейсы ещё не дошли из буфера OpenTelemetry в Jaeger - продолжаем опрос
					return null;
				}

				if (!httpResponse.IsSuccessStatusCode)
				{
					var errorBody = await httpResponse.Content.ReadAsStringAsync(ct);
					throw new HttpRequestException(
						$"Jaeger API вернул {(int)httpResponse.StatusCode} ({httpResponse.ReasonPhrase}): {errorBody}");
				}

				var response = await httpResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
				if (!response.TryGetProperty("result", out var result) ||
				    !result.TryGetProperty("resourceSpans", out var resourceSpans) ||
				    resourceSpans.GetArrayLength() == 0)
				{
					return null;
				}

				var traces = ParseTraces(resourceSpans);

				foreach (var trace in traces)
				{
					if (predicate is not null && !predicate(trace))
						continue;

					if (expectedServices.All(trace.Services.Contains))
						return trace;
				}

				return null;
			},
			failureDescription,
			timeout: TimeSpan.FromSeconds(30)))!;
	}

	private static List<JaegerTrace> ParseTraces(JsonElement resourceSpans)
	{
		var spansByTraceId = new Dictionary<string, List<JaegerSpan>>();

		foreach (var resourceSpan in resourceSpans.EnumerateArray())
		{
			var serviceName = ExtractServiceName(resourceSpan);

			if (!resourceSpan.TryGetProperty("scopeSpans", out var scopeSpans))
				continue;

			foreach (var scopeSpan in scopeSpans.EnumerateArray())
			{
				if (!scopeSpan.TryGetProperty("spans", out var spans))
					continue;

				foreach (var span in spans.EnumerateArray())
				{
					var traceId = span.GetProperty("traceId").GetString() ?? string.Empty;
					var operationName = span.GetProperty("name").GetString() ?? string.Empty;
					var attributes = ExtractAttributes(span);

					if (!spansByTraceId.TryGetValue(traceId, out var list))
					{
						list = [];
						spansByTraceId[traceId] = list;
					}

					list.Add(new JaegerSpan(traceId, serviceName, operationName, attributes));
				}
			}
		}

		return spansByTraceId
			.Select(kvp => new JaegerTrace(
				kvp.Value.Select(s => s.ServiceName).ToHashSet(),
				kvp.Value))
			.ToList();
	}

	private static string ExtractServiceName(JsonElement resourceSpan)
	{
		if (resourceSpan.TryGetProperty("resource", out var resource) &&
		    resource.TryGetProperty("attributes", out var attributes))
		{
			foreach (var attr in attributes.EnumerateArray())
			{
				if (attr.GetProperty("key").GetString() == "service.name" &&
				    attr.TryGetProperty("value", out var val) &&
				    val.TryGetProperty("stringValue", out var strVal))
				{
					return strVal.GetString() ?? string.Empty;
				}
			}
		}

		return string.Empty;
	}

	private static Dictionary<string, string> ExtractAttributes(JsonElement span)
	{
		var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		if (!span.TryGetProperty("attributes", out var attributes))
			return dict;

		foreach (var attr in attributes.EnumerateArray())
		{
			var key = attr.GetProperty("key").GetString();
			if (string.IsNullOrEmpty(key) || !attr.TryGetProperty("value", out var val))
				continue;

			if (val.TryGetProperty("stringValue", out var strVal))
				dict[key] = strVal.GetString() ?? string.Empty;
			else if (val.TryGetProperty("intValue", out var intVal))
				dict[key] = intVal.ToString();
			else if (val.TryGetProperty("boolValue", out var boolVal))
				dict[key] = boolVal.GetBoolean().ToString();
		}

		return dict;
	}
}
