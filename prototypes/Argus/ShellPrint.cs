using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace NightPrint;

public partial class Desk
{
    // Only the existing, regular print verb of a file association is eligible.
    // Never change UserChoice, the open verb, printto, application defaults or HKLM.
    const string PrintBackup = @"Software\NightShiftDev007\NightPrint\PrintVerbs";
    const string UserClasses = @"Software\Classes";
    static readonly Regex SimpleId = new(@"^[a-zA-Z0-9][a-zA-Z0-9._-]{0,180}$");
    sealed record Verb(string Id, string[] Types, string Original, string Open, bool Owned);

    [DllImport("shlwapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int AssocQueryStringW(uint flags,uint what,string ext,string verb,StringBuilder text,ref uint length);
    static string ResolveVerb(string extension,string verb)
    {
        uint length=32768;
        var output=new StringBuilder((int)length);
        return AssocQueryStringW(0,1,"."+extension,verb,output,ref length)==0 ? output.ToString() : null;
    }

    static string ProgId(string ext)
    {
        using var user=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\."+ext+@"\UserChoice");
        using var fallback=Registry.ClassesRoot.OpenSubKey("."+ext);
        return (user?.GetValue("ProgId")??fallback?.GetValue("")) as string;
    }

    static string VerbPath(string id)
    {
        if (id==null || !SimpleId.IsMatch(id) || !id.Contains('.') || id.StartsWith("AppX",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("不支持的文件类型关联。");
        return id+@"\shell\print\command";
    }

    static string Raw(RegistryKey key)=>key?.GetValue("",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    static bool SameCommand(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static string[] ManagedVerbs(string backup=PrintBackup)
    {
        using var root=Registry.CurrentUser.OpenSubKey(backup);
        if (root==null) return Array.Empty<string>();
        return root.GetSubKeyNames().Where(id=>
        {
            using var saved=root.OpenSubKey(id);
            return SameCommand(saved?.GetValue("Owner") as string,MenuCommand);
        }).ToArray();
    }

    static IEnumerable<Verb> DetectVerbs()
    {
        var managed=ManagedVerbs();
        foreach(var group in menuTypes.GroupBy(ProgId,StringComparer.OrdinalIgnoreCase))
        {
            var id=group.Key;
            if(string.IsNullOrEmpty(id) || !SimpleId.IsMatch(id) || !id.Contains('.') || id.StartsWith("AppX",StringComparison.OrdinalIgnoreCase))continue;
            using var print=Registry.ClassesRoot.OpenSubKey(id+@"\shell\print");
            using var cmd=Registry.ClassesRoot.OpenSubKey(VerbPath(id));
            string raw=Raw(cmd);
            if(print==null || cmd==null || string.IsNullOrWhiteSpace(raw) ||
                !Regex.IsMatch(raw,@"%(1|L)",RegexOptions.IgnoreCase) ||
                print.GetSubKeyNames().Any(n=>!n.Equals("command",StringComparison.OrdinalIgnoreCase)) ||
                print.GetValueNames().Any(n=>new[]{"ExplorerCommandHandler","DelegateExecute","LegacyDisable","ProgrammaticAccessOnly","ExtendedSubCommandsKey","SubCommands"}.Contains(n,StringComparer.OrdinalIgnoreCase)) ||
                cmd.GetValueNames().Any(n=>n!="") || cmd.SubKeyCount!=0)continue;
            string open=ResolveVerb(group.First(),"open");
            if (string.IsNullOrEmpty(open) || group.Any(ext=>string.IsNullOrWhiteSpace(ResolveVerb(ext,"print"))))continue;
            bool owned=managed.Contains(id,StringComparer.OrdinalIgnoreCase) && SameCommand(raw,MenuCommand);
            if (!owned && raw.Contains("--enqueue",StringComparison.OrdinalIgnoreCase))continue;
            yield return new Verb(id,group.ToArray(),raw,open,owned);
        }
    }

    static void ClaimVerb(Verb item,string classes=UserClasses,string backup=PrintBackup)
    {
        string path=classes+@"\"+VerbPath(item.Id);
        using var old=Registry.CurrentUser.OpenSubKey(path);
        string previous=Raw(old);
        if (previous!=null && !SameCommand(previous,item.Original))throw new IOException("原打印命令已变化，请刷新。");
        if (SameCommand(previous,MenuCommand))return;
        using(var saved=Registry.CurrentUser.CreateSubKey(backup+@"\"+item.Id))
        {
            if (saved.GetValue("Owner") is string owner && !SameCommand(owner,MenuCommand))
                throw new IOException("已有另一安装目录管理此关联。");
            saved.SetValue("Local",previous!=null?1:0);
            saved.SetValue("Original",previous??"");
            saved.SetValue("Kind",previous!=null?(int)old.GetValueKind(""):(int)RegistryValueKind.String);
            saved.SetValue("Owner",MenuCommand);
            saved.Flush();
        }
        using var target=Registry.CurrentUser.CreateSubKey(path);
        if(!SameCommand(Raw(target),previous))throw new IOException("打印关联已变化。");
        target.SetValue("",MenuCommand,RegistryValueKind.String);
    }

    static void RestoreVerb(string id,string classes=UserClasses,string backup=PrintBackup)
    {
        string path=classes+@"\"+VerbPath(id);
        string record=backup+@"\"+id;
        using(var saved=Registry.CurrentUser.OpenSubKey(record))
        {
            if(!SameCommand(saved?.GetValue("Owner") as string,MenuCommand))return;
            using var cmd=Registry.CurrentUser.OpenSubKey(path,true);
            // An Office update or another user choice wins over a stale backup.
            if(SameCommand(Raw(cmd),MenuCommand))
            {
                if(saved.GetValue("Local") is 1)
                {
                    var kind=saved.GetValue("Kind") is 2?RegistryValueKind.ExpandString:RegistryValueKind.String;
                    cmd.SetValue("",(string)saved.GetValue("Original"),kind);
                }
                else cmd.DeleteValue("",false);
            }
        }
        Registry.CurrentUser.DeleteSubKey(record,false);
        foreach (var key in new[]{path,classes+@"\"+id+@"\shell\print",classes+@"\"+id+@"\shell",classes+@"\"+id})
        {
            using(var check=Registry.CurrentUser.OpenSubKey(key))
                if(check==null || check.SubKeyCount!=0 || check.ValueCount!=0)break;
            Registry.CurrentUser.DeleteSubKey(key,false);
        }
    }

    static void ReleasePrintVerbs()
    {
        foreach(var id in ManagedVerbs())RestoreVerb(id);
        SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);
    }

    static string[] ApplyPrintVerbs(Verb[] requested)
    {
        if(!File.Exists(DesktopPath))throw new FileNotFoundException(DesktopPath);
        var skipped=new List<string>();
        foreach(var id in ManagedVerbs())
            if (!requested.Any(r=>r.Id==id && r.Owned))RestoreVerb(id);
        foreach(var item in requested.Where(r=>!r.Owned))
        {
            try
            {
                using var current=Registry.ClassesRoot.OpenSubKey(VerbPath(item.Id));
                if (!SameCommand(Raw(current),item.Original) || item.Types.Any(ext=>!SameCommand(ProgId(ext),item.Id)))
                    throw new IOException("文件关联已变化");
                ClaimVerb(item);
                SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);
                if (item.Types.Any(ext=>!SameCommand(ResolveVerb(ext,"print"),MenuCommand)) ||
                    !SameCommand(ResolveVerb(item.Types[0],"open"),item.Open))
                    throw new IOException("系统未采用新命令");
            }
            catch(Exception ex)
            {
                RestoreVerb(item.Id);
                skipped.Add(string.Join(" / ",item.Types)+"  ·  "+ex.Message);
            }
        }
        SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);
        return skipped.ToArray();
    }

    void PrintVerbSettings(bool enable)
    {
        if(reviewing)return;
        try
        {
            if(!enable)
            {
                ReleasePrintVerbs();
                DrawSection();
                return;
            }
            var records=DetectVerbs().ToArray();
            var options=new List<(CheckBox Check,Verb Entry)>();
            OpenDialog("接管系统右键「打印」",590);
            Note("仅对所选关联组生效。点击「打印」会加入 NightPrint 本机队列，仍需确认打印。共用同一程序关联的扩展名会一起变化。");
            Note("不更改双击打开方式、默认打印机或应用内 Ctrl+P。调用系统 print 命令的其他程序也可能受影响。");
            bool first=ManagedVerbs().Length==0;
            foreach(var entry in records)
            {
                var label=string.Join(" / ",entry.Types).ToUpperInvariant()+"    ·    "+entry.Id;
                var check=new CheckBox{Content=label,IsChecked=entry.Owned||first,Margin=new Thickness(0,5,0,5)};
                options.Add((check,entry));
                ContentStack.Children.Add(check);
            }
            Note(records.Length==0?"未检测到可接管的常规命令。可使用独立的「加入 NightPrint 打印队列」菜单。":
                "未列出的类型由系统或专用处理程序管理。关闭开关时会还原原命令，保留其他软件后续做的修改。");
            DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
            if(records.Length>0)Finish("应用所选类型",()=>
            {
                try
                {
                    var problems=ApplyPrintVerbs(options.Where(pair=>pair.Check.IsChecked==true).Select(pair=>pair.Entry).ToArray());
                    CloseDialog();
                    DrawSection();
                    if(problems.Length>0)Message("部分类型未接管",string.Join("\n",problems));
                }
                catch(Exception ex){Message("无法更新系统打印入口",ex.Message);DrawSection();}
            });
        }
        catch(Exception ex){Message("无法设置系统打印入口",ex.Message);DrawSection();}
    }
}
