using CarService.Server;
using System.Text;

Console.OutputEncoding=Encoding.UTF8;
int port;
if(!int.TryParse(args.Length>0 ? args[0] : Environment.GetEnvironmentVariable("SERVER_PORT") ?? "5009",out port) || port<1 || port>65535)
{ Console.Error.WriteLine("Ошибка конфигурации: SERVER_PORT должен быть от 1 до 65535."); Environment.ExitCode=1; return; }
string folder=args.Length>1 ? args[1] : Environment.GetEnvironmentVariable("DATA_DIR") ?? Path.Combine(AppContext.BaseDirectory,"data");
using var stop=new CancellationTokenSource();
Console.CancelKeyPress+=(_,e)=> {e.Cancel=true;stop.Cancel();};
void Log(string message)=>Console.WriteLine($"[{DateTimeOffset.UtcNow:O}] {message}");
Log("Application mode: "+(Environment.GetEnvironmentVariable("APP_MODE") ?? "default")+"; Instance: "+Environment.MachineName);
Log("Build version: "+(Environment.GetEnvironmentVariable("APP_VERSION") ?? "local"));
Log("Release: lab10-v3");
var storage=new ReplicatedStorage(Path.Combine(folder,"primary.db"),Path.Combine(folder,"replica.db"),Log);
var events=new PubSubSystem(args.Contains("--demo"),Log,stop.Token);
var cluster=new ConsensusCluster(Log);
await cluster.CheckAsync(true,stop.Token);
var eventWorker=events.RunAsync(stop.Token);
var nodeWorker=cluster.RunAsync(stop.Token);
Log("ЛР10 v3: 5 логических узлов внутри каждого сервера, большинство=3/5. Каталог БД: "+Path.GetFullPath(folder));
try { await new Server(new RequestHandler(storage,events,cluster),port).RunAsync(stop.Token); }
catch(System.Net.Sockets.SocketException error) { Console.Error.WriteLine("Ошибка запуска сервера (порт занят или недоступен): "+error.Message); Environment.ExitCode=1; }
finally { stop.Cancel(); await Task.WhenAll(eventWorker,nodeWorker); }
