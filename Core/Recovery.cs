using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Beg1nnnerOS.Core;

internal static class Recovery
{
    internal static string Folder => Path.Combine(Config.Root,"recovery","previous");
    internal static void Capture()
    {
        var root=Path.GetDirectoryName(Folder);
        Directory.CreateDirectory(root);
        var source=Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (source.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Запустите обновление из основной папки программы");
        var stage=Path.Combine(root,Guid.NewGuid().ToString("N"));
        var old=stage+".old";
        Directory.CreateDirectory(stage);
        try
        {
            void Copy(string file)
            {
                var target=Path.Combine(stage,Path.GetRelativePath(source,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file,target);
                using var src=File.OpenRead(file);
                using var dst=File.OpenRead(target);
                if (!SHA256.HashData(src).SequenceEqual(SHA256.HashData(dst))) throw new IOException("Не удалось проверить резервную копию программы");
            }
            foreach (var file in Directory.EnumerateFiles(source))
            {
                var name=Path.GetFileName(file);
                if (name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) || name.StartsWith("Beg1nnnerOS.",StringComparison.OrdinalIgnoreCase)
                    || name is "app.ico" or "CHANGELOG.md" or "createdump.exe") Copy(file);
            }
            var options=new EnumerationOptions { RecurseSubdirectories=true, AttributesToSkip=FileAttributes.ReparsePoint, IgnoreInaccessible=false };
            foreach (var dir in new[]{"wwwroot","runtimes","ru","en","win-x64"})
            {
                var path=Path.Combine(source,dir);
                if (Directory.Exists(path)) foreach (var file in Directory.EnumerateFiles(path,"*",options)) Copy(file);
            }
            if (!File.Exists(Path.Combine(stage,"Beg1nnnerOS.exe")) || !File.Exists(Path.Combine(stage,"wwwroot","panel.html")))
                throw new IOException("Не удалось подготовить предыдущую версию");
            if (Directory.Exists(Folder)) Directory.Move(Folder,old);
            try { Directory.Move(stage,Folder); }
            catch { if (Directory.Exists(old)) Directory.Move(old,Folder); throw; }
            if (Directory.Exists(old)) Directory.Delete(old,true);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage,true); }
    }
}
