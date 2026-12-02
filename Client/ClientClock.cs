using System.Diagnostics;
using System.Text.Json;

namespace CarService.Client;

public class ClientClock
{
    readonly TimeSpan simulatedOffset;
    public TimeSpan Correction { get; private set; }
    public DateTimeOffset LocalTime => DateTimeOffset.UtcNow + simulatedOffset;
    public DateTimeOffset CorrectedTime => LocalTime + Correction;
    public ClientClock(double offsetSeconds) => simulatedOffset = TimeSpan.FromSeconds(offsetSeconds);

    public static TimeSpan CalculateCorrection(DateTimeOffset serverTime, DateTimeOffset localResponseTime, TimeSpan rtt)
    {
        if (rtt < TimeSpan.Zero) throw new ArgumentException("RTT не может быть отрицательным.");
        return serverTime + rtt / 2 - localResponseTime;
    }

    public async Task<TimeSample> SynchronizeAsync(int port, int delayMs)
    {
        var requestTime = LocalTime;
        var timer = Stopwatch.StartNew();
        string response = await Client.SendAsync(JsonSerializer.Serialize(new { operation = "TIME_REQUEST", data = new { delayMs } }), port);
        timer.Stop();
        var referenceUtc = DateTimeOffset.UtcNow; // Только эталон эксперимента на одном компьютере.
        var responseTime = referenceUtc + simulatedOffset;
        try
        {
            using var json = JsonDocument.Parse(response);
            var root = json.RootElement;
            if (!root.GetProperty("success").GetBoolean()) throw new IOException(root.GetProperty("message").GetString());
            if (root.GetProperty("operation").GetString() != "TIME_RESPONSE" ||
                !root.GetProperty("serverTime").TryGetDateTimeOffset(out var serverTime))
                throw new FormatException();
            Correction = CalculateCorrection(serverTime, responseTime, timer.Elapsed);
            return new(requestTime, responseTime, serverTime, timer.Elapsed.TotalMilliseconds,
                timer.Elapsed.TotalMilliseconds / 2, Correction.TotalMilliseconds, responseTime + Correction,
                (responseTime - referenceUtc).TotalMilliseconds, (responseTime + Correction - referenceUtc).TotalMilliseconds);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        { throw new IOException("Некорректные данные времени в ответе."); }
    }
}

public record TimeSample(DateTimeOffset RequestTime, DateTimeOffset ResponseTime, DateTimeOffset ServerTime,
    double RttMs, double EstimatedDelayMs, double OffsetMs, DateTimeOffset CorrectedTime, double BeforeErrorMs, double AfterErrorMs);
