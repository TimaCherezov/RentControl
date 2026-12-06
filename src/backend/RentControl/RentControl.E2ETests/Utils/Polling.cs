using Xunit;

namespace RentControl.E2ETests.Utils;

/// <summary>
/// Ожидание асинхронных событий (обработка сообщений RabbitMQ воркером) через
/// периодический опрос с дедлайном: без Thread.Sleep и бесконечных ожиданий.
/// </summary>
public static class Polling
{
	public static async Task<T> WaitUntilAsync<T>(
		Func<CancellationToken, Task<T>> probe,
		string failureDescription,
		TimeSpan? timeout = null,
		TimeSpan? interval = null)
	{
		var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(60);
		var delay = interval ?? TimeSpan.FromMilliseconds(500);
		var testToken = TestContext.Current.CancellationToken;

		using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(testToken);
		timeoutCts.CancelAfter(effectiveTimeout);

		try
		{
			while (true)
			{
				var result = await probe(timeoutCts.Token);
				if (result is not null)
				{
					return result;
				}

				await Task.Delay(delay, timeoutCts.Token);
			}
		}
		catch (OperationCanceledException) when (!testToken.IsCancellationRequested)
		{
			throw new TimeoutException(
				$"Условие не выполнено за {effectiveTimeout}: {failureDescription}");
		}
	}
}
