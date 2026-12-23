using TSKHook;
using TSKHook.Workbench;

internal static class MainQuestTests
{
    internal static int Run(string root)
    {
        int checks=0;
        void Check(bool ok,string msg)
        {
            ++checks;
            if (!ok) throw new Exception("quest titles: "+msg);
        }
        var folder=Path.Combine(root,"map");
        Directory.CreateDirectory(folder);
        var workspace=new TranslationWorkspace(folder);
        workspace.Reload();
        var file=Path.Combine(folder,"sample.jsonl");
        static string Row(string source,string quest,string? stage=null,string field="stage_name",bool drop=false)
        {
            var context=new Dictionary<string,string> {["quest_id"]=quest};
            if (stage!=null) context["stage_id"]=stage;
            return JsonData.Write(new CaptureRecord {
                SchemaVersion=2, ApiName=drop ? "EquipDropStageSearch" : "MainStageList", Context=context,
                Path=(drop ? "$.result.drop_stage_list[]" : "$.result.contents_list[].quest_list[]") +
                    (stage==null ? "." : ".stage_list[].") + field,
                Source=source,SourceHash=UiJsonTranslator.Sha256(source) }) + "\n";
        }
        const string a="第74任務 教皇庁跡地夕暮れＡ", b="第74任務 教皇庁跡地夕暮れＢ";
        const string hard="裏・第74任務 教皇庁跡地夕暮れＡ", prior="裏・第73任務 広場Ｅ";
        const string qa="第74号任务 教皇厅遗址（黄昏） A", qb="第74号任务 教皇厅遗址（黄昏） B";
        File.WriteAllText(file,Row(a,"10074","10074101",drop:true)+Row(b,"10074","10074102",drop:true)+
            Row(hard,"10074","10074201",drop:true)+Row(prior,"10073","10073205",drop:true)+
            Row("第73任務 広場Ａ","10073","10073101",drop:true));
        Check(workspace.ImportCapture(file).Added==5,"load drop tables");
        foreach (var row in workspace.Snapshot())
            workspace.Edit(row.Key,row.SourceHash,row.Source switch
            {
                a=>qa, b=>qb, hard=>"困难·"+qa, prior=>"困难·第73号任务 广场 E",_=>"第73号任务 广场 A"
            },"reviewed");
        File.AppendAllText(file,Row("教皇庁跡地夕暮れ","10074",null,"quest_name")+
            Row(a,"10074","10074101")+Row("第74任務 教皇庁跡地夕暮れＣ","10074","10074103")+
            Row(" "+hard+"を解放","10074","10000299","unlock_condition")+
            Row(b+"\n"+prior+" をクリア","10074","10074201","unlock_condition")+
            Row(a+" をクリア","10074","10074102","unlock_condition")+
            Row(a,"10074","10074202")+Row(b,"10075","10075102")+
            Row("別の地名","10075",null,"quest_name")+Row("第74任務 不明Ｄ","10074","10074104")+
            Row(b+"\n裏・第73任務 別名Ｅ をクリア","10074","10074202","unlock_condition"));
        Check(workspace.ImportCapture(file) is {Added:11,Reused:6},"only verified rows are filled");
        TranslationEntry Find(string? stage,string field="stage_name") => workspace.Snapshot().Single(x=>
            x.Key.Contains("MainStageList") && x.Field==field && x.Identity.GetValueOrDefault("stage_id")==stage &&
            x.Identity["quest_id"]=="10074");
        Check(Find(null,"quest_name").Translation=="教皇厅遗址（黄昏）","reuse place");
        Check(Find("10074103").Translation=="第74号任务 教皇厅遗址（黄昏） C","letter and id");
        Check(Find("10000299","unlock_condition").Translation==" 解锁困难·"+qa,"hard prefix and leading space");
        Check(Find("10074201","unlock_condition").Translation=="通关"+qb+"\n通关困难·第73号任务 广场 E",
            "previous chapter and line layout");
        Check(Find("10074102","unlock_condition").Translation=="通关"+qa,"single prerequisite");
        Check(Find("10074202").Status=="new" && Find("10074202","unlock_condition").Status=="new" &&
            workspace.ReuseTranslations()==0,"generic reuse cannot bypass identity check");
        File.AppendAllText(file,Row("更新后的标题","10074",null,"quest_name"));
        Check(workspace.ImportCapture(file).Changed==1 && Find(null,"quest_name").Status=="stale","changed identity goes to review");
        var evidence=workspace.Snapshot().Single(x=>x.Source==b && x.Field=="stage_name" && x.Key.Contains("EquipDropStageSearch"));
        workspace.Edit(evidence.Key,evidence.SourceHash,"第74号任务 另一个译名 B","reviewed");
        File.AppendAllText(file,Row("第74任務 教皇庁跡地夕暮れＥ","10074","10074105"));
        Check(workspace.ImportCapture(file).Reused==0 && Find("10074105").Status=="new","disagreement blocks whole map");
        workspace.Edit(evidence.Key,evidence.SourceHash,qb,"reviewed");
        Check(workspace.ReuseTranslations()==1 && Find("10074105").Translation=="第74号任务 教皇厅遗址（黄昏） E",
            "manual reuse after resolving conflict");
        File.AppendAllText(file,Row("第74任務 教皇庁跡地夕暮れＦ","10074","10074106")+
            Row("第74任務 新しい場所Ｂ","10074","10074102",drop:true));
        Check(workspace.ImportCapture(file) is {Changed:1,Reused:0} && Find("10074106").Status=="new",
            "an incoming change to the drop table must invalidate older evidence first");
        return checks;
    }
}
