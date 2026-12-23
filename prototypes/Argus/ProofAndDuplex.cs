using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static Face PartialFace(Face f,IEnumerable<Placed> slots)
    {
        var copy=new Face{Options=f.Options,Width=f.Width,Height=f.Height,Device=f.Device,Set=f.Set,Copy=f.Copy,Index=f.Index,
            Total=f.Total,Sheet=f.Sheet,Back=f.Back,Title=f.Title,Subtitle=f.Subtitle,Entries=f.Entries,Pad=f.Pad};
        copy.Cells.AddRange(slots);
        return copy;
    }

    static List<Face> Trial(Studio m,int option)
    {
        var focus=m.Current;
        if(focus==null)return new();
        if(option==0)
        {
            var leaf=m.Items.Count>0?m.Items[Math.Clamp(m.Selected,0,m.Items.Count-1)]:null;
            var cell=focus.Cells.FirstOrDefault(c=>ReferenceEquals(c.Source,leaf))??focus.Cells.FirstOrDefault();
            return new(){cell==null || focus.Cells.Count==1?focus:PartialFace(focus,new[]{cell})};
        }
        if(option==1)return m.Faces.Where(f=>f.Sheet==focus.Sheet).ToList();
        if(option==2)
        {
            var doc=focus.Sources.FirstOrDefault();
            return m.Faces.Where(f=>f.Copy==focus.Copy && f.Set==focus.Set && f.Sources.Contains(doc)).Select(f=>
                f.Cells.All(c=>c.Source.Doc==doc)?f:PartialFace(f,f.Cells.Where(c=>c.Source.Doc==doc))).ToList();
        }
        if(option==3)return m.Faces.Where(f=>f.Set==focus.Set).ToList();
        return m.Faces.Where(f=>!m.Sent.Contains(f.Index)).ToList();
    }

    void ReprintSheet(Studio m)
    {
        if(m.Current!=null && !m.Invalid)CheckSheets(m,Trial(m,1),"补打当前纸张");
    }

    void RangeDialog(Studio m)
    {
        if(m.Current==null || m.Invalid)return;
        OpenDialog("试打、补打与续打",570);
        Note($"第 {m.Current.Sheet} 张 · 输出第 {m.Current.Index} 面   {m.Current.Label}\n整批共 {m.Faces.Count} 面，记录已发送 {m.Sent.Count} 面。卡纸后请按实际出纸位置修正。");
        var labels=new[]{"试打当前页","试打当前纸张（含背面）","试打当前文件一份","试打当前整套","继续未发送部分","按输出面范围补打","按纸张范围补打","从第几套开始","从指定文件开始","按原文件页码补打","补打上一张纸"};
        var kind=Dropdown("打印范围",labels,m.Tool==Kit.Resume||m.Sent.Count>0?4:0);
        var raw=new TextBox{Text=(m.Faces.FirstOrDefault(f=>!m.Sent.Contains(f.Index))?.Index??1).ToString(),Width=245};
        ControlRow("范围或起点",raw);
        var docsInOrder=m.Faces.SelectMany(f=>f.Sources).Distinct().ToArray();
        var file=Dropdown("选择文件",docsInOrder.Select(d=>d.Name).ToArray(),Math.Max(0,Array.IndexOf(docsInOrder,m.Current.Sources.FirstOrDefault())));
        var hint=T("",13,"Sub");hint.TextWrapping=TextWrapping.Wrap;ContentStack.Children.Add(hint);
        void Update()
        {
            raw.IsEnabled=kind.SelectedIndex is 5 or 6 or 7 or 9;
            file.IsEnabled=kind.SelectedIndex is 8 or 9;
            hint.Text=kind.SelectedIndex switch
            {
                5 or 6 or 9=>"支持 1-3,5。单独选中背面时从新纸张正面输出。按原页选择时，保留该页在拼版中的位置。",
                4=>"仅跳过在本次计划中已确认使用或已提交的完整面，修改排版后需重新核对。",
                7=>"填写起始套数，包含该套及后续所有套。",
                _=>"将先显示核对清单。试打后可选择是否计入本批，避免重复。"
            };
        }
        kind.SelectionChanged+=(_,_)=>Update();Update();
        DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
        Finish("核对范围",()=>
        {
            int selected=kind.SelectedIndex;
            var plan=Trial(m,selected);
            if(selected is 5 or 6 or 9)
            {
                var d=docsInOrder.ElementAtOrDefault(file.SelectedIndex);
                int max=selected==5?m.Faces.Count:selected==6?m.Faces[^1].Sheet:d?.Count??0;
                var verdict=RangeVerdict.Build(raw.Text,max);
                if(verdict.Mark!=RangeMark.Ok){hint.Text=$"请输入 1 到 {max} 之间的有效范围。";return;}
                var pages=verdict.Pages.ToHashSet();
                if(selected==9)
                {
                    plan=new();
                    foreach(var face in m.Faces)
                    {
                        var cells=face.Cells.Where(c=>c.Source.Doc==d&&pages.Contains(c.Source.Page+1)).ToArray();
                        if(cells.Length>0)plan.Add(cells.Length==face.Cells.Count?face:PartialFace(face,cells));
                    }
                }
                else plan=m.Faces.Where(f=>pages.Contains(selected==5?f.Index:f.Sheet)).ToList();
            }
            else if(selected==7)
            {
                if(!int.TryParse(raw.Text,out int start)||start<1||start>m.Settings.Sets){hint.Text="起始套数无效。";return;}
                plan=m.Faces.Where(f=>f.Set>=start).ToList();
            }
            else if(selected==8)plan=m.Faces.SkipWhile(f=>!f.Sources.Contains(docsInOrder.ElementAtOrDefault(file.SelectedIndex))).ToList();
            else if(selected==10)plan=m.Faces.Where(f=>f.Sheet==Math.Max(1,m.Current.Sheet-1)).ToList();
            if(plan.Count==0){hint.Text="所选范围没有可打印的内容。";return;}
            CheckSheets(m,plan,labels[selected],selected<=3);
        });
    }

    static List<Face> ManualPass(Studio m,bool backs)
    {
        var result=m.Faces.GroupBy(f=>f.Sheet).Select(g=>backs?g.Skip(1).FirstOrDefault()??BlankBack(g.First()):g.First()).ToList();
        if(backs && m.ManualReverse)result.Reverse();
        return result;
    }

    void ManualDialog(Studio m)
    {
        if(m.Current==null||m.Invalid)return;
        if(m.Faces.Select(f=>(f.Device,f.Width,f.Height)).Distinct().Count()!=1)
        {Message("手动双面","请使用相同纸张、方向和打印机，分批处理其余纸张。");return;}
        var profile=Profile(m.Current.Device);
        OpenDialog("手动双面打印",600);
        var front=ManualPass(m,false);
        bool second=m.Fronts.Count==front.Count;
        Note($"共 {front.Count} 张纸    ·    正面已提交 {m.Fronts.Count} 张    ·    背面含 {ManualPass(m,true).Count(x=>x.Pad)} 张占位空白");
        var illustration=Line();
        illustration.HorizontalAlignment=Center;
        void Card(string value)
        {
            var text=T(value,15,"#223344",true);text.TextAlignment=TextAlignment.Center;
            var sheet=new Border{Child=text,Background=Brushes.White,Width=100,Height=115,Margin=new Thickness(16,6,16,10)};
            illustration.Children.Add(sheet);
        }
        Card("↑\n正面 1");
        illustration.Children.Add(I("\uE72A",22,"Blue"));
        Card(profile.Short?"↓\n背面 2":"↑\n背面 2");
        ContentStack.Children.Add(illustration);
        Note(second?"请先确认所有正面已实际出纸，再按校准结果放回纸叠。保持顺序，不要漏掉留白纸。":"第一步只发送正面。请使用测试页确认进纸方向，不要在完成前取出纸叠。");
        Note((profile.PrintedUp?"已打印面朝上":"已打印面朝下")+"放回 · "+(profile.Short?"沿短边翻转":"沿长边翻转"));
        var p=new PanelBuilder(this,ContentStack,()=>{});
        p.Flag("背面逆序送纸",profile.Reverse,v=>profile.Reverse=v);
        p.Flag("背面额外旋转 180°",profile.Turn,v=>profile.Turn=v);
        DialogFooter.Children.Add(ActionButton("返回",CloseDialog));
        DialogFooter.Children.Add(ActionButton("校准",()=>Calibration(m.Current.Device)));
        if(second)DialogFooter.Children.Add(ActionButton("重打正面",()=>{m.Fronts.Clear();m.Backs.Clear();ManualDialog(m);}));
        Finish(second?"已放回纸张，核对背面":"核对正面",()=>
        {
            m.ManualReverse=profile.Reverse;m.ManualRotate=profile.Turn;m.ManualShort=profile.Short;
            SavePreferences();
            var plan=ManualPass(m,second).Where(f=>second?!m.Backs.Contains(f.Sheet):!m.Fronts.Contains(f.Sheet)).ToList();
            CheckSheets(m,plan,second?"手动双面 · 背面":"手动双面 · 正面",manual:second?2:1);
        });
    }

    void Calibration(string name)
    {
        OpenDialog("打印测试与校准",560);
        Note(name);
        var settings=Profile(name);
        var draft=settings.X;var vertical=settings.Y;
        bool reverse=settings.Reverse,up=settings.PrintedUp,rotate=settings.Turn,shortSide=settings.Short;
        var p=new PanelBuilder(this,ContentStack,()=>{});
        p.Help("在空白纸进纸端做记号，再试打方向页。核对记号与纸上箭头，按本机走纸方式设置背面顺序。测量偏差后填入反向修正量。");
        p.Pair("左右 / 上下补偿 mm",draft,vertical,v=>draft=v,v=>vertical=v,-20,20);
        p.Flag("放回时已打印面朝上",up,v=>up=v);
        p.Flag("按短边翻转",shortSide,v=>shortSide=v);
        p.Flag("背面逆序送纸",reverse,v=>reverse=v);
        p.Flag("额外旋转背面 180°",rotate,v=>rotate=v);
        DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
        DialogFooter.Children.Add(ActionButton("打印测试页",()=>
        {
            var test=new Studio{Local=live,DefaultDevice=name,Tool=Kit.Calibration};
            var o=new PrintOptions{Duplex=DuplexMode.Simplex,Color=ColorMode.BlackWhite,Orientation=OrientationMode.Portrait};
            test.Settings.Header="↑    进纸端标记    ↑";
            test.Settings.Footer="A4    ·    NightPrint";
            test.Faces.Add(new Face{Device=name,Options=o,Title="↑  正面  1",Subtitle="下方标尺长 100 mm",Width=210,Height=297,Sheet=1,Index=1,Total=1});
            CheckSheets(test,test.Faces,"校准测试页");
        }));
        Finish("保存校准",()=>
        {
            settings.X=draft;settings.Y=vertical;settings.Reverse=reverse;settings.Short=shortSide;
            settings.PrintedUp=up;settings.Turn=rotate;
            SavePreferences();CloseDialog();
            if(section==Section.Studio && studio?.Tool==Kit.Manual)ManualDialog(studio);
        });
    }
}
