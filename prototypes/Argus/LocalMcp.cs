using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace NightPrint;

public partial class Desk
{
    // Only aggregate counters leave the UI process. No paths, names, raw document
    // content, command execution, printers' network addresses or mutable operations.
    static readonly (string Name,string Description)[] AiTools =
    {
        ("nightprint_status", "Read current NightPrint mode, busy flag and aggregate queue counts."),
        ("nightprint_history", "Read print history counts grouped by date and outcome, for the last 30 days."),
        ("nightprint_usage", "Read aggregate sheet, monochrome and color counts for the last 30 days.")
    };
    static string AiPipe => PipeName + ".ReadOnly";
    CancellationTokenSource aiListener;
    DateTime? lastAccess;
    string lastClient;
    string LastAccessText => lastAccess.HasValue ? $"上次访问  {lastClient}  ·  {lastAccess:MM-dd HH:mm:ss}" : "本次启动后暂无访问";
    static string McpConfig => JsonSerializer.Serialize(new
    {
        mcpServers = new { nightprint = new { command = DesktopPath,args = new[] { "--mcp" } } }
    },new JsonSerializerOptions { WriteIndented=true });
    static string McpCommand => $"\"{DesktopPath}\" --mcp";

    void UpdateAiListener()
    {
        aiListener?.Cancel();
        aiListener?.Dispose();
        aiListener=null;
        if (!preferences.SetupDone || !preferences.AllowAi || reviewing) return;
        aiListener=new CancellationTokenSource();
        _=ListenAi(AiPipe,aiListener.Token);
    }

    string AggregateForAi(string tool,string client)
    {
        if(!preferences.SetupDone || !preferences.AllowAi) return null;
        var since=DateTime.Today.AddDays(-29);
        object result=tool switch
        {
            "nightprint_status"=> new { demo=!live,busy,files=docs.Count,selected=docs.Count(d=>d.Included),
                pages=docs.Sum(d=>(long)PrintedPages(d)),sheets=docs.Sum(d=>(long)PaperCount(d)) },
            "nightprint_history"=> new { days=30, demo=!live, totals=history.Where(e=>e.Simulated!=live && e.When>=since)
                .GroupBy(e=>new { day=e.When.ToString("yyyy-MM-dd"),outcome=e.State switch
                { "失败"=>"failed","已提交"=>"submitted","模拟完成"=>"simulated",_=>"other" } })
                .Select(g=>new {g.Key.day,g.Key.outcome,jobs=g.Count()}).ToArray() },
            "nightprint_usage"=> new { days=30,demo=!live,totals=usage.Where(e=>e.Demo!=live && e.Time>=since)
                .GroupBy(e=>e.Time.ToString("yyyy-MM-dd")).Select(g=>new {day=g.Key,
                    sheets=g.Sum(e=>(long)e.Sheets),mono=g.Sum(e=>(long)e.Black),color=g.Sum(e=>(long)e.Color)}).ToArray() },
            _=>null
        };
        if(result==null)return null;
        lastAccess=DateTime.Now;
        lastClient=new string((client??"").Where(c=>char.IsLetterOrDigit(c)||c is '.' or '-' or '_').Take(48).ToArray());
        if(string.IsNullOrWhiteSpace(lastClient))lastClient="MCP";
        if(aiStatusText!=null)aiStatusText.Text=LastAccessText;
        if(statusInSettings!=null)statusInSettings.Text=LastAccessText;
        return JsonSerializer.Serialize(result);
    }

    async Task ListenAi(string pipeName,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(3500);
                var data=new byte[768];
                await pipe.ReadExactlyAsync(data.AsMemory(0,2),deadline.Token).ConfigureAwait(false);
                int length=data[0]+data[1]*256;
                if(length<1 || length>data.Length)continue;
                await pipe.ReadExactlyAsync(data.AsMemory(0,length),deadline.Token).ConfigureAwait(false);
                var request=JsonSerializer.Deserialize<string[]>(data.AsSpan(0,length));
                if(request?.Length!=2)continue;
                var response=await Dispatcher.InvokeAsync(()=>stop.IsCancellationRequested?null:AggregateForAi(request[0],request[1]));
                if(response!=null)await pipe.WriteAsync(Encoding.UTF8.GetBytes(response),deadline.Token).ConfigureAwait(false);
            }
            catch(OperationCanceledException) { }
            catch(Exception) { if(!stop.IsCancellationRequested)await Task.Delay(180).ConfigureAwait(false); }
        }
    }

    static string RequestStats(string tool,string client,string endpoint=null)
    {
        try
        {
            using var pipe=new NamedPipeClientStream(".",endpoint??AiPipe,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            pipe.Connect(800);
            using var timeout=new CancellationTokenSource(4500);
            byte[] message=JsonSerializer.SerializeToUtf8Bytes(new[]{tool,client});
            if(message.Length>768)return null;
            pipe.WriteByte((byte)message.Length);pipe.WriteByte((byte)(message.Length>>8));
            pipe.Write(message);
            using var reader=new StreamReader(pipe,Encoding.UTF8);
            var result=reader.ReadToEndAsync(timeout.Token).GetAwaiter().GetResult();
            return string.IsNullOrEmpty(result)?null:result;
        }
        catch(Exception){return null;}
    }

    // stdio is deliberately independent of WPF startup, shell integration and the single-instance lock.
    static void ServeMcp()
    {
        using var input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false));
        using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"};
        bool initialized=false;
        string client="MCP";
        while(input.ReadLine() is string line)
        {
            object id=null;
            void Error(int code,string message)=>output.WriteLine(JsonSerializer.Serialize(new {jsonrpc="2.0",id,error=new {code,message}}));
            try
            {
                using var json=JsonDocument.Parse(line);
                var root=json.RootElement;
                if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("method",out var method)) {Error(-32600,"Invalid request");continue;}
                if(!root.TryGetProperty("id",out var identifier))continue;
                id=identifier.Clone();
                object result;
                root.TryGetProperty("params",out var args);
                if(method.GetString()=="initialize")
                {
                    string version=args.GetProperty("protocolVersion").GetString();
                    if(args.TryGetProperty("clientInfo",out var info) && info.TryGetProperty("name",out var name))
                        client=new string((name.GetString()??"MCP").Take(48).ToArray());
                    result=new {protocolVersion=version is "2024-11-05" or "2025-03-26" or "2025-06-18"?version:"2025-11-25",
                        capabilities=new {tools=new {listChanged=false}},serverInfo=new {name="nightprint",version=EditionVersion}};
                    initialized=true;
                }
                else if(method.GetString()=="ping")result=new {};
                else if(!initialized){Error(-32002,"Initialize first");continue;}
                else if(method.GetString()=="tools/list")
                    result=new {tools=AiTools.Select(t=>new {name=t.Name,description=t.Description,
                        inputSchema=new {type="object",properties=new {},additionalProperties=false},
                        annotations=new {readOnlyHint=true,destructiveHint=false,openWorldHint=false}})};
                else if(method.GetString()=="tools/call")
                {
                    string tool=args.GetProperty("name").GetString();
                    if(!AiTools.Any(t=>t.Name==tool) || args.TryGetProperty("arguments",out var a) &&
                        (a.ValueKind!=JsonValueKind.Object || a.EnumerateObject().Any()))
                    {Error(-32602,"Unknown tool or unsupported arguments");continue;}
                    string text=RequestStats(tool,client);
                    result=new {isError=text==null,content=new[]{new{type="text",text=text??"NightPrint 未运行或未允许 AI 访问。"}}};
                }
                else {Error(-32601,"Method not found");continue;}
                output.WriteLine(JsonSerializer.Serialize(new {jsonrpc="2.0",id,result}));
            }
            catch(JsonException){Error(-32700,"Parse error");}
            catch(Exception){Error(-32602,"Invalid parameters");}
        }
    }
}
