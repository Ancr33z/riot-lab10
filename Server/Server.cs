using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CarService.Server;

public class Server
{
    readonly TcpListener listener;
    readonly RequestHandler handler;
    readonly Action<string> output;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public Server(RequestHandler handler, int port = 5008, Action<string>? output = null)
    {
        this.handler = handler;
        this.output = output ?? Console.WriteLine;
        listener = new TcpListener(IPAddress.Any, port);
    }

    public async Task RunAsync(CancellationToken stop = default)
    {
        listener.Start();
        output($"Сервер: 0.0.0.0:{Port}");
        var tasks = new List<Task>();
        int nextClient = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var connection = await listener.AcceptTcpClientAsync(stop);
                int clientId = ++nextClient;
                tasks.RemoveAll(t => t.IsCompleted);
                // Не ожидаем эту задачу здесь: сразу принимаем следующего клиента.
                tasks.Add(Task.Run(() => HandleClientAsync(connection, clientId, stop)));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            listener.Stop();
            await Task.WhenAll(tasks);
        }
    }

    async Task HandleClientAsync(TcpClient connection, int clientId, CancellationToken stop)
    {
        string operation = "ReadRequest";
        void Log(string message) => output(
            $"[{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}] Client{clientId} Thread{Environment.CurrentManagedThreadId} {message}");
        using (connection)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                using var stream = connection.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                string? text = await reader.ReadLineAsync(timeout.Token);
                if (text == null) { Log("DISCONNECTED ReadRequest"); return; }
                operation = OperationName(text);
                Log($"START {operation}");
                string response = await handler.HandleAsync(text, Log, timeout.Token, $"Client{clientId}");
                await writer.WriteLineAsync(response.AsMemory(), timeout.Token);
            }
            catch (OperationCanceledException) { Log($"CANCELLED {operation}"); }
            catch (Exception error)
            {
                // Ошибка одного соединения не завершает цикл приема других клиентов.
                Log($"ERROR {operation}: {error.Message}");
            }
            finally { Log($"END {operation}"); }
        }
    }

    static string OperationName(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            return json.RootElement.GetProperty("operation").GetString() ?? "InvalidRequest";
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "InvalidRequest";
        }
    }
}
