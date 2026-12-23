using System.Security.Cryptography;

namespace TSKHook.Workbench;

public static class PreviewInstaller
{
    private static string PluginDirectory(string game)
    {
        var plugins = Path.Combine(Path.GetFullPath(game), "BepInEx", "plugins");
        if (!Directory.Exists(plugins)) throw new DirectoryNotFoundException("游戏目录中没有 BepInEx/plugins。");
        return Directory.CreateDirectory(Path.Combine(plugins, "TSKHook")).FullName;
    }

    private static void CopyVerified(string source, string target, Action<string> verify)
    {
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temp);
            verify(temp);
            // Copy preserves the source timestamp. The plugin watches the destination.
            File.SetLastWriteTimeUtc(temp, DateTime.UtcNow);
            File.Move(temp, target, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Text(PackageResult package, string game) =>
        CopyVerified(package.Compilation.AssetPath, Path.Combine(PluginDirectory(game), "ui_preview.jsonl"),
            path => TranslationPackageStore.Verify(path, package.Manifest));

    public static int Names(string root, string game)
    {
        var source = Path.Combine(root, "translations", "ui", "TskNames.json");
        var dest = Directory.CreateDirectory(Path.Combine(PluginDirectory(game), "story_preview")).FullName;
        var count = 0;
        CopyVerified(source, Path.Combine(dest, "names.json"),
            path => count = StoryDictionary.ReadFile(path, local: true).Count);
        return count;
    }

    public static UiImageManifest Images(string root, string game)
    {
        var source = Path.Combine(root, "translations", "images", "ui_images");
        var manifest = PreparedImagePackage.Load(source).Manifest;
        var dest = Directory.CreateDirectory(Path.Combine(PluginDirectory(game), "ui_images_preview")).FullName;
        static bool Matches(string path, string hash)
        {
            if (!File.Exists(path)) return false;
            using var file = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file)).Equals(hash, StringComparison.OrdinalIgnoreCase);
        }
        string Install(string name, string hash)
        {
            if (Path.GetFileName(name) != name) throw new InvalidDataException("预览图片必须位于清单同级目录。");
            var file = UiImageManifest.AssetPath(source, name);
            // Never overwrite pixels used by the last valid manifest. Updating an
            // existing name stages a new immutable copy until commit.
            if (Matches(Path.Combine(dest, name), hash)) return name;
            var target = File.Exists(Path.Combine(dest, name)) ? "preview-" + hash + ".png" : name;
            var path = Path.Combine(dest, target);
            if (!Matches(path, hash))
                CopyVerified(file, path, temp =>
                {
                    if (!Matches(temp, hash)) throw new InvalidDataException("复制过程中图片有变更，请重新安装。");
                });
            return target;
        }
        foreach (var rule in manifest.Sprites) rule.File = Install(rule.File, rule.Sha256);
        foreach (var region in manifest.Spine.SelectMany(card => card.Regions))
            region.File = Install(region.File, region.Sha256);
        AtomicData.Write(Path.Combine(dest, "manifest.json"), JsonData.Write(manifest));
        return manifest;
    }
}
