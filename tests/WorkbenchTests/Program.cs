using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TSKHook;
using TSKHook.Workbench;

var root = Path.Combine(Path.GetTempPath(), "tsk-workbench-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var tests = 0;
try
{
    var workspace = new TranslationWorkspace(root);
    {
        var folder=Path.Combine(root,"home_names");
        Directory.CreateDirectory(folder);
        var roster=new TranslationWorkspace(folder);
        roster.Reload();
        var file=Path.Combine(folder,"sample.jsonl");
        static string Name(string source,string field,string? id=null) =>
            JsonData.Write(new CaptureRecord {SchemaVersion=2,Source=source,SourceHash=UiJsonTranslator.Sha256(source),
                ApiName=id==null ? "HomeData" : "PictureBookList",
                Path=(id==null ? "$.result.home_unit_list[]." : "$.result.unit_book_list[].unit_list[].")+field,
                Context=id==null ? new() : new() {["unit_id"]=id,["unit_illust_id"]=id}})+"\n";
        File.WriteAllText(file,Name("閃","character_name","1046001")+Name("氷剣藤花","unit_name","1046001")+
            Name("ユキ","character_name","1046002")+Name("ユキ","character_name","1046003"));
        Check(roster.ImportCapture(file).Added==4,"roster entries for rotating home names");
        foreach(var member in roster.Snapshot())
            roster.Edit(member.Key,member.SourceHash,member.Source switch {
                "閃"=>"闪","氷剣藤花"=>"冰剑藤花",_=>member.Identity["unit_id"]=="1046002" ? "雪" : "由纪"},"reviewed");
        File.AppendAllText(file,Name("閃","character_name")+Name("氷剣藤花","unit_name")+
            Name("ユキ","character_name")+Name("閃","unit_name")+Name("氷剣藤花","title"));
        Check(roster.ImportCapture(file) is { Added:5,Reused:2 },"exact roster field, no collisions or other labels");
        var known=roster.Snapshot().Where(x=>x.Key.Contains("HomeData") && x.Status=="translated").ToArray();
        Check(known.Length==2 && known.Any(x=>x.Translation=="闪") && known.Any(x=>x.Translation=="冰剑藤花"),
            "character and card names are independent");
        Check(roster.ReuseTranslations()==0,"manual reuse preserves ambiguity");
        var conflict=roster.Snapshot().Single(x=>x.Translation=="由纪");
        roster.Edit(conflict.Key,conflict.SourceHash,"雪","reviewed");
        Check(roster.ReuseTranslations()==1,"resolved name works without another login");
    }
    {
        var fixture = Path.Combine(root,"reward_names");
        Directory.CreateDirectory(fixture);
        var rewards = new TranslationWorkspace(fixture);
        rewards.Reload();
        var file = Path.Combine(fixture,"sample.jsonl");
        static string NameRow(string api,string path,string source,Dictionary<string,string> context) =>
            JsonData.Write(new CaptureRecord { SchemaVersion=2, ApiName=api, Path=path, Source=source,
                SourceHash=UiJsonTranslator.Sha256(source), Context=context }) + "\n";
        static string Reward(string id,string source,string type="3") =>
            NameRow("GetGroupItemDetail","$.result.detail_list[].item_list[].reward_name",source,
                new() {["reward_id"]=id,["reward_type"]=type});
        const string equipment="$.result.equip_list[].equip_name";
        const string product="$.result.shop_list[].product_list[].product_name";
        File.WriteAllText(file,
            NameRow("EquipList",equipment,"鉄の剣",new(){["equip_id"]="1200001"})+
            NameRow("EquipList",equipment,"月の杖",new(){["equip_id"]="1200002"})+
            NameRow("FavoriteQuestStageList","$.result.reward_list[].name","月の杖",
                new(){["reward_type"]="3",["reward_id"]="1200002"})+
            NameRow("ShopList",product,"[天使]\nアオ",new(){["shop_id"]="2007",["product_id"]="1100001"})+
            NameRow("ShopList",product,"[星]\nアオ",new(){["shop_id"]="2009",["product_id"]="1100002"}));
        Check(rewards.ImportCapture(file).Added==5,"set up equipment, alternate names and shop rows");
        foreach (var priorName in rewards.Snapshot())
            rewards.Edit(priorName.Key,priorName.SourceHash,priorName.Source switch
            {
                "鉄の剣"=>"铁剑", "月の杖"=>priorName.Field=="name" ? "月亮法杖" : "月之杖",
                "[天使]\nアオ"=>"[天使]\n小蓝",_=>"[星]\n小蓝"
            },"reviewed");
        File.AppendAllText(file,Reward("1200001","鉄の剣")+Reward("1200002","月の杖")+
            Reward("1100001","[天使]\nアオ","2")+Reward("1100002","[星]\nアオ","2"));
        var imported=rewards.ImportCapture(file);
        var names=rewards.Snapshot().Where(x=>x.Field=="reward_name").ToDictionary(x=>x.Source);
        Check(imported.Reused==2 && names["鉄の剣"].Translation=="铁剑" &&
            names["[天使]\nアオ"].Translation=="[天使]\n小蓝","exact name and type, equipment ID or knight product ID");
        Check(names["月の杖"].Status=="new" && names["[星]\nアオ"].Status=="new",
            "ambiguous evidence and different shop stay pending");
        File.AppendAllText(file,Reward("1200099","鉄の剣")+Reward("1200001","鉄の剣","2")+
            Reward("1100001","[天使]アオ","2")+Reward("1200001","銀の剣"));
        imported=rewards.ImportCapture(file);
        Check(imported.Reused==0 && imported.Changed==1 &&
            rewards.Snapshot().Single(x=>x.Source=="銀の剣").Status=="stale",
            "a different ID, type, line wrap or revised source cannot reuse an old reward");
    }
    {
        var fixture = Path.Combine(root,"timers");
        var timer = new TranslationWorkspace(fixture);
        var labelsPath = Path.Combine(fixture,StaticUiCatalog.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(labelsPath)!);
        File.WriteAllText(labelsPath,JsonData.Write(new StaticUiEntry { SchemaVersion = 1,
            Source = "あと{0}時間", SourceHash = UiJsonTranslator.Sha256("あと{0}時間"), Template = true,
            Status = "translated", Translation = "剩余{0}小时" }) + "\n" +
            JsonData.Write(new StaticUiEntry { SchemaVersion = 1,
                Source = "{0}まで", SourceHash = UiJsonTranslator.Sha256("{0}まで"), Template = true,
                Status = "translated", Translation = "截至{0}" }) + "\n");
        var sample = Path.Combine(fixture,"timer.jsonl");
        timer.Reload();
        string TimeLabel(int hours,string field = "limit_date_text") => JsonData.Write(new CaptureRecord {
            SchemaVersion = 2, ApiName = "MissionList", Path = "$.result.mission_list[]." + field, Context = new() { ["mission_id"] = "42" },
            Source = $"あと{hours}時間", SourceHash = UiJsonTranslator.Sha256($"あと{hours}時間") }) + "\n";
        File.WriteAllText(sample,TimeLabel(12));
        Check(timer.ImportCapture(sample).Reused == 0, "a rendered template alone cannot opt an unknown field into reuse");
        var prior = timer.Snapshot().Single();
        timer.Edit(prior.Key,prior.SourceHash,"剩余12小时","reviewed");
        File.AppendAllText(sample,TimeLabel(11) + TimeLabel(10,"limit_time"));
        Check(timer.ImportCapture(sample).Reused == 1 &&
            timer.Snapshot().Single(x => x.Source == "あと11時間").Translation == "剩余11小时" &&
            timer.Snapshot().Single(x => x.Source == "あと10時間").Status == "new", "only a demonstrated timer template transfers");
        timer.Edit(prior.Key,prior.SourceHash,"还剩12小时","reviewed");
        File.AppendAllText(sample,TimeLabel(9));
        Check(timer.ImportCapture(sample).Reused == 0,"inconsistent timer translations require review");
        string Deadline(int id, string source) => JsonData.Write(new CaptureRecord {
            SchemaVersion = 2, ApiName = "QuestEventList", Path = "$.result.quest_list[].end_date_text",
            Context = new() { ["quest_id"] = id.ToString() }, Source = source,
            SourceHash = UiJsonTranslator.Sha256(source) }) + "\n";
        File.AppendAllText(sample,Deadline(101,"2026/12/24 23:59まで"));
        Check(timer.ImportCapture(sample).Reused == 0,"deadline reuse needs field-specific evidence");
        var firstDeadline = timer.Snapshot().Single(x => x.Field == "end_date_text");
        timer.Edit(firstDeadline.Key,firstDeadline.SourceHash,"截至2026/12/24 23:59","reviewed");
        File.AppendAllText(sample,Deadline(102,"2026/12/25 13:59まで") + Deadline(103,"次の更新まで"));
        Check(timer.ImportCapture(sample).Reused == 1 &&
            timer.Snapshot().Single(x => x.Source == "2026/12/25 13:59まで").Translation == "截至2026/12/25 13:59" &&
            timer.Snapshot().Single(x => x.Source == "次の更新まで").Status == "new","only numeric quest deadlines transfer");
        File.AppendAllText(sample,Deadline(101,"2026/12/31 23:59まで"));
        Check(timer.ImportCapture(sample).Reused == 0 &&
            timer.Snapshot().Single(x => x.Key == firstDeadline.Key).Status == "stale","postponed event requires review");
    }
    var capture = Path.Combine(root, "capture.jsonl");
    File.WriteAllText(capture, Capture(1, "リンゴ") + "\n" + Capture(2, "リンゴ") + "\n");
    Check(workspace.ImportCapture(capture).Added == 2, "distinct identities with same text retained");
    Check(workspace.ImportCapture(capture).Read == 0, "cursor makes repeated scan a no-op");
    var row = workspace.Snapshot().Single(x => x.Identity["item_id"] == "1");
    workspace.Edit(row.Key, row.SourceHash, "苹果", "reviewed");
    File.AppendAllText(capture, Capture(3, "リンゴ") + "\n");
    var reuse = workspace.ImportCapture(capture);
    Check(reuse.Reused == 1 && workspace.Snapshot().Count == 3, "contextual reuse preserves all previous identities");
    Check(workspace.Snapshot().Single(x => x.Identity["item_id"] == "3").Status == "translated", "reuse is not promoted to reviewed");
    File.AppendAllText(capture, Capture(1, "大きなリンゴ") + "\n");
    Check(workspace.ImportCapture(capture).Changed == 1, "changed source recognized");
    var stale = workspace.Snapshot().Single(x => x.Key == row.Key);
    Check(stale.Status == "stale" && stale.Translation == "苹果" && stale.PreviousSourceHash == row.SourceHash, "changed source retains old translation and provenance");
    var partial = Capture(4, "果物");
    File.AppendAllText(capture, partial[..(partial.Length / 2)]);
    Check(workspace.ImportCapture(capture).Read == 0, "incomplete tail waits");
    File.AppendAllText(capture, partial[(partial.Length / 2)..] + "\n");
    Check(workspace.ImportCapture(capture).Added == 1, "completed tail imported once");
    var reopened = new TranslationWorkspace(root);
    Check(reopened.Snapshot().Count == 4, "workspace roundtrip after import");
    File.AppendAllText(capture, Capture(5, "果物") + "\n" + Capture(5, "果実") + "\n");
    Check(workspace.ImportCapture(capture).Conflicts == 2 && workspace.Snapshot().Count(x => x.Status == "conflict") == 2, "ambiguous stable identity quarantined");
    var before = workspace.Snapshot().Single(x => x.Identity["item_id"] == "2");
    workspace.Edit(before.Key, before.SourceHash, "人工苹果", "reviewed");
    Check(workspace.ApplyMachineResults([before], new Dictionary<string, string> { [before.Key] = "机器苹果" }) == 0, "human edit wins over in-flight model result");
    var draft = workspace.Snapshot().Single(x => x.Identity["item_id"] == "4");
    Check(workspace.ApplyMachineResults([draft], new Dictionary<string, string> { [draft.Key] = "水果99" }) == 1, "machine result persisted");
    Check(workspace.Snapshot().Single(x => x.Key == draft.Key).Status == "needs_review", "number differences quarantined");
    var compiled = workspace.Compile(Path.Combine(root, "compiled/ui_translations.jsonl"));
    Check(compiled.Entries == 2, "stale, conflict and needs_review excluded from runtime");
    var package = workspace.BuildPackage("test-1", "Azure-Sora/TSKHook-UITranslations");
    TranslationPackageStore.Verify(package.Compilation.AssetPath, package.Manifest);
    Check(package.Manifest.Entries == 2, "workbench package accepted by plugin verifier");
    var game = Path.Combine(root,"game");
    var preview = Path.Combine(game,"BepInEx/plugins/TSKHook");
    Directory.CreateDirectory(preview);
    PreviewInstaller.Text(package,game);
    Check(RuntimeAsset.Load(Path.Combine(preview,"ui_preview.jsonl")).ExactCount == 2,"installed text preview is readable");
    var labels = new LocalLabelEditor(game);
    var secondEditor = new LocalLabelEditor(game);
    Check(labels.Labels.Entries.Count == 0 && !File.Exists(labels.FilePath), "opening a missing personal file does not write it");
    Check(labels.Save([(" 自选类别 "," 自选分类 "),("",""),("残り3回","剩余3次")]) == 2 &&
        new LocalLabelEditor(game).Labels.Entries["自选类别"] == "自选分类","personal labels round trip including trimming and blank rows");
    try { secondEditor.Save([("自选类别","选择类型")]); Check(false,"stale personal editor overwrote a new file"); }
    catch (IOException) { }
    var savedLabels = File.ReadAllBytes(labels.FilePath);
    foreach (var invalid in new (string,string)[][] {
        [("重复","改动"),(" 重复 ","另一条")], [("残り3回","剩余4次")], [("名称","")], [("","未填")], [("名称","<b>名字</b>")] })
    {
        try { labels.Save(invalid); Check(false,"invalid personal edit was installed"); }
        catch (InvalidDataException) { }
        Check(savedLabels.SequenceEqual(File.ReadAllBytes(labels.FilePath)),"invalid personal edit preserves the existing file");
    }
    var otherEditor = new LocalLabelEditor(game);
    Check(labels.Save([]) == 0 && new LocalLabelEditor(game).Labels.Entries.Count == 0 &&
        !Directory.GetFiles(preview,"*.tmp").Any(),"clearing all personal edits removes all overrides");
    try { otherEditor.Save([("自选类别","选择类型")]); Check(false,"stale personal editor overwrote existing changed file"); }
    catch (IOException) { }
    Check(new LocalLabelEditor(game).Labels.Entries.Count == 0,"competing editor did not change the file");
    var sourceNames = Path.Combine(root, "translations/ui/TskNames.json");
    var localNames = Path.Combine(preview, "story_preview/names.json");
    File.WriteAllText(sourceNames, """{"先生":"老师"}""", Encoding.UTF8);
    Check(PreviewInstaller.Names(root,game) == 1 && StoryDictionary.ReadFile(localNames)["先生"] == "老师",
        "name preview uses the game's parser and accepts UTF-8 BOM");
    File.WriteAllText(sourceNames, """{"先生":"一","先生":"二"}""");
    try { PreviewInstaller.Names(root,game); Check(false,"duplicate preview was installed"); }
    catch (InvalidDataException) { }
    Check(StoryDictionary.ReadFile(localNames)["先生"] == "老师" &&
        !Directory.GetFiles(Path.GetDirectoryName(localNames)!, "*.tmp").Any(), "invalid preview leaves prior names intact");
    File.Delete(sourceNames);
    var imageSource = Directory.CreateDirectory(Path.Combine(root,"translations/images/ui_images")).FullName;
    var imagePreview = Path.Combine(preview,"ui_images_preview");
    var sprite = new UiSpriteRule { Sprite = "button", File = "button.png", SourceRgbaSha256 = new string('a',64), Width = 1, Height = 1 };
    var images = new UiImageManifest { SchemaVersion = 1, Version = "A", Sprites = [sprite] };
    void WritePng(string png)
    {
        var data = Convert.FromBase64String(png);
        File.WriteAllBytes(Path.Combine(imageSource,sprite.File),data);
        sprite.Sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        File.WriteAllText(Path.Combine(imageSource,"manifest.json"),JsonData.Write(images));
    }
    WritePng("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    PreviewInstaller.Images(root,game);
    var originalPng = File.ReadAllBytes(Path.Combine(imagePreview,sprite.File));
    Check(PreparedImagePackage.Load(imagePreview).Manifest.Version == "A","installed image preview is readable");
    File.WriteAllText(Path.Combine(imageSource,sprite.File),"unfinished");
    try { PreviewInstaller.Images(root,game); Check(false,"bad PNG was published"); } catch (InvalidDataException) { }
    Check(PreparedImagePackage.Load(imagePreview).Manifest.Version == "A","invalid preview keeps previous manifest and pixels");
    images.Version = "B";
    WritePng("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
    var swapped = PreviewInstaller.Images(root,game);
    Check(swapped.Sprites[0].File != sprite.File && PreparedImagePackage.Load(imagePreview).Manifest.Version == "B" &&
        File.ReadAllBytes(Path.Combine(imagePreview,sprite.File)).SequenceEqual(originalPng),"reusing a filename never corrupts previous preview");
    Check(PreviewInstaller.Images(root,game).Sprites[0].File == swapped.Sprites[0].File &&
        Directory.GetFiles(imagePreview,"*.png").Length == 2,"reinstall reuses the same copied files");
    using var modelClient = new HttpClient(new ModelFixture());
    var runner = new TranslationRunner(modelClient);
    var states = new List<TranslationProgress>();
    var saved = await runner.RunAsync(workspace, new ModelSettings { Endpoint = "https://fixture/chat", Model = "fixture", Concurrency = 1 }, "fixture-not-a-secret", false, _ => { }, default, states.Add);
    Check(states.Any(x => x.ActiveBatches == 1 && x.CompletedTasks == 0), "progress reports waiting before response");
    Check(states[^1] is { TotalTasks: 1, CompletedTasks: 1, CompletedBatches: 1, ActiveBatches: 0, SavedPositions: 1, FailedTasks: 0 }, "completion progress matches persisted positions");
    Check(saved == 1 && workspace.Snapshot().Single(x => x.Key == stale.Key).Status == "translated", "model protocol end-to-end translates only eligible rows");
    Check(File.ReadAllText(Path.Combine(root, ".local/model-usage.jsonl")).Contains("\"promptTokens\":100"), "provider-reported usage recorded separately");
    File.AppendAllText(capture, Capture(6, "星") + "\n"); workspace.ImportCapture(capture);
    using var denied = new HttpClient(new ModelFixture { Status = HttpStatusCode.Unauthorized });
    var deniedRunner = new TranslationRunner(denied);
    states.Clear();
    Check(await deniedRunner.RunAsync(workspace, new ModelSettings { Endpoint = "https://fixture/chat", Model = "fixture" }, "fixture", false, _ => { }, default, states.Add) == 0, "provider rejection preserves untranslated text");
    Check(states[^1] is { CompletedTasks: 1, FailedTasks: 1, SavedPositions: 0, ActiveBatches: 0 }, "failure completes processing but does not claim saved translation");
    Check(File.ReadAllText(Path.Combine(root, ".local/translation-failures.json")).Contains("HTTP 401"), "failed queue persisted without response body");
    states.Clear();
    Check(await runner.RunAsync(workspace, new ModelSettings { Endpoint = "https://fixture/chat", Model = "fixture" }, "fixture", false, _ => { }, default, states.Add) == 0, "automatic run does not repeatedly bill failed rows");
    Check(states.Single().TotalTasks == 0, "empty queue reports explicit zero without model request");
    using var cancel = new CancellationTokenSource();
    states.Clear();
    var cancelled = false;
    try { await runner.RunAsync(workspace, new ModelSettings { Endpoint = "https://fixture/chat", Model = "fixture" }, "fixture", true, _ => { }, cancel.Token,
        state => { states.Add(state); if (state.ActiveBatches > 0) cancel.Cancel(); }); }
    catch (OperationCanceledException) { cancelled = true; }
    Check(cancelled && states[^1] is { CompletedTasks: 0, ActiveBatches: 0, FailedTasks: 0 }, "cancellation clears in-flight progress without counting failure or completion");
    var attempt = 0;
    using var retryClient = new HttpClient(new ModelFixture { RewriteOutput = text => ++attempt == 1 ? "invalid json" : text });
    states.Clear();
    await new TranslationRunner(retryClient).RunAsync(workspace, new ModelSettings { Endpoint = "https://fixture/chat", Model = "fixture" }, "fixture", true, _ => { }, default, states.Add);
    Check(attempt == 2 && states.Any(x => x.Message.Contains("秒后重试")) && states[^1].CompletedTasks == 1, "retry is visible and tasks are counted only once");
    File.AppendAllText(capture, Capture(7, "月") + "\n"); workspace.ImportCapture(capture);
    Check(await runner.RunAsync(workspace, new ModelSettings { Endpoint = "https://fixture/chat", Model = "fixture" }, "fixture", true, _ => { }, default) == 1, "explicit retry resumes failed work");
    var category = Directory.GetFiles(workspace.CategoryDirectory).First();
    File.AppendAllText(category, "\n");
    var rejected = false;
    try { workspace.Compile(Path.Combine(root, "after-edit.jsonl")); } catch (InvalidOperationException) { rejected = true; }
    Check(rejected, "external edits cannot be overwritten by a stale workspace");
    if (args.Length > 0)
    {
        var actual = new TranslationWorkspace(args[0]);
        var output = Path.Combine(root, "baseline/ui_translations.jsonl");
        var result = actual.Compile(output);
        using var provenance = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[0], "docs/migration-baseline.json")));
        var isBaseline = provenance.RootElement.GetProperty("files").EnumerateArray().Where(x => x.GetProperty("path").GetString()!.StartsWith("translations/ui/source/"))
            .All(x => File.Exists(Path.Combine(args[0], x.GetProperty("path").GetString()!)) &&
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(args[0], x.GetProperty("path").GetString()!)))).Equals(x.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase));
        if (isBaseline)
        {
            Check(result.Entries == 45414, "real migration entry count");
            var original = Path.Combine(args[0], "translations/ui/runtime/ui_translations.jsonl");
            Check(File.ReadAllText(original).Replace("\r\n", "\n") == File.ReadAllText(output).Replace("\r\n", "\n"), "new compiler matches migration baseline (platform newlines normalized)");
        }
        else Check(result.Entries > 0, "current translation workspace compiles after baseline evolves");
        var staticIndex = RuntimeAsset.Load(output);
        foreach (var song in actual.Snapshot().Where(x => x.Category == "item" && x.Field == "item_name" &&
                     x.Identity.GetValueOrDefault("item_type") == "23"))
        {
            Check(song.Translation == song.Source && song.Status is "reviewed" or "verified",
                "song titles retain reviewed original names: " + song.Key);
            Check(!UiRenderedTextTranslator.TryTranslate(song.Source, staticIndex, out _),
                "music titles cannot inherit translated record names through rendered hash fallback: " + song.Key);
        }
        var catalog = StaticUiCatalog.Read(args[0]);
        foreach (var staticCatalogRow in catalog)
        {
            var sample = staticCatalogRow.Source; var expected = staticCatalogRow.Translation;
            if (staticCatalogRow.Handbook)
            {
                Check(staticIndex.TryGetHandbookText(sample, out var heading) && heading == expected,
                    "real handbook heading roundtrip: " + sample);
                continue;
            }
            if (staticCatalogRow.Template)
                for (var parameter = 0; parameter < 4; parameter++)
                {
                    sample = sample.Replace("{" + parameter + "}", (37 + parameter).ToString());
                    expected = expected.Replace("{" + parameter + "}", (37 + parameter).ToString());
                }
            Check(UiRenderedTextTranslator.TryTranslate(sample, staticIndex, out var rendered) && rendered == expected,
                "real static UI catalog row roundtrip: " + staticCatalogRow.Source);
        }
        var articles = HandbookCatalog.Read(args[0], catalog);
        Check(staticIndex.HandbookCount == catalog.Count(row => row.Handbook) + articles.Length,
            "real handbook rows are isolated from the global catalog");
        if (articles.Length > 0)
        {
            using var book = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[0], HandbookCatalog.RelativePath)));
            foreach (var article in book.RootElement.GetProperty("articles").EnumerateArray())
            {
                var source = UiHandbook.ArticleSource(article.GetProperty("section").GetString()!, article.GetProperty("title").GetString()!);
                var body = string.Join("\n", article.GetProperty("paragraphs").EnumerateArray().Select(x => x.GetString()));
                Check(staticIndex.TryGetHandbookText(source, out var translated) && translated == body,
                    "real handbook article roundtrip: " + source);
            }
        }
    }
    tests += await GroupAndSkillTests.Run(root);
    tests += await ReviewTests.Run(root);
    tests += IdentityRepairTests.Run(root);
    tests += MainQuestTests.Run(root);
    tests += StaticUiTests.Run(root);
    tests += await ModelReviewTests.Run(root);
    tests += await ModelTransportTests.Run(root);
    tests += await ModelReviewProtocolTests.Run(root);
    Console.WriteLine($"PASS: {tests} workbench assertions; model and HTTP use fixtures, no live API calls");
}
finally { Directory.Delete(root, true); }
void Check(bool value, string message) { tests++; if (!value) throw new Exception(message); }
string Capture(int id, string text) => JsonData.Write(new CaptureRecord { SchemaVersion = 2, ApiName = "ItemList", Path = "$.result.item_list[].item_name",
    Context = new() { ["item_id"] = id.ToString() }, Source = text, SourceHash = UiJsonTranslator.Sha256(text), FirstSeenUtc = DateTime.UtcNow.ToString("O") });
sealed class ModelFixture : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public int RowsReceived;
    public Action? BeforeResponse;
    public Func<string, string> Translate { get; set; } = _ => "测试译文";
    public Func<string, string> RewriteOutput { get; set; } = text => text;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var requestJson = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var rows = JsonData.Read<List<TranslationEntry>>(requestJson.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
        RowsReceived += rows.Count;
        BeforeResponse?.Invoke();
        var translated = JsonData.Write(rows.Select(x => new { x.Key, x.SourceHash, translation = Translate(x.Source) }));
        return new HttpResponseMessage(Status) { RequestMessage = request, Content = new StringContent(JsonData.Write(new
        { choices = new[] { new { message = new { content = RewriteOutput(translated) } } }, usage = new { prompt_tokens = 100, completion_tokens = 20, total_tokens = 120 } }), Encoding.UTF8, "application/json") };
    }
}
