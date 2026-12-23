using System;
using System.IO;
using System.Threading;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void ReviewWatcher()
    {
        var scratch = Directory.CreateTempSubdirectory("PrintPileWatcher-");
        string file = Path.Combine(scratch.FullName, "sample.txt");
        string temp = Path.Combine(scratch.FullName, "~$example.txt");
        var rule = WatchRule.New(scratch.FullName);
        rule.IncludeSubfolders = true;
        string done = Path.Combine(scratch.FullName, WatchRules.DoneFolderName);
        string archive = Path.Combine(done, "archive.txt");
        string skipped = Path.Combine(scratch.FullName, "other.csv");
        string refused = Path.Combine(scratch.FullName, "refused.txt");
        int fired = 0;
        bool paused = true;
        var oldStore = WatchRuleStore.PathOverride;
        string store = Path.Combine(scratch.FullName, "rules.json");
        try
        {
            WatchRuleStore.PathOverride = () => store;
            var custom = CurrentPreset() with { Fit = 3, Size = 1, Color = false, Duplex = true, ShortEdge = true,
                Scale = ScaleMode.Custom, Percent = 87, PerSheet = 2, Parity = PageParityMode.Odd, Source = "Tray B" };
            rule.CustomOptions = PresetOptions(custom);
            if (!WatchRuleStore.Save(new() { rule })) throw new InvalidOperationException("Rule persistence");
            rule = WatchRuleStore.Load()[0];
            if (FromOptions("", true, RuleOptions(rule)) != custom) throw new InvalidOperationException("Custom rule round trip");
            var linked = WatchRule.New(scratch.FullName);
            var sample = custom with { Name = "Offline review" };
            linked.TemplateName = sample.Name;
            presets.Add(sample);
            try
            {
                if (RuleOptions(linked).WorksheetFit != 3) throw new InvalidOperationException("Preset link");
                presets[^1] = sample with { Fit = 1 };
                if (RuleOptions(linked).WorksheetFit != 1 || RuleOptions(rule).WorksheetFit != 3)
                    throw new InvalidOperationException("Independent rule changed");
            }
            finally { presets.RemoveAt(presets.Count - 1); }
            try { RuleOptions(linked); throw new IOException("Missing preset did not stop"); }
            catch (InvalidOperationException) { }
            File.Delete(store);
            Directory.CreateDirectory(done);
            rule.Types = "*.pdf，TXT；docx、png";
            if (WatchRules.TypeList(rule.Types).Count != 4 || WatchRules.IsValidTime("08:00:00"))
                throw new InvalidOperationException("Rule parsing");
            WatchEngine.HostCompletesMoves = true;
            WatchEngine.Busy = () => paused;
            WatchEngine.Fire = (_, path) => { if (path == refused) return false; fired++; return true; };
            WatchEngine.Apply(new[] { rule });
            File.WriteAllText(temp, "not a document");
            File.WriteAllText(archive, "already archived");
            File.WriteAllText(skipped, "test,1");
            File.WriteAllText(file, "offline sample");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            if (!WatchEngine.IsTracking(rule.Id) || !SpinWait.SpinUntil(() => WatchEngine.PendingCount(rule.Id) >= 2, 3000))
                throw new InvalidOperationException("Watcher events");
            WatchEngine.Clock = () => DateTime.Now.AddSeconds(4);
            WatchEngine.Pump();
            if (fired != 0) throw new InvalidOperationException("Busy watcher");
            WatchEngine.Apply(new[] { rule }, keepActive: true);
            if (WatchEngine.PendingCount(rule.Id) == 0) throw new InvalidOperationException("Watch update dropped files");
            paused = false;
            WatchEngine.Pump();
            if (fired != 1 || !WatchEngine.HandledNow(file)) throw new InvalidOperationException("Watcher delivery");
            File.SetAttributes(file, FileAttributes.Normal);
            WatchEngine.Pump();
            var stats = WatchEngine.StatsOf(rule.Id);
            if (stats.Fired != 1 || stats.SkippedType != 1 || WatchEngine.PendingCount(rule.Id) != 0)
                throw new InvalidOperationException("Watcher filters");
            File.Delete(archive);
            File.Delete(skipped);
            File.WriteAllText(refused, "rejection");
            if (!SpinWait.SpinUntil(() => WatchEngine.PendingCount(rule.Id) > 0, 3000))
                throw new InvalidOperationException("Watcher rejection event");
            WatchEngine.Clock = () => DateTime.Now.AddSeconds(7);
            WatchEngine.Pump();
            if (stats.Rejected != 1 || stats.Fired != 1 || WatchEngine.HandledNow(refused))
                throw new InvalidOperationException("Watcher rejected job");
            File.Delete(refused);
            string nested = Path.Combine(scratch.FullName, "nested");
            Directory.CreateDirectory(nested);
            string away = Path.Combine(nested, "sample.txt");
            File.Move(file, away);
            if (ExpandFiles(scratch.FullName).Length != 1) throw new InvalidOperationException("Recursive add");
            File.Move(away, file);
            if (!SpinWait.SpinUntil(() => WatchEngine.PendingCount(rule.Id) > 0, 3000))
                throw new InvalidOperationException("Watcher duplicate event");
            WatchEngine.Clock = () => DateTime.Now.AddSeconds(9);
            WatchEngine.Pump();
            if (fired != 1) throw new InvalidOperationException("Watcher duplicate");
            WatchEngine.Apply(Array.Empty<WatchRule>());
            if (WatchEngine.TrackedRuleCount != 0) throw new InvalidOperationException("Watcher pause");
        }
        finally
        {
            WatchEngine.Stop();
            WatchRuleStore.PathOverride = oldStore;
            File.Delete(store);
            WatchEngine.Busy = null;
            WatchEngine.Fire = null;
            WatchEngine.Clock = null;
            WatchEngine.HostCompletesMoves = false;
            if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
            File.Delete(temp);
            File.Delete(archive);
            File.Delete(skipped);
            File.Delete(refused);
            if (Directory.Exists(done)) Directory.Delete(done);
            string nested = Path.Combine(scratch.FullName, "nested");
            if (Directory.Exists(nested))
            {
                File.Delete(Path.Combine(nested, "sample.txt"));
                Directory.Delete(nested);
            }
            scratch.Delete();
        }
    }
}
