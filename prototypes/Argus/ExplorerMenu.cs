using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    const string MenuId = "PrintPile.AddToQueue";
    static readonly string[] menuTypes = "pdf png jpg jpeg bmp jpe jfif webp tif tiff gif emf wmf doc docx ppt pptx xls xlsx ods odp odt rtf csv txt".Split(' ');
    static IEnumerable<string> MenuKeys() => menuTypes.Select(ext => @"Software\Classes\SystemFileAssociations\." + ext)
        .Append(@"Software\Classes\Directory").Select(path => path + @"\shell\" + MenuId);
    static string MenuCommand => $"\"{DesktopPath}\" --enqueue \"%1\"";
    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int change, uint flags, IntPtr item1, IntPtr item2);

    static bool Registered(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path + @"\command");
        return string.Equals(key?.GetValue(null) as string,MenuCommand,StringComparison.OrdinalIgnoreCase);
    }

    static void RegisterMenu(bool install)
    {
        if (install && !File.Exists(DesktopPath)) throw new FileNotFoundException(DesktopPath);
        foreach (var path in MenuKeys())
        {
            if (!install)
            {
                if (Registered(path)) Registry.CurrentUser.DeleteSubKeyTree(path,false);
                continue;
            }
            using var verb = Registry.CurrentUser.CreateSubKey(path);
            verb.SetValue("", "加入夜印打印队列");
            verb.SetValue("Icon", $"\"{DesktopPath}\",0");
            verb.SetValue("MultiSelectModel","Document");
            verb.SetValue("NeverDefault","");
            using var command = verb.CreateSubKey("command");
            command.SetValue("", MenuCommand);
        }
        SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);
    }

    static string PipeName => "NightPrint.Queue." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        Encoding.UTF8.GetBytes(DesktopPath.ToUpperInvariant())))[..24];

    static bool ForwardFiles(string[] paths,string pipeName=null)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName??PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(12000);
            using var writer = new StreamWriter(pipe,new UTF8Encoding(false));
            foreach (string path in paths) writer.WriteLine(path);
            return true;
        }
        catch (Exception ex) { FileLogger.Write("右键传递失败 " + ex.Message); return false; }
    }

    readonly CancellationTokenSource pipeStop = new();
    readonly List<string> pendingPaths = new();
    readonly DispatcherTimer receiveDelay = new() { Interval = TimeSpan.FromMilliseconds(460) };

    async Task ListenForFiles(string pipeName=null)
    {
        while (!pipeStop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(pipeName??PipeName,PipeDirection.In,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(pipeStop.Token).ConfigureAwait(false);
                using var reader = new StreamReader(pipe,Encoding.UTF8);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(pipeStop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                var items = new List<string>();
                while (items.Count < 4096 && await reader.ReadLineAsync(deadline.Token).ConfigureAwait(false) is string line)
                    items.Add(line);
                await Dispatcher.InvokeAsync(() => EnqueuePaths(items));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (pipeStop.IsCancellationRequested) return;
                FileLogger.Write("右键接收失败 " + ex.Message);
                await Task.Delay(1000).ConfigureAwait(false);
            }
        }
    }

    void EnqueuePaths(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (Path.IsPathFullyQualified(path) && (Directory.Exists(path) ||
                menuTypes.Contains(Path.GetExtension(path).TrimStart('.'),StringComparer.OrdinalIgnoreCase))) pendingPaths.Add(path);
        if (pendingPaths.Count == 0) return;
        if (section==Section.Studio)
        {
            Title=$"夜印 NightPrint · 已接收 {pendingPaths.Count} 项，返回队列后添加";
            StatusNotice($"右键已接收 {pendingPaths.Count} 项，返回队列后添加。");
        }
        receiveDelay.Stop();
        receiveDelay.Start();
    }

    void DrainPaths(object sender, EventArgs e)
    {
        if (!IsLoaded || busy || applyingFit || Shade.Visibility == Visibility.Visible || pageDraftChanged ||
            section is Section.Advanced or Section.File or Section.Studio || editingRule != null) return;
        RestoreDesktop();
        Navigate(Section.Print);
        if (!live && Rules().Any(r=>r.Enabled))
        {
            receiveDelay.Stop();
            OpenDialog("切换到本机队列",510);
            Note($"已收到 {pendingPaths.Count} 项。切换后本机已有的文件夹监视规则将恢复运行，是否继续？");
            onDismiss=pendingPaths.Clear;
            DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
            Finish("继续",()=>{onDismiss=null;CloseDialog();SwitchMode(true);receiveDelay.Start();});
            return;
        }
        if (!live) SwitchMode(true);
        if (Shade.Visibility == Visibility.Visible) return;
        receiveDelay.Stop();
        var files = pendingPaths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        pendingPaths.Clear();
        Import(files);
    }
}
