using TotalWarModTool.PackFiles;

namespace TotalWarModTool.Projects.Tests;

// Runs alone: other tests at the same time would change the measured memory.
[CollectionDefinition("Memory", DisableParallelization = true)]
public class MemoryCollection;

[Collection("Memory")]
public class NameClashesTests
{
    private static PackEntry[] Entries(IEnumerable<string> paths) => paths.Select(path => new PackEntry(path, 0, 0, false)).ToArray();

    [Fact] public void Finds_the_same_reasons_as_the_plain_check()
    {
        var random = new Random(1);
        for (var run = 0; run < 5000; run++)
        {
            // Few names, so that duplicates, other spellings and files in the place of folders are frequent.
            var paths = Enumerable.Range(0, random.Next(1, 14))
                .Select(_ => string.Join('/', Enumerable.Range(0, random.Next(1, 5)).Select(_ => "aAbB"[random.Next(4)])))
                .ToArray();
            Assert.Equal(PlainCheck(paths), PackImporter.ComputeSkips(Entries(paths)));
        }
    }

    [Fact] public void Deep_folders_need_little_memory()
    {
        // About 10 MB of index: 41,000 paths with 119 folders each, none shared.
        var tail = string.Concat(Enumerable.Repeat("a/", 118)) + "b";
        var entries = Entries(Enumerable.Range(0, 41_000).Select(i => $"{i:x6}/{tail}"));
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var clashes = new NameClashes(entries);
        foreach (var entry in entries)
        {
            Assert.Null(clashes.Reason(entry.Path));
            clashes.Add(entry.Path);
        }

        var held = GC.GetTotalMemory(forceFullCollection: true) - before;
        GC.KeepAlive(clashes);
        Assert.True(held < 150_000_000, $"{held:N0} bytes held");
    }

    // The check as it is easiest to understand: every folder of every file is kept.
    private static string?[] PlainCheck(string[] paths)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var reasons = new string?[paths.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            var above = Folders(path).ToList();
            reasons[i] = files.TryGetValue(path, out var same) ? $"duplicate of '{same}'"
                : folders.TryGetValue(path, out var child) ? $"'{child}' is a file and a folder"
                : above.Find(files.ContainsKey) is { } parent ? $"'{files[parent]}' is a file and a folder"
                : null;
            if (reasons[i] is null)
            {
                files[path] = path;
                above.ForEach(folder => folders.TryAdd(folder, path));
            }
        }

        return reasons;
    }

    // "a/b/c" is in the folders "a" and "a/b".
    private static IEnumerable<string> Folders(string path)
    {
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            yield return path[..slash];
        }
    }
}
