#:property PublishAot=false

using System.Globalization;

Console.OutputEncoding = System.Text.Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");

Analyze("A", [20, 21, 20, 22, 21, 20, 21, 22, 20, 21, 20, 22]);
Analyze("B", [20, 21, 20, 22, 21, 29, 21, 22, 20, 21, 20, 22]);

static void Analyze(string label, int[] temperatures)
{
    Measurement[] samples = temperatures
        .Select((temperature, index) => new Measurement(index + 1, temperature))
        .ToArray();

    double mean = samples.Average(sample => sample.Temperature);
    double sigma = Math.Sqrt(samples.Average(sample =>
        Math.Pow(sample.Temperature - mean, 2)));

    bool IsStatisticalOutlier(Measurement sample) =>
        sigma > 0 && Math.Abs(sample.Temperature - mean) > 2 * sigma;

    static bool IsOutsideRange(Measurement sample) =>
        sample.Temperature is < 15 or > 30;

    Console.WriteLine($"Набор {label}. Исходное среднее {mean:F4} °C, σ = {sigma:F4} °C.");
    double? statisticalMean = ShowResult("Статистическая проверка", samples, IsStatisticalOutlier);
    double? rangeMean = ShowResult("Проверка диапазона 15–30 °C", samples, IsOutsideRange);

    if (statisticalMean is double first && rangeMean is double second)
    {
        double difference = Math.Abs(first - second);
        Console.WriteLine($"  Разница средних: {difference:F4} °C.");
        if (difference > 1)
            Console.WriteLine("  В данных обнаружены выбросы по критерию расхождения средних.");
    }
    else
    {
        Console.WriteLine("  Сравнение невозможно: один из алгоритмов исключил все измерения.");
    }
    Console.WriteLine();
}

static double? ShowResult(string label, Measurement[] samples,
    Func<Measurement, bool> isOutlier)
{
    var accepted = new List<Measurement>();
    var rejected = new List<Measurement>();
    foreach (Measurement sample in samples)
    {
        var group = isOutlier(sample) ? rejected : accepted;
        group.Add(sample);
    }

    double? mean = accepted.Count == 0 ? null : accepted.Average(sample => sample.Temperature);
    string meanText = mean.HasValue ? $"{mean:F4} °C" : "нет допустимых измерений";
    string details = rejected.Count == 0 ? "нет" : string.Join(", ", rejected.Select(sample =>
        $"№ {sample.Number} ({sample.Temperature} °C, {sample.Minute} мин от начала)"));
    Console.WriteLine($"  {label}: среднее {meanText}. Подозрительные измерения: {details}.");
    return mean;
}

readonly record struct Measurement(int Number, int Temperature)
{
    public int Minute => (Number - 1) * 5;
}
