using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    async void InspectText(Document doc,int index,bool force = false)
    {
        if (busy || applyingFit || doc != current) return;
        using var stop = new CancellationTokenSource();
        BeginWork("离线文字识别");
        Note(doc.Name);
        Note("在本机识别简体中文和英文，文件不会上传。");
        Finish("取消",stop.Cancel);
        try
        {
            var result = await Task.Run(() =>
            {
                using var reader = new OfflineOcr(stop.Token);
                return reader.Read(doc,index,force);
            },stop.Token);
            EndWork();
            if (!stop.IsCancellationRequested) ShowText(doc,index,result);
        }
        catch (OperationCanceledException) { EndWork(); }
        catch (Exception ex) { EndWork(); Message("无法读取文字",ex.Message); }
    }

    void SaveOcrText(Document doc,string target,string text)
    {
        if (!target.EndsWith(".txt",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFullPath(doc.File),Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase) ||
            docs.Exists(d => d.File != null && string.Equals(Path.GetFullPath(d.File),Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase)))
            throw new IOException(Local("请另选 TXT 文件名。"));
        File.WriteAllText(target,text,new UTF8Encoding(true));
    }

    void ShowText(Document doc,int index,OfflineOcr.Result result)
    {
        OpenDialog("离线文字识别",660);
        var caption = T(doc.Name + (doc.Picture ? "" : preferences.English ? $"   ·   Page {index+1}" : $"   ·   第 {index+1} 页"),14,"Ink",true);
        caption.ToolTip = doc.Name;
        ContentStack.Children.Add(caption);
        bool empty = string.IsNullOrWhiteSpace(result.Text);
        Note(empty ? "未识别到文字，请检查图片清晰度和文字方向。" : result.Existing ?
            "已读取原有文字层。如页面还包含图片文字，可选择重新识别。" : "识别完成，请核对人名、数字和标点。可直接选择并复制部分文字。");
        if (!empty)
        {
            var text = new TextBox
            {
                IsReadOnly = true, Text = result.Text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MinHeight = 170, MaxHeight = 320, Padding = new Thickness(14), FontSize = 15, Background = B("Control"),
                Foreground = B("Ink"), BorderBrush = B("Line"), VerticalContentAlignment = VerticalAlignment.Top
            };
            ContentStack.Children.Add(text);
            var status = T("",12,"Green");
            status.Margin = new Thickness(0,6,0,0);
            ContentStack.Children.Add(status);
            DialogFooter.Children.Add(ActionButton("复制全部", () =>
            {
                try { Clipboard.SetText(result.Text); status.Text = Local("文字已复制"); }
                catch (Exception ex) { status.Foreground = B("Orange"); status.Text = ex.Message; }
            }));
            DialogFooter.Children.Add(ActionButton("保存 TXT", () =>
            {
                var picker = new SaveFileDialog
                {
                    FileName = Path.GetFileNameWithoutExtension(doc.Name) + $"-{index+1}-OCR.txt",
                    DefaultExt = ".txt", Filter = "Text|*.txt"
                };
                if (picker.ShowDialog(this) != true) return;
                try
                {
                    SaveOcrText(doc,picker.FileName,result.Text);
                    status.Foreground = B("Green");
                    status.Text = picker.FileName;
                }
                catch (Exception ex) { status.Foreground = B("Orange"); status.Text = ex.Message; }
            }));
        }
        if (result.Existing) DialogFooter.Children.Add(ActionButton("重新识别",() => InspectText(doc,index,true)));
        Finish("完成",CloseDialog);
    }
}
