using System.Text.Json;
using TSKHook;
using TSKHook.Workbench;

internal static class StaticUiTests
{
    internal static int Run(string parent)
    {
        var assertions = 0;
        void Check(bool value, string message) { assertions++; if (!value) throw new Exception(message); }
        var root = Path.Combine(parent, "static-ui");
        var path = Path.Combine(root, StaticUiCatalog.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var rows = new[]
        {
            new StaticUiEntry { SchemaVersion = 1, Source = "メニュー", SourceHash = UiJsonTranslator.Sha256("メニュー"), Translation = "菜单", Status = "translated" },
            new StaticUiEntry { SchemaVersion = 1, Source = "残り{0}回", SourceHash = UiJsonTranslator.Sha256("残り{0}回"), Translation = "剩余{0}次", Template = true, Status = "translated" },
            new StaticUiEntry { SchemaVersion = 1, Source = "保留", SourceHash = UiJsonTranslator.Sha256("保留"), Status = "needs_review" }
        };
        void Write() => File.WriteAllText(path, string.Join("\n", rows.Select(JsonData.Write)) + "\n");
        Write();
        var workspace = new TranslationWorkspace(root);
        Check(workspace.Snapshot().Count == 0, "static UI is not imported into the network/workbench review queue");
        var package = workspace.BuildPackage("fixture-static-ui", "fixture/repo");
        Check(package.Manifest.Entries == 2 && package.Manifest.MinimumPluginVersion == "1.4.6", "static UI publication requires plugin1.4.6 and excludes unreviewed data");
        var lines = File.ReadAllLines(package.Compilation.AssetPath).Select(line => JsonDocument.Parse(line)).ToArray();
        try { Check(lines.All(line => line.RootElement.GetProperty("renderedOnly").GetBoolean()), "every static UI runtime row has display-only scope"); }
        finally { foreach (var line in lines) line.Dispose(); }
        var index = RuntimeAsset.Load(package.Compilation.AssetPath);
        Check(UiRenderedTextTranslator.TryTranslate("残り７回", index, out var output) && output == "剩余７次", "compiled templates preserve current full-width digits");
        string Sample(string source) => JsonData.Write(new StaticUiEntry
        {
            SchemaVersion = 1, Source = source, SourceHash = UiJsonTranslator.Sha256(source), Status = "needs_review"
        });
        var unseen = Sample("未読のお知らせ");
        Check(StaticUiCatalog.MissingCandidates(index,
            [Sample("メニュー"), Sample("残り７回\n"), Sample(" 挑戦回数 "), unseen]).SequenceEqual([unseen]),
            "offline review skips rendered labels, numeric templates and control identifiers");
        var json = "{\"result\":{\"label\":\"メニュー\"}}";
        Check(!UiJsonTranslator.TryTranslate("Fixture", json, index, out var unchanged, out _, out _) && unchanged == json,
            "published static catalog cannot rewrite network JSON");
        File.AppendAllText(path, "\n");
        var externalRejected = false;
        try { workspace.Compile(Path.Combine(root, "stale.jsonl")); } catch (InvalidOperationException) { externalRejected = true; }
        Check(externalRejected, "static catalog external edits participate in workspace fingerprints");
        rows[1].Translation = "剩余{1}次"; Write();
        var badTemplateRejected = false;
        try { new TranslationWorkspace(root).Compile(Path.Combine(root, "bad.jsonl")); } catch (ArgumentException) { badTemplateRejected = true; }
        Check(badTemplateRejected, "publication rejects mismatched template tokens");
        rows[1].Translation = "剩余{0}次"; rows[0].SourceHash = UiJsonTranslator.Sha256("changed"); Write();
        var changedHashRejected = false;
        try { StaticUiCatalog.Read(root); } catch (InvalidDataException) { changedHashRejected = true; }
        Check(changedHashRejected, "publication rejects changed static source hashes");
        rows[0].SourceHash = UiJsonTranslator.Sha256(rows[0].Source);
        rows[1].Source = "{0}～{1}まで";
        rows[1].SourceHash = UiJsonTranslator.Sha256(rows[1].Source);
        rows[1].Translation = "{0}至{1}";
        Write();
        var range = new TranslationWorkspace(root).BuildPackage("fixture-range","fixture/repo");
        Check(range.Manifest.MinimumPluginVersion == "1.8.0","date ranges require the correct placeholder parser");
        var dates = RuntimeAsset.Load(range.Compilation.AssetPath);
        Check(dates.TryGetRenderedText("2026/12/23～2027/01/06 23:59まで",out var translated)
            && translated=="2026/12/23至2027/01/06 23:59","full date and timestamp survive compilation");
        var mismatch = new TranslationEntry { Source="5～7まで", Translation="截至5～7" };
        Check(StaticUiCatalog.CheckCoverage(StaticUiCatalog.Read(root),[mismatch],dates).Any(x=>x.Kind=="template"),
            "a conflicting captured value is detected even if the example number is different");
        var misplaced = new TranslationEntry { Source="ATK<color=#ffee00>100</color>%（5CT）",
            Translation="ATK100%（<color=#ffee00>5</color>CT）" };
        misplaced.SourceHash=UiJsonTranslator.Sha256(misplaced.Source);
        Check(ValidationRules.Check(misplaced).Single().Kind=="highlight","matching tag and number lists can still highlight the wrong number");
        misplaced.Translation="ATK<color=#ffee00>１００</color>%（5CT）";
        Check(ValidationRules.Check(misplaced).Count==0,"highlight comparison tolerates digit width changes");
        rows = Enumerable.Range(0, UiTranslationIndex.MaximumTemplateCount + 1).Select(i => new StaticUiEntry
        {
            SchemaVersion = 1, Template = true, Status = "translated", Source = "テスト{0}番号" + i,
            SourceHash = UiJsonTranslator.Sha256("テスト{0}番号" + i), Translation = "测试{0}编号" + i
        }).ToArray();
        Write();
        var overflow = false;
        try { StaticUiCatalog.Read(root); } catch (InvalidDataException) { overflow = true; }
        Check(overflow, "the publisher enforces the same limit as the plugin");
        rows = rows[..65];
        Write();
        var many = new TranslationWorkspace(root).BuildPackage("fixture-extended","fixture/repo");
        Check(many.Manifest.MinimumPluginVersion == "1.8.0" && many.Manifest.Entries == 65,
            "a catalog beyond the 64-pattern limit does not target older clients");
        var handbook = Path.Combine(root, StaticUiCatalog.HandbookPath);
        var label = new StaticUiEntry { SchemaVersion=1, Source="メニュー", SourceHash=UiJsonTranslator.Sha256("メニュー"),
            Translation="菜单", Status="translated" };
        rows = [label]; Write();
        label.Translation="目录";
        File.WriteAllText(handbook,JsonData.Write(label)+"\n");
        var manualWorkspace=new TranslationWorkspace(root);
        var packaged=manualWorkspace.BuildPackage("fixture-help","fixture/repo");
        var manual=RuntimeAsset.Load(packaged.Compilation.AssetPath);
        Check(packaged.Manifest.MinimumPluginVersion=="1.8.0" && packaged.Compilation.Issues.Count==0 &&
            manual.TryGetHandbookText("メニュー", out var heading) && heading=="目录" &&
            manual.TryGetRenderedText("メニュー",out var normal) && normal=="菜单",
            "a handbook term can differ from an ordinary game label");
        label.Template=true;
        File.WriteAllText(handbook,JsonData.Write(label)+"\n\n");
        var staleManual=false;
        try { manualWorkspace.Compile(Path.Combine(root,"stale-help.jsonl")); } catch (InvalidOperationException) { staleManual=true; }
        Check(staleManual,"handbook changes invalidate the open workspace");
        var unsafeManual=false;
        try { StaticUiCatalog.Read(root); } catch (InvalidDataException) { unsafeManual=true; }
        Check(unsafeManual,"handbook entries cannot install global templates");
        var publishedTitle=Path.Combine(root,HandbookCatalog.RelativePath);
        var reference=new[] {"装備","星騎士","LV強化"};
        File.WriteAllLines(handbook,reference.Select(x=>JsonData.Write(new StaticUiEntry
        {
            SchemaVersion=1, Source=x, SourceHash=UiJsonTranslator.Sha256(x),
            Translation=x=="装備" ? "装备" : x=="星騎士" ? "星骑士" : "等级强化", Status="translated"
        })));
        string first=UiHandbook.ArticleSource("装備","LV強化"), second=UiHandbook.ArticleSource("星騎士","LV強化");
        void WriteArticles(string a, string b, string body) =>
            File.WriteAllText(publishedTitle,JsonData.Write(new {schemaVersion=1,articles=new[]
            {
                new {section="装備",title="LV強化",sourceHash=a,paragraphs=new[] {"■ 装备",body}},
                new {section="星騎士",title="LV強化",sourceHash=b,paragraphs=new[] {"使用药剂"}}
            }}));
        var aHash=UiJsonTranslator.Sha256(first);
        var bHash=UiJsonTranslator.Sha256(second);
        WriteArticles(aHash,bHash,"使用魔法锤");
        var topics=new TranslationWorkspace(root).Compile(Path.Combine(root,"manual-articles.jsonl"));
        var loaded=RuntimeAsset.Load(topics.AssetPath);
        Check(loaded.HandbookCount==5 && loaded.TryGetHandbookText(first,out var txt) && txt=="■ 装备\n使用魔法锤" &&
              loaded.TryGetHandbookText(second,out txt) && txt=="使用药剂","same title in two chapters");
        var offline = Path.Combine(root, "out", "中文手册.html");
        WriteArticles(aHash,bHash, "◆ 魔法锤　A & B");
        Check(HandbookExporter.Export(root,offline)==2,"export two sections");
        var saved = File.ReadAllText(offline);
        Check(saved.Contains("id=\"a-"+aHash+"\"") && saved.Contains("id=\"a-"+bHash+"\"") &&
              saved.Contains("<strong>魔法锤</strong>　A &amp; B") && !saved.Contains("<!--ARTICLES-->"),
            "offline article anchors and escaped body text");
        var rejectedPath = false;
        try { HandbookExporter.Export(root,handbook); } catch (ArgumentException) { rejectedPath=true; }
        Check(rejectedPath,"do not accidentally overwrite the source with HTML");
        foreach (var invalid in new[] { (bHash,aHash,"错位"),(aHash,bHash,"<b>标题</b>"),(aHash,bHash,"") })
        {
            WriteArticles(invalid.Item1,invalid.Item2,invalid.Item3);
            var rejected=false;
            try { HandbookCatalog.Read(root,StaticUiCatalog.Read(root)); } catch (InvalidDataException) { rejected=true; }
            Check(rejected,"no article with changed identity, invalid markup or empty lines");
            rejected=false;
            try { HandbookExporter.Export(root,offline); } catch (InvalidDataException) { rejected=true; }
            Check(rejected && File.ReadAllText(offline)==saved,"failed export leaves the previous book intact");
        }
        return assertions;
    }
}
