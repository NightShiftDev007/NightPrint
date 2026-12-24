using System;
using System.Windows;
using System.Windows.Controls;

namespace NightPrint;

public partial class Desk
{
    void CopyAi(string value)
    {
        try { Clipboard.SetText(value); ClipboardResult("已复制到剪贴板"); }
        catch(Exception ex){ ClipboardResult(ex.Message); }
    }

    TextBlock copyStatus;
    void ClipboardResult(string message)
    {
        if(copyStatus?.IsVisible==true)copyStatus.Text=message;
        else StatusNotice(message);
    }

    void ToggleAi(bool allow)
    {
        if(reviewing)return;
        preferences.AllowAi=allow;
        SavePreferences();
        if(settingWarning!=null && allow)preferences.AllowAi=false;
        UpdateAiListener();
        DrawSection();
    }

    string AiInstruction => $"请将 NightPrint 添加为本机 MCP 服务器，名称 nightprint，传输方式 stdio，命令为 {DesktopPath}，参数为 --mcp。只添加此服务器，保留已有配置，并说明如何重新加载。";
    TextBlock statusInSettings;
    UIElement AiStatusRow()
    {
        var status=new StackPanel();
        status.Children.Add(T("访问状态",14));
        statusInSettings=T(LastAccessText,12,"Sub");
        status.Children.Add(statusInSettings);
        var row=new DockPanel();
        var badge=T(preferences.AllowAi?"已开启":"已关闭",13,preferences.AllowAi?"Green":"Sub",true);
        DockPanel.SetDock(badge,Dock.Right);
        row.Children.Add(badge);row.Children.Add(status);
        return row;
    }

    void AiDetails()
    {
        OpenDialog("AI 访问",680);
        var label=T(preferences.AllowAi?"已开启 · 仅限当前 Windows 用户":"已关闭 · 不允许读取数据",15,preferences.AllowAi?"Green":"Sub",true);
        ContentStack.Children.Add(label);
        aiStatusText=T(LastAccessText,13,"Sub");
        ContentStack.Children.Add(aiStatusText);
        Note("NightPrint 须保持运行。客户端通过本机 MCP 只读查询当前队列数量、近 30 天按日汇总的任务结果及打印用量。客户端名称由客户端自行报告。");
        Note("不返回文件名、路径、用户名、打印机地址或文档内容。不支持打印和修改设置。授权适用于本机当前用户下的所有 MCP 客户端。");
        var instruction=AiInstruction;
        void Block(string title,string value,params (string title,string value)[] buttons)
        {
            var row=new DockPanel { Margin=new Thickness(0,10,0,8) };
            var tools=Line();
            foreach(var item in buttons)
            {
                var b=ActionButton(item.title,()=>CopyAi(item.value));
                tools.Children.Add(b);
            }
            DockPanel.SetDock(tools,Dock.Right);
            row.Children.Add(tools);
            row.Children.Add(T(title,15,"Ink",true));
            ContentStack.Children.Add(row);
            ContentStack.Children.Add(new TextBox{Text=value,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                Background=B("Control"),Foreground=B("Ink"),Padding=new Thickness(10),FontSize=13,BorderBrush=B("Line")});
        }
        Block("交给 AI 配置",instruction,("复制指令",instruction));
        Block("客户端配置",McpCommand,("复制配置",McpConfig),("复制命令",McpCommand));
        Note("客户端可能把查询结果发送给其模型服务。关闭访问后，后续查询立即停止，已返回的内容无法收回。");
        copyStatus=T("",13,"Blue");ContentStack.Children.Add(copyStatus);
        Finish("完成",CloseDialog);
    }
}
