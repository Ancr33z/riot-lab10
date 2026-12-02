using System.Text;
using CarService.Client;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;
if (!int.TryParse(args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("SERVER_PORT") ?? "5009", out int port) || port < 1 || port > 65535)
{ Console.Error.WriteLine("Ошибка конфигурации: SERVER_PORT должен быть от 1 до 65535."); Environment.ExitCode = 1; return; }
double offset = args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 7;
var clock = new ClientClock(offset);
Console.WriteLine($"Клиенты/автомобили: 1 и 2; услуга 1; механики 1 и 2. Смещение часов: {offset} с.");
while (true)
{
    Console.WriteLine("\n1. Создать заказ\n2. Назначить механика\n3. Начать ремонт\n4. Закрыть ремонт\n5. Показать заказы\n6. Синхронизировать время\n7. Показать часы клиента\n8. Создать заказ и назначить механика (транзакции)\n9. Состояние Primary и Replica\n10. Доступность Primary\n11. Доступность Replica\n12. Синхронизировать копии и вернуться на Primary\n13. Состояние Pub/Sub и статистика\n14. Доступность Subscriber\n15. Добавить AnalyticsService\n16. Доступность Broker\n17. Повторить доставку очереди\n18. Узлы, лидер и решения\n19. Доступность узла\n20. Голос узла YES/NO\n21. Heartbeat и выбор лидера\n0. Выход");
    string? choice = Console.ReadLine();
    if (choice is null or "0") break;
    try
    {
        if (choice == "6")
        {
            Console.Write("Задержка ответа времени, мс (0..5000): ");
            var sample = await clock.SynchronizeAsync(port, int.Parse(Console.ReadLine()!));
            ConsoleOutput.Time(sample);
        }
        else if (choice == "7")
            Console.WriteLine($"Часы клиента: {clock.LocalTime.ToLocalTime():dd.MM.yyyy HH:mm:ss.fff}\nПоправка: {clock.Correction.TotalMilliseconds:F1} мс\nС учётом поправки: {clock.CorrectedTime.ToLocalTime():dd.MM.yyyy HH:mm:ss.fff}");
        else
        {
            string request = choice == "5" ? "{\"operation\":\"GetState\",\"data\":{}}" : RequestBuilder.Build(choice);
            ConsoleOutput.Response(await CarService.Client.Client.SendAsync(request, port));
        }
    }
    catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or IOException)
    { Console.WriteLine("Ошибка: " + error.Message); }
}
