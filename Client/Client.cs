using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CarService.Client;

public static class Client
{
    public static async Task<string> SendAsync(string request, int port = 5009)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var connection = new TcpClient();
        try
        {
            string host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "127.0.0.1";
            await connection.ConnectAsync(host, port, timeout.Token);
            using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            await writer.WriteLineAsync(request.AsMemory(), timeout.Token);
            string response = await reader.ReadLineAsync(timeout.Token)
                ?? throw new IOException("Сервер закрыл соединение.");
            using var json = JsonDocument.Parse(response);
            return JsonSerializer.Serialize(json.RootElement, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
        }
        catch (SocketException) { throw new IOException("Сервер недоступен."); }
        catch (OperationCanceledException) { throw new IOException("Сервер не ответил за 30 секунд."); }
        catch (JsonException) { throw new IOException("Сервер прислал некорректный JSON."); }
    }
}
