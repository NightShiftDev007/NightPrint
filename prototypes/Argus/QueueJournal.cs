using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BatchPrintCN;

namespace NightPrint;

internal sealed partial class Document
{
    internal string Group, MatchedRule;
    internal long SourceTicks => checkedAt.Ticks;
    internal long SourceLength => checkedLength;
    readonly HashSet<Layout> Pinned = new();

    internal void Pin(IEnumerable<Layout> keep)
    {
        lock (cacheLock)
        {
            Pinned.Clear();
            foreach (var layout in keep) if (layout != null) Pinned.Add(layout);
        }
    }
}

public partial class Desk
{
    // Only source references and user choices can enter a task file or history.
    static readonly JsonSerializerOptions TaskJson = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };
    sealed record JobRow(string Path, string Name, long Ticks, long Length, int Count, int Copies, bool Enabled,
        int[] Skipped, string Invalid, int Rotation, bool Automatic, PerFileOverride Parameters, string[] Sheets,
        int Fit, bool Quick, string Group, string Rule, string Status = null);

    static PerFileOverride CopyOverride(PerFileOverride value) => value == null ? null :
        JsonSerializer.Deserialize<PerFileOverride>(JsonSerializer.SerializeToUtf8Bytes(value, TaskJson), TaskJson);

    static JobRow SaveRow(Document d) => new(d.File, d.Name, d.SourceTicks, d.SourceLength, d.Count, d.Copies,
        d.Enabled, d.Skipped.ToArray(), d.InvalidRange, d.Rotation, d.AutoRotate, CopyOverride(d.Overrides),
        d.SelectedSheets, d.Fit, d.ActiveLayout?.Quick == true, d.Group, d.MatchedRule, d.State);

    static void SetRow(Document d, JobRow r)
    {
        d.Copies = r.Copies;
        d.Enabled = r.Enabled;
        d.Skipped = r.Skipped.ToHashSet();
        d.InvalidRange = r.Invalid;
        d.Rotation = r.Rotation;
        d.AutoRotate = r.Automatic;
        d.Overrides = CopyOverride(r.Parameters);
        d.Fit = r.Fit;
        d.Group = r.Group;
        d.MatchedRule = r.Rule;
        d.State = r.Status;
        d.Page = Math.Clamp(d.Page, 0, d.Count - 1);
    }

    sealed record Step(Document Doc, Document.Layout Layout, JobRow Row, int Page, string Error);
    sealed record Snapshot(Step[] Items, Preset Options, Document Current, string Query, string Label);
    sealed class Journal
    {
        public readonly List<Snapshot> Past = new(), Future = new();
        public readonly HashSet<Document> Retained = new();
    }
    readonly Journal desktopEdits = new(), sampleEdits = new();
    Journal Edits => live ? desktopEdits : sampleEdits;
    Button undoAction, redoAction;
    Snapshot CaptureQueue(string label) => new(docs.Select(d =>
        new Step(d, d.ActiveLayout, SaveRow(d), d.Page, d.Error)).ToArray(), CurrentPreset(), current,
        section == Section.Print ? Query.Text : searches[(int)Section.Print] ?? "", label);

    void Remember(string label) => Push(CaptureQueue(label));

    void Push(Snapshot snapshot)
    {
        ForgetRemoval();
        Edits.Future.Clear();
        Edits.Past.Add(snapshot);
        if (Edits.Past.Count > 30) Edits.Past.RemoveAt(0);
        PruneEdits();
        ScheduleSave();
    }

    void PruneEdits()
    {
        var pins = Edits.Past.Concat(Edits.Future).SelectMany(s => s.Items).ToLookup(s => s.Doc, s => s.Layout);
        var active = docs.ToHashSet();
        Edits.Retained.UnionWith(pins.Select(g => g.Key));
        foreach (var d in Edits.Retained.ToArray())
        {
            d.Pin(pins[d]);
            if (pins.Contains(d)) continue;
            if (!active.Contains(d)) d.ReleasePreview();
            Edits.Retained.Remove(d);
        }
        UpdateJournalButtons();
    }

    void ClearJournal()
    {
        ForgetRemoval();
        Edits.Past.Clear();
        Edits.Future.Clear();
        PruneEdits();
    }

    void UpdateJournalButtons()
    {
        if (undoAction == null) return;
        void Update(Button b, List<Snapshot> list, string title)
        {
            b.IsEnabled = list.Count != 0;
            b.ToolTip = title + (list.Count == 0 ? "" : "  ·  " + list[^1].Label);
        }
        Update(undoAction, Edits.Past, Local("撤销") + "  Ctrl+Z");
        Update(redoAction, Edits.Future, Local("重做") + "  Ctrl+Y");
    }

    void Travel(bool redo)
    {
        if (busy || applyingFit || section != Section.Print) return;
        var source = redo ? Edits.Future : Edits.Past;
        if (source.Count == 0) return;
        var target = source[^1];
        try
        {
            foreach (var item in target.Items.Where(x => x.Layout != null && x.Doc.ActiveLayout != x.Layout))
            {
                item.Doc.RequireUnchanged();
                if (!File.Exists(item.Layout.Path)) throw new IOException("排版缓存已失效，请重新加载原文件。");
            }
            var back = CaptureQueue(target.Label);
            foreach (var item in target.Items)
            {
                if (item.Layout != null && item.Doc.ActiveLayout != item.Layout) item.Doc.ApplyLayout(item.Layout);
                SetRow(item.Doc, item.Row);
                item.Doc.Page = item.Page;
                item.Doc.Error = item.Error;
            }
            (redo ? Edits.Past : Edits.Future).Add(back);
            source.RemoveAt(source.Count - 1);
            ForgetRemoval();
            docs.Clear();
            docs.AddRange(target.Items.Select(x => x.Doc));
            SetOptions(PresetOptions(target.Options));
            current = target.Current;
            marked.Clear();
            Query.Text = target.Query;
            RefreshAll();
            PruneEdits();
            ScheduleSave();
            Reveal(current);
        }
        catch (Exception ex) { Message("无法恢复队列", ex.Message); }
    }

    void Reveal(Document doc)
    {
        int i = VisibleDocs().IndexOf(doc);
        if (i >= 0 && i < Rows.Children.Count) ((FrameworkElement)Rows.Children[i]).BringIntoView();
    }

    void ReleaseQueues()
    {
        FlushSave();
        foreach (var d in sampleEdits.Retained.Concat(desktopEdits.Retained).Concat(localQueue).Concat(demoQueue).Distinct())
            d.ReleasePreview();
    }
}
