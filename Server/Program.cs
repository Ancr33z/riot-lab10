using CarService.Server;
using System.Text;

Console.OutputEncoding=Encoding.UTF8;
int port;
if(!int.TryParse(args.Length>0 ? args[0] : Environment.GetEnvironmentVariable("SERVER_PORT") ?? "5009",out port) || port<1 || port>65535)
{ Console.Error.WriteLine("РћС€РёР±РєР° РєРѕРЅС„РёРіСѓСЂР°С†РёРё: SERVER_PORT РґРѕР»Р¶РµРЅ Р±С‹С‚СЊ РѕС‚ 1 РґРѕ 65535."); Environment.ExitCode=1; return; }
string folder=args.Length>1 ? args[1] : Environment.GetEnvironmentVariable("DATA_DIR") ?? Path.Combine(AppContext.BaseDirectory,"data");
using var stop=new CancellationTokenSource();
Console.CancelKeyPress+=(_,e)=> {e.Cancel=true;stop.Cancel();};
void Log(string message)=>Console.WriteLine($"[{DateTimeOffset.UtcNow:O}] {message}");
Log("Application mode: "+(Environment.GetEnvironmentVariable("APP_MODE") ?? "default")+"; Instance: "+Environment.MachineName);
Log("Build version: "+(Environment.GetEnvironmentVariable("APP_VERSION") ?? "local"));
var storage=new ReplicatedStorage(Path.Combine(folder,"primary.db"),Path.Combine(folder,"replica.db"),Log);
var events=new PubSubSystem(args.Contains("--demo"),Log,stop.Token);
var cluster=new ConsensusCluster(Log);
await cluster.CheckAsync(true,stop.Token);
var eventWorker=events.RunAsync(stop.Token);
var nodeWorker=cluster.RunAsync(stop.Token);
Log("Р›Р 10 v1: 5 Р»РѕРіРёС‡РµСЃРєРёС… СѓР·Р»РѕРІ РІРЅСѓС‚СЂРё РєР°Р¶РґРѕРіРѕ СЃРµСЂРІРµСЂР°, Р±РѕР»СЊС€РёРЅСЃС‚РІРѕ=3/5. РљР°С‚Р°Р»РѕРі Р‘Р”: "+Path.GetFullPath(folder));
try { await new Server(new RequestHandler(storage,events,cluster),port).RunAsync(stop.Token); }
catch(System.Net.Sockets.SocketException error) { Console.Error.WriteLine("РћС€РёР±РєР° Р·Р°РїСѓСЃРєР° СЃРµСЂРІРµСЂР° (РїРѕСЂС‚ Р·Р°РЅСЏС‚ РёР»Рё РЅРµРґРѕСЃС‚СѓРїРµРЅ): "+error.Message); Environment.ExitCode=1; }
finally { stop.Cancel(); await Task.WhenAll(eventWorker,nodeWorker); }
