using TSKHook.Workbench;
try
{
    if (args.FirstOrDefault() == "--export-handbook")
    {
        if (args.Length != 3) throw new ArgumentException("Usage: CompileUiRuntime --export-handbook <workspace> <output.html>");
        var count = HandbookExporter.Export(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
        Console.WriteLine($"Exported {count} articles to {Path.GetFullPath(args[2])}");
        return 0;
    }
    if (args.FirstOrDefault() == "--missing-labels")
    {
        if (args.Length != 3) throw new ArgumentException("Usage: CompileUiRuntime --missing-labels <runtime.jsonl> <scan.jsonl>");
        var index = TSKHook.RuntimeAsset.Load(args[1]);
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        foreach (var line in StaticUiCatalog.MissingCandidates(index, File.ReadLines(args[2])))
            Console.WriteLine(line);
        return 0;
    }
    if (args.FirstOrDefault() == "--preview-names")
    {
        if (args.Length != 3) throw new ArgumentException("Usage: CompileUiRuntime --preview-names <workspace> <game>");
        var count = PreviewInstaller.Names(Path.GetFullPath(args[1]),args[2]);
        Console.WriteLine($"Installed {count} story names.");
        return 0;
    }
    if (args.FirstOrDefault() == "--preview-images")
    {
        if (args.Length != 3) throw new ArgumentException("Usage: CompileUiRuntime --preview-images <workspace> <game>");
        var manifest = PreviewInstaller.Images(Path.GetFullPath(args[1]),args[2]);
        Console.WriteLine($"Installed {manifest.Version}: {manifest.Sprites.Count} sprites, {manifest.Spine.Count} Spine cards, {manifest.Tutorials.Count} tutorial pages, {manifest.BannerCaptions.Count} banner captions.");
        return 0;
    }
    var root = Path.GetFullPath(args.ElementAtOrDefault(0) ?? ".");
    var output = Path.GetFullPath(args.ElementAtOrDefault(1) ?? ".local/compiled/ui_translations.jsonl");
    var result = new TranslationWorkspace(root).Compile(output);
    Console.WriteLine($"Runtime entries: {result.Entries}; validation warnings: {result.Issues.Count}; asset: {result.AssetPath}");
    return 0;
}
catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
