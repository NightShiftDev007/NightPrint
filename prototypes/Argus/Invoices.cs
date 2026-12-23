using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    sealed class Bill
    {
        public Leaf Leaf;
        public string Number="",Date="",Amount="",Note="";
        public bool Selected=true;
        public decimal? Value => decimal.TryParse(Amount.Replace(",",""),NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,out decimal n) && Math.Abs(n)<1000000000000m ? n:null;
    }

    static Bill ParseBill(Leaf leaf,string text)
    {
        string compact=Regex.Replace(text,@"\s+","").Normalize(NormalizationForm.FormKC);
        string Find(string pattern)=>Regex.Match(compact,pattern,RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1)).Groups[1].Value;
        var id=Find(@"(?:发票号码|票据号码|发票号|invoice(?:no\.?)?)[:：#]?(\d{8,20})");
        if(id=="")id=Find(@"(?<!\d)(\d{20})(?!\d)");
        var date=Find(@"(20\d\d[年./-]\d{1,2}[月./-]\d{1,2}日?)");
        var amount=Find(@"(?:小写\)?|价税合计|总金额|含税金额|合计金额|total)[:：]?[¥￥]?(-?[\d,]{1,16}\.\d{2})");
        if(amount=="")amount=Regex.Matches(compact,@"[¥￥](-?[\d,]{1,16}\.\d{2})").LastOrDefault()?.Groups[1].Value??"";
        return new Bill{Leaf=leaf,Number=id,Date=date,Amount=amount,Note=id=="" && amount==""?"未识别，请手动填写":"待核对"};
    }

    async void ReadBills(Studio m)
    {
        if(busy)return;
        if (m.Bills.Count>0) { BillDialog(m);return; }
        using var stop=new CancellationTokenSource();
        BeginWork("发票识别");
        var label=T("");ContentStack.Children.Add(label);
        Finish("停止识别",stop.Cancel);
        using var reader=new OfflineOcr(stop.Token);
        try
        {
            foreach(var leaf in m.Items.Where(l=>l.Page>=0))
            {
                label.Text=$"{m.Bills.Count+1} / {m.Items.Count}   {leaf.Label}";
                stop.Token.ThrowIfCancellationRequested();
                try
                {
                    string text=leaf.Doc.File==null?"":await Task.Run(()=>reader.Read(leaf.Doc,leaf.Page).Text,stop.Token);
                    m.Bills.Add(ParseBill(leaf,text));
                }
                catch(Exception ex) when(ex is not OperationCanceledException) { m.Bills.Add(new Bill{Leaf=leaf,Note=ex.Message}); }
            }
            EndWork();BillDialog(m);
        }
        catch (OperationCanceledException){m.Bills.Clear();EndWork();}
        catch (Exception ex){EndWork();Message("识别失败",ex.Message);}
    }

    void BillDialog(Studio m)
    {
        if (m.Bills.Count==0) {ReadBills(m);return;}
        OpenDialog("发票核对与汇总",910);
        Note("按发票号码提示重复，不自动删除。取消勾选可排除该页，未填写或格式错误的金额不计入汇总。");
        var total=T("",15,"Blue",true);ContentStack.Children.Add(total);
        var flags=m.Bills.Select(b=>T("",12,"Sub")).ToArray();
        void Update()
        {
            var repeated=m.Bills.Where(b=>b.Number.Trim()!="").GroupBy(b=>b.Number.Trim()).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
            decimal sum=m.Bills.Where(b=>b.Selected).Sum(b=>b.Value??0);
            total.Text=$"已选 {m.Bills.Count(b=>b.Selected)} 张    合计 ¥{sum:0.00}    重复号码 {repeated.Count} 个    待补金额 {m.Bills.Count(b=>b.Selected && b.Value==null)} 张";
            int i=0;
            foreach(var bill in m.Bills)
            {
                string status=repeated.Contains(bill.Number.Trim())?"疑似重复":bill.Value==null?"金额待核对":bill.Note;
                flags[i].Text=status;flags[i].ToolTip=status;flags[i++].Foreground=B(status=="待核对"?"Sub":"Orange");
            }
        }
        var head=Line();
        foreach(var (title,width) in new[]{("打印",52),("文件及页码",180),("发票号码",210),("开票日期",138),("含税金额",120),("核对",112)})
        {var t=T(title,13,"Sub");t.Width=width;head.Children.Add(t);}
        head.Margin=new Thickness(0,14,0,8);ContentStack.Children.Add(head);
        for(int i=0;i<m.Bills.Count;i++)
        {
            var b=m.Bills[i];var check=new CheckBox{IsChecked=b.Selected,Width=52};
            check.Click+=(_,_)=>{b.Selected=check.IsChecked==true;Update();};
            var link=Btn(T(b.Leaf.Label,12,"Blue"),()=>
            {
                CloseDialog();m.Selected=Math.Max(0,m.Items.IndexOf(b.Leaf));ShowLeaf(m);
            },b.Leaf.Label);
            link.Width=180;link.HorizontalContentAlignment=HorizontalAlignment.Left;
            var row=Line(check,link);
            void Input(string value,int width,Action<string> change)
            {
                var field=PageEntry(value,"可手动修正");field.Width=width-6;field.Margin=new Thickness(0,4,6,4);
                field.TextChanged+=(_,_)=>{change(field.Text);Update();};row.Children.Add(field);
            }
            Input(b.Number,210,v=>b.Number=v);
            Input(b.Date,138,v=>b.Date=v);
            Input(b.Amount,120,v=>b.Amount=v);
            flags[i].Width=110;row.Children.Add(flags[i]);ContentStack.Children.Add(row);
        }
        Update();
        DialogFooter.Children.Add(ActionButton("导出 CSV",()=>
        {
            var dialog=new SaveFileDialog{Filter="CSV|*.csv",FileName="发票核对.csv"};
            if(dialog.ShowDialog(this)!=true)return;
            try
            {
                using var file=new StreamWriter(dialog.FileName,false,new UTF8Encoding(true));
                WriteBills(file,m);
            }catch(Exception ex){Message("导出失败",ex.Message);}
        }));
        DialogFooter.Children.Add(ActionButton("返回",CloseDialog));
        Finish("按勾选排版",()=>
        {
            if(m.Bills.All(b=>!b.Selected)){total.Text="请至少选择一张发票。";return;}
            var keep=m.Bills.Where(b=>b.Selected).Select(b=>b.Leaf).ToList();
            CloseDialog();EditLeaves(m,()=>m.Items=keep);
        });
    }

    static void WriteBills(TextWriter writer,Studio m)
    {
        static string Quote(string s)
        {
            if("=+-@".Contains(s.TrimStart().FirstOrDefault()))s="'"+s;
            return "\""+s.Replace("\"","\"\"")+"\"";
        }
        writer.WriteLine("文件,页码,发票号码,开票日期,含税金额");
        foreach(var b in m.Bills.Where(b=>b.Selected))
            writer.WriteLine($"{Quote(b.Leaf.Doc.Name)},{b.Leaf.Page+1},{Quote("'"+b.Number)},{Quote(b.Date)},{b.Value?.ToString(CultureInfo.InvariantCulture)}");
        writer.WriteLine("合计,,,,"+m.Bills.Where(b=>b.Selected).Sum(b=>b.Value??0).ToString(CultureInfo.InvariantCulture));
    }
}
