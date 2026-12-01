#:property PublishAot=false

using System.Globalization;

Console.OutputEncoding = System.Text.Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");

if (args.Length > 2 ||
    !Uri.TryCreate(args.ElementAtOrDefault(0) ?? "http://localhost:8080/",
        UriKind.Absolute, out var address) ||
    address.Scheme is not ("http" or "https"))
{
    Console.Error.WriteLine("Запуск: dotnet run --file RetryClient.cs -- [URL сервера] [/сценарий]");
    return 2;
}

using var transport = new HttpClientHandler { AllowAutoRedirect = false };
using var client = new HttpClient(transport)
{
    BaseAddress = address,
    Timeout = Timeout.InfiniteTimeSpan
};

TimeSpan attemptTimeout = TimeSpan.FromSeconds(2);
double[] retryDelays = [0.5, 1, 2];
string[] scenarios = args.Length == 2
    ? [args[1]]
    : ["/success", "/temporary", "/timeout", "/unavailable", "/bad-request"];

try
{
    foreach (string scenario in scenarios)
    {
        await ResetAsync();
        Console.WriteLine(scenario);
        await RequestAsync(scenario);
        Console.WriteLine();
    }
}
catch (HttpRequestException error)
{
    Console.Error.WriteLine($"Сброс сценариев не выполнен. {error.Message}");
    return 1;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Сброс сценариев не выполнен за 2 с.");
    return 1;
}

return 0;

async Task ResetAsync()
{
    using var timeout = new CancellationTokenSource(attemptTimeout);
    using var response = await client.GetAsync("/reset", timeout.Token);
    response.EnsureSuccessStatusCode();
}

async Task RequestAsync(string scenario)
{
    int maxAttempts = retryDelays.Length + 1;
    for (int attempt = 1; attempt <= maxAttempts; attempt++)
    {
        using var timeout = new CancellationTokenSource(attemptTimeout);
        string outcome;
        string? data = null;
        bool retry = false;

        try
        {
            using var response = await client.GetAsync(scenario,
                HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            int status = (int)response.StatusCode;
            outcome = $"HTTP {status}";
            if (response.IsSuccessStatusCode)
                data = await response.Content.ReadAsStringAsync(timeout.Token);
            retry = status is 500 or 502 or 503 or 504;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            outcome = "тайм-аут (2 с)";
            retry = true;
        }
        catch (HttpRequestException error) when (IsConnectionFailure(error.HttpRequestError))
        {
            outcome = "сбой соединения";
            retry = true;
        }
        catch (HttpIOException error) when (IsConnectionFailure(error.HttpRequestError))
        {
            outcome = "разрыв соединения при чтении данных";
            retry = true;
        }
        catch (HttpRequestException error)
        {
            outcome = $"ошибка HTTP-клиента ({error.HttpRequestError})";
        }
        catch (IOException error)
        {
            outcome = $"ошибка чтения ответа ({error.Message})";
        }

        if (!retry || attempt == maxAttempts)
        {
            Console.WriteLine($"  Попытка {attempt}: {outcome}, следующей попытки нет.");
            string finalStatus = data is null ? "ошибка" : "успех";
            Console.WriteLine($"  Итог: {finalStatus} ({outcome}). Выполнено попыток: {attempt}.");
            if (data is not null)
                Console.WriteLine($"  Данные: {data.TrimEnd()}");
            return;
        }

        double delay = retryDelays[attempt - 1];
        Console.WriteLine($"  Попытка {attempt}: {outcome}, повтор через {delay:0.#} с.");
        await Task.Delay(TimeSpan.FromSeconds(delay));
    }
}

static bool IsConnectionFailure(HttpRequestError error) =>
    error is HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded;
