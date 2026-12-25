using System.Text.Json;

namespace Rf4.Ofcm.Core;

public static partial class NativeClientPatchService
{
    private enum Transition { Apply, Reconcile, Restore, Recover }
    private sealed record Change(string Target, string? Before, string? After);
    private sealed record Journal(string Id, List<Change> Changes);
    private static string? HashOrAbsent(string path) => File.Exists(path) ? Sha256File(path) : null;
    private const string BindingFile = "scene-bindings.json";
    private const string JournalFile = "pending.json";

    private static void WriteAtomic<T>(string path, T value)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file,value,JsonOptions);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp,path,true);
        }
        finally { Discard(temp); }
    }

    private static void Discard(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void CleanScratch(string scratch, int n)
    {
        for (int i=0;i<n;i++)
            foreach (string suffix in new[]{".old",".new",".undo"})
                Discard(Path.Combine(scratch,i+suffix));
        try { Directory.Delete(scratch); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string CheckedTarget(string root, string relative, bool metadata = false)
    {
        string path = SafeCombine(root,relative);
        string key = NormalizeRelative(Path.GetRelativePath(root,path));
        if (!key.Equals(relative,StringComparison.OrdinalIgnoreCase) ||
            (key.StartsWith(".ofcm/",StringComparison.OrdinalIgnoreCase) &&
             !(metadata && (key == StateDirectoryName+"/"+StateFileName || key == StateDirectoryName+"/"+BindingFile))))
            throw new InvalidDataException($"Invalid patch destination '{relative}'.");
        return path;
    }

    private static void Publish(string root, string scratch, int i, Change row)
    {
        string target=CheckedTarget(root,row.Target,true);
        if (HashOrAbsent(target)!=row.Before)
            throw new IOException($"File changed during switch: {row.Target}");
        if (row.After is null) File.Delete(target);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(Path.Combine(scratch,i+".new"),target,true);
        }
        if (HashOrAbsent(target)!=row.After)
            throw new IOException($"New file failed verification: {row.Target}");
    }

    // Each old file was retained before the first write. Undo is idempotent
    // even if the process exited during a previous attempt at recovery.
    private static void Undo(string root,string directory)
    {
        string path=Path.Combine(directory,JournalFile);
        var log=JsonSerializer.Deserialize<Journal>(File.ReadAllText(path),JsonOptions)
            ?? throw new InvalidDataException("Unreadable OFCM change journal.");
        if (!Guid.TryParseExact(log.Id,"N",out _)) throw new InvalidDataException("Invalid OFCM change id.");
        string scratch=Path.Combine(directory,"staging",log.Id);
        var restore=new List<int>();
        var problems=new List<string>();
        for(int i=log.Changes.Count-1;i>=0;i--)
        {
            var entry=log.Changes[i];
            string target=CheckedTarget(root,entry.Target,true);
            string? now=HashOrAbsent(target);
            if(now==entry.Before)continue;
            if(now!=entry.After || (entry.Before!=null && HashOrAbsent(Path.Combine(scratch,i+".old"))!=entry.Before))
            {
                problems.Add("Changed file or missing recovery copy: "+entry.Target);
                continue;
            }
            restore.Add(i);
        }
        foreach(int i in restore)
        {
            var entry=log.Changes[i];
            string target=CheckedTarget(root,entry.Target,true);
            if(HashOrAbsent(target)!=entry.After) throw new IOException($"Recovery target changed: {entry.Target}");
            if(entry.Before==null)File.Delete(target);
            else
            {
                string temp=Path.Combine(scratch,i+".undo");
                File.Copy(Path.Combine(scratch,i+".old"),temp,true);
                File.Move(temp,target,true);
            }
            if (HashOrAbsent(target)!=entry.Before) throw new IOException("Recovery failed: "+entry.Target);
        }
        if(problems.Count>0)throw new IOException(string.Join(" ",problems));
        File.Delete(path);
        CleanScratch(scratch,log.Changes.Count);
    }

    private static NativeClientPatchApplyResult Switch(NativeClientPatchPlan plan,string directory,Transition action)
    {
        string root=Path.GetFullPath(directory);
        string native=Path.Combine(root,StateDirectoryName);
        string statePath=Path.Combine(native,StateFileName);
        string journal=Path.Combine(native,JournalFile);
        NativeClientPatchApplyResult Failed(string message) => new(){Ok=false,StatePath=statePath,Messages=new[]{message}};
        if (plan.HasBlockingIssues || plan.ManagedScenes.Any(s=>s.BuildIndex<0 ||
            !plan.Files.Any(f=>f.OwnerModId==s.OwnerModId && f.TargetRelativePath==s.TargetRelativePath &&
                f.Id==s.OwnerModId+".managed-scene."+s.SceneName)))
            return Failed("Cannot apply an invalid or incomplete native plan. "+string.Join(" ",plan.Issues));
        try
        {
            Directory.CreateDirectory(native);
            using var checkpoint=new FileStream(Path.Combine(native,"switch.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            if (File.Exists(journal))
            {
                Undo(root,native);
                if (action!=Transition.Recover && action!=Transition.Restore)
                    return Failed("Previous installation recovered. Prepare the requested mods again.");
                if(action==Transition.Recover)
                    return new(){Ok=true,Changed=true,Messages=new[]{"Recovered the previous native installation."}};
            }
            if(action==Transition.Recover)return Current();
            var state=File.Exists(statePath)?ReadState(statePath):null;
            var original=state?.Files.ToDictionary(f=>f.TargetRelativePath,StringComparer.OrdinalIgnoreCase)
                ??new Dictionary<string,NativeClientPatchStateFile>(StringComparer.OrdinalIgnoreCase);
            if(state!=null)
            {
                var errors=CheckTransaction(state,root,action==Transition.Restore);
                if(errors.Count>0)return Failed(string.Join(" ",errors));
            }
            var desired=plan.Files.Where(f=>f.Status==NativePatchStatuses.Pending ||
                (f.Status==NativePatchStatuses.UpToDate && original.TryGetValue(f.TargetRelativePath,out var prior) && Matches(prior,f)))
                .ToDictionary(f=>f.TargetRelativePath,StringComparer.OrdinalIgnoreCase);
            if (state!=null)
            {
                bool sameFiles=original.Count==desired.Count && original.Values.All(row=>
                    desired.TryGetValue(row.TargetRelativePath,out var file) && Matches(row,file) &&
                    file.OwnerModId==row.OwnerModId && file.Id==row.Id);
                if (!sameFiles && action==Transition.Apply)
                    return Failed("Existing native transaction differs. Reconcile against the original baseline first.");
                if(sameFiles && state.Resources.SequenceEqual(plan.Resources) && BindingsMatch(plan,native))
                    return Current();
            }
            else if(desired.Count==0)return Current();
            return Commit(plan,root,native,original,desired,state,action);
        }
        catch(Exception e){return Failed(e.Message);}
    }

    private static bool BindingsMatch(NativeClientPatchPlan plan,string native)
    {
        if(plan.NextBindings==null)return true;
        string path=Path.Combine(native,BindingFile);
        if(!File.Exists(path))return false;
        var current=JsonSerializer.Deserialize<NativeSceneBindingState>(File.ReadAllText(path),JsonOptions);
        static IEnumerable<(string,int,string,string)> Keys(NativeSceneBindingState b) =>
            b.Scenes.Select(s=>(s.SceneKey,s.BuildIndex,s.SceneAssetPath,s.SourceSha256));
        return current!=null && current.BaselineSceneCount==plan.NextBindings.BaselineSceneCount &&
            Keys(current).SequenceEqual(Keys(plan.NextBindings));
    }

    private static NativeClientPatchApplyResult Commit(NativeClientPatchPlan plan,string root,string native,
        Dictionary<string,NativeClientPatchStateFile> original, Dictionary<string,NativeClientPatchEntry> desired,
        NativeClientPatchState? state, Transition action)
    {
        string id=Guid.NewGuid().ToString("N");
        string backup=Path.Combine(native,"backup",id);
        string scratch=Path.Combine(native,"staging",id);
        string journal=Path.Combine(native,JournalFile);
        string statePath=Path.Combine(native,StateFileName);
        Directory.CreateDirectory(scratch);
        var changes=new List<Change>();
        var files=new List<NativeClientPatchStateFile>();
        var createdBackups=new List<string>();
        bool committed=false;

        void Stage(string key, string? before, string? after, Action<string>? create)
        {
            string target=CheckedTarget(root,key,true);
            if(HashOrAbsent(target)!=before)throw new IOException("File changed after preflight: "+key);
            if(before==after)return;
            int i=changes.Count;
            changes.Add(new(key,before,after));
            if(before!=null)
            {
                string old=Path.Combine(scratch,i+".old");
                File.Copy(target,old);
                if(Sha256File(old)!=before)throw new IOException("Previous file changed during backup: "+key);
            }
            if(after==null)return;
            string next=Path.Combine(scratch,i+".new");
            create!(next);
            if(Sha256File(next)!=after)throw new InvalidDataException("Staged file differs from plan: "+key);
        }
        void Metadata(string name,object? data)
        {
            string key=StateDirectoryName+"/"+name;
            byte[]? bytes=data==null?null:JsonSerializer.SerializeToUtf8Bytes(data,JsonOptions);
            string? hash=bytes==null?null:Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            Stage(key,HashOrAbsent(Path.Combine(native,name)),hash,path=>File.WriteAllBytes(path,bytes!));
        }
        try
        {
            foreach(var file in desired.Values)
            {
                string key=file.TargetRelativePath;
                string target=CheckedTarget(root,key);
                if (!target.Equals(file.TargetPath,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Plan belongs to another installation: "+key);
                bool owned=original.TryGetValue(key,out var previous);
                string baseline=owned?previous!.BackupPath:target;
                string? baseHash=owned?previous!.OriginalSha256:HashOrAbsent(target);
                if(!string.Equals(baseHash,file.BaseSha256,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Original file differs from plan: {key}");
                if(baseHash!=null && !file.Backup)
                    throw new InvalidOperationException("Backup required for original file: "+key);
                string copy="";
                // The previous backup has already been verified. Reuse immutable originals
                // so a map reorder does not duplicate the largest game bundles on disk.
                if(owned && baseHash!=null) copy=baseline;
                else if(baseHash!=null)
                {
                    copy=SafeCombine(backup,key);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(baseline,copy);
                    createdBackups.Add(copy);
                    if(Sha256File(copy)!=baseHash)throw new IOException("Backup verification failed: "+key);
                }
                Stage(key,owned?previous!.InstalledSha256:baseHash,file.TargetSha256,
                    p=>MaterializeSource(file,p,baseline));
                files.Add(new NativeClientPatchStateFile{
                    Id=file.Id,OwnerModId=file.OwnerModId,TargetRelativePath=key,TargetPath=target,
                    BackupPath=copy,OriginalExists=baseHash!=null,OriginalSha256=baseHash,InstalledSha256=file.TargetSha256
                });
            }
            foreach(var old in original.Values)
            {
                string key=old.TargetRelativePath;
                if(desired.ContainsKey(key))continue;
                CheckedTarget(root,key);
                if(action==Transition.Restore && HashOrAbsent(old.TargetPath)==old.OriginalSha256)continue;
                Stage(key,old.InstalledSha256,old.OriginalSha256,p=>File.Copy(old.BackupPath,p));
            }

            if(plan.NextBindings!=null || (state!=null && plan.ManagedScenes.Count==0 &&
                state.Files.Any(f=>f.Id=="ofcm.native.scene-merge.globalgamemanagers")))
                Metadata(BindingFile,plan.NextBindings);
            if (createdBackups.Count == 0 && state != null) backup = state.BackupDirectory;
            Metadata(StateFileName,files.Count==0?null:new NativeClientPatchState{
                GameDirectory=root,BackupDirectory=backup,CreatedUtc=DateTime.UtcNow.ToString("O"),
                Files=files,Resources=plan.Resources
            });

            // All originals, decoded patches and generated outputs have been verified.
            // Publish only after writing a recovery point that survives process exit.
            WriteAtomic(journal,new Journal(id,changes));
            for(int i=0;i<changes.Count;i++)Publish(root,scratch,i,changes[i]);
            File.Delete(journal);
            committed=true;
            return new(){Ok=true,Changed=changes.Count>0,StatePath=statePath,
                BackupDirectory=files.Count==0?state?.BackupDirectory:backup,
                Messages=changes.Select(x=>(x.After==null?"removed ":"committed ")+x.Target).ToArray()};
        }
        catch(Exception ex)
        {
            if(File.Exists(journal))
            {
                try { Undo(root,native); }
                catch(Exception undo){throw new IOException(ex.Message+" Recovery pending: "+undo.Message,ex);}
            }
            throw;
        }
        finally
        {
            if(!File.Exists(journal))
            {
                CleanScratch(scratch,changes.Count);
                if(!committed)foreach(string path in createdBackups)Discard(path);
            }
        }
    }
}
