using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace RentControl.E2ETests.Utils;

public static class TestPayments
{
	public static async Task<string> GetPaymentUrlAsync(
		HttpClient paymentsApi,
		string accessToken,
		Guid bookingId,
		CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(
			HttpMethod.Post,
			$"api/invoices/by-booking/{bookingId}/pay");
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

		using var response = await paymentsApi.SendAsync(request, cancellationToken);
		Assert.True(response.IsSuccessStatusCode,
			$"Payments не вернул ссылку на оплату по брони {bookingId}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");

		var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
		var paymentUrl = body.GetProperty("paymentUrl").GetString();

		Assert.False(string.IsNullOrWhiteSpace(paymentUrl),
			$"Payments вернул пустую ссылку на оплату по брони {bookingId}");
		return paymentUrl!;
	}

	public static async Task<JsonElement> FakePayAsync(
		HttpClient paymentsApi,
		string paymentUrl,
		CancellationToken cancellationToken)
	{
		using var response = await paymentsApi.GetAsync($"api/invoices{paymentUrl}", cancellationToken);
		Assert.True(response.IsSuccessStatusCode,
			$"Оплата по ссылке {paymentUrl} не прошла: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");

		return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
	}
}
