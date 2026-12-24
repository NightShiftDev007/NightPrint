using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static readonly (Kit Id,string Title,string Description,string Icon)[] kits={
        (Kit.Sets,"整套打印","按文件、整套或分组出纸","\uE8C8"),
        (Kit.Grid,"跨文件拼版","多张图片与文档共用一张纸","\uECA5"),
        (Kit.Layout,"精确尺寸","毫米边距、对齐与位置微调","\uE9A6"),
        (Kit.Proof,"试打","先打当前页、纸张、文件或整套","\uE8A5"),
        (Kit.Resume,"续打与补打","从指定位置继续或补打正反面","\uE72C"),
        (Kit.Manual,"手动双面","分两次送纸，支持逆序与校准","\uE8EB"),
        (Kit.Invoice,"发票打印","去白边、拼纸、查重与汇总","\uE8A1"),
        (Kit.Card,"证件打印","正反面、透视校正与用途水印","\uE8D4"),
        (Kit.Photo,"照片排版","证件照、标准相片与自定义尺寸","\uEB9F"),
        (Kit.Edit,"页面编排","调整顺序、拆页、裁剪与交错合并","\uE8B1"),
        (Kit.Stamp,"水印与页码","文字图片水印、页眉与连续页码","\uE8D2"),
        (Kit.Book,"封面与目录","按章节编目，生成文件分隔页","\uE8F1"),
        (Kit.Pdf,"PDF 合并与导出","保留文字层、书签与常用表单","\uEA90"),
        (Kit.Ocr,"离线 OCR","读取当前页，复制或保存文字","\uE8C1"),
        (Kit.Devices,"打印机管理","设备状态、默认参数与系统队列","\uE749"),
        (Kit.Dispatch,"分配打印机","按文件、分组和纸张分流","\uE8AB"),
        (Kit.Calibration,"打印校准","测试页、进纸方向与位置校准","\uE9D9"),
        (Kit.Usage,"打印用量","查看纸张、黑白和彩色面数","\uE9D2"),
        (Kit.Explorer,"Windows 右键菜单","在资源管理器中添加文件和目录","\uE8B7")
    };
    string KitTitle(Kit id)=>kits.First(k=>k.Id==id).Title;

    void RenderTools()
    {
        int included=docs.Count(d=>d.Included);
        var page=PageLayout("打印工具箱",live?$"本机队列已勾选 {included} 个文件  ·  工具只修改排版副本":$"演示队列已勾选 {included} 个文件  ·  试用工具不会出纸",
            Line(ActionButton("添加文件",()=>{Navigate(Section.Print);AddFiles();},"\uE710"),ActionButton("返回队列",()=>Navigate(Section.Print),"\uE72B")));
        var list=new StackPanel();
        page.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        string query=Query.Text.Trim();
        int matchesCount=0;
        void SectionBlock(string name,string tone,params Kit[] ids)
        {
            var items=ids.Select(id=>kits.First(k=>k.Id==id)).Where(k=>
                (name+k.Title+k.Description+Local(k.Title)).Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            if (items.Length==0) return;
            matchesCount+=items.Length;
            var heading=T(name,14,"Sub",true);
            heading.Margin=new Thickness(8,7,0,6);
            list.Children.Add(heading);
            var area=new System.Windows.Controls.Primitives.UniformGrid{Columns=4,Margin=new Thickness(0,0,8,0)};
            list.Children.Add(area);
            foreach(var item in items)
            {
                var content=new DockPanel();
                var glyph=I(item.Icon,20,tone);
                glyph.HorizontalAlignment=Center;
                content.Children.Add(new Border {Child=glyph,Width=38,Height=38,Margin=new Thickness(0,0,12,0),
                    CornerRadius=new CornerRadius(9),Background=B("Control"),VerticalAlignment=Middle});
                var info=new StackPanel{VerticalAlignment=Middle};
                info.Children.Add(T(item.Title,15,"Ink",true));
                var detail=T(item.Description,12,"Sub");
                detail.Margin=new Thickness(0,5,0,0);
                info.Children.Add(detail);content.Children.Add(info);
                var b=Btn(content,()=>OpenStudio(item.Id),item.Description);
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Padding=new Thickness(14,0,12,0);b.Background=B("Surface");b.BorderBrush=B("Line");
                b.Margin=new Thickness(5);b.Height=80;
                area.Children.Add(b);
            }
        }
        SectionBlock("打印与排版","Blue",Kit.Sets,Kit.Grid,Kit.Layout,Kit.Edit,Kit.Proof,Kit.Resume,Kit.Manual,Kit.Dispatch);
        SectionBlock("办公工具","Purple",Kit.Invoice,Kit.Card,Kit.Photo,Kit.Stamp,Kit.Book,Kit.Pdf,Kit.Ocr);
        SectionBlock("设备与管理","Green",Kit.Devices,Kit.Calibration,Kit.Usage,Kit.Explorer);
        if (matchesCount==0) list.Children.Add(EmptyPage("\uE721","没有匹配的工具","换个关键词试试","清除搜索",Query.Clear));
    }

    void MenuSettings()
    {
        OpenDialog("Windows 右键菜单",520);
        bool installed=!reviewing && MenuKeys().All(Registered);
        Note(installed?"当前用户已启用「加入 NightPrint 打印队列」。":"当前程序尚未注册右键菜单。");
        Note("支持文档、图片和文件夹。Windows 11 可在「显示更多选项」中找到。文件加入本机队列后需要手动确认打印。");
        Note(DesktopPath);
        DialogFooter.Children.Add(ActionButton("关闭",CloseDialog));
        Finish(installed?"移除菜单":"启用菜单",()=>
        {
            if (reviewing) return;
            try { RegisterMenu(!installed);MenuSettings(); }
            catch(Exception ex){ Message("菜单设置失败",ex.Message); }
        });
    }

    void OpenStudio(Kit tool,bool useCurrent=false)
    {
        if (busy || applyingFit) return;
        if (tool==Kit.Explorer) {MenuSettings();return;}
        if (tool==Kit.Devices) {DeviceCenter();return;}
        if (tool==Kit.Usage) {ShowUsage();return;}
        if (tool==Kit.Calibration) {Calibration(DeviceLabel);return;}
        if (section!=Section.Print) Navigate(Section.Print);
        if (ReviewPageDraft(()=>OpenStudio(tool))) return;
        if (tool==Kit.Pdf) { ExportDialog(false);return; }
        if (tool==Kit.Ocr)
        {
            if (current?.File!=null && (current.Picture || current.IsPagePreview)) InspectText(current,current.Page);
            else Message("离线 OCR","请先在队列中选择实际图片或 PDF 文件，再点击预览栏 OCR。");
            return;
        }
        if (tool==Kit.Resume && !useCurrent && live && !reviewing && File.Exists(LayoutPath)){ResumeSaved();return;}
        if (tool==Kit.Resume && !useCurrent && studio?.Local==live && studio.Sent.Count>0 && studio.Items.All(p=>docs.Contains(p.Doc)))
        {
            Navigate(Section.Studio);
            return;
        }
        var selected=docs.Where(d=>d.Included).ToList();
        if (!CheckRanges(selected)) return;
        if (selected.Count==0) {Message(KitTitle(tool),"请先在队列中勾选需要处理的文件。");return;}
        if (live && (tool is Kit.Photo or Kit.Card) && selected.All(d=>!d.Picture && !d.IsPagePreview))
        {Message(KitTitle(tool),"请先选择图片或已转换的文档。");return;}
        try
        {
            studio=MakeStudio(tool,selected);

            if (tool==Kit.Proof && current!=null)
                studio.Selected=Math.Max(0,studio.Items.FindIndex(p=>p.Doc==current && p.Page==current.Page));
            Navigate(Section.Studio);
            if(tool==Kit.Proof)ShowLeaf(studio);
            if(studio.Settings.Trim && studio.Items.Any(l=>l.Doc.File!=null))DetectAll(studio,tool==Kit.Card);
        }
        catch(Exception ex) {Message("无法创建排版",ex.Message);}
    }

}
