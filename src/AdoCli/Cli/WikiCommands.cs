namespace AdoCli.Cli;

using AdoCli.Api;

/// <summary>
/// ado wiki list | ado wiki page list|show|create|edit: the wikis of a project and their pages. The project wiki is used
/// unless --wiki names another one; a code wiki is read and written on --branch, by default its first
/// published one. Edits name the page version they replace, so a change someone else saved in between is never overwritten.
/// </summary>
public static class WikiCommands
{
    /// <summary>The JSON of 'wiki page show' and of a saved page: the page with the version an edit must name (eTag).</summary>
    public sealed record PageResult(string Wiki, string? Version, string Path, int? Id, string? ETag, string? Content, string? GitItemPath, string? RemoteUrl);

    /// <summary>Dispatches ado wiki list and ado wiki page &lt;subcommand&gt;.</summary>
    public static Task<int> RunAsync(Context ctx) => (ctx.Args.At(1), ctx.Args.At(2)) switch
    {
        ("list", _) => ListAsync(ctx),
        ("page", "list") => PageListAsync(ctx),
        ("page", "show") => PageShowAsync(ctx),
        ("page", "create") => PageSaveAsync(ctx, create: true),
        ("page", "edit") => PageSaveAsync(ctx, create: false),
        ("page", var sub) => throw AdoException.Usage($"unknown command 'wiki page{(sub is null ? "" : " " + sub)}'; use list, show, create or edit. Run 'ado wiki --help'."),
        (var sub, _) => throw AdoException.Usage($"unknown command 'wiki {sub}'. Run 'ado wiki --help'."),
    };

    /// <summary>ado wiki list: name, type, id and, for code wikis, repository folder and published branches.</summary>
    public static async Task<int> ListAsync(Context ctx)
    {
        var wikis = (await ctx.Client.GetWikisAsync(ctx.RequireProject())).OrderBy(w => w.IsCodeWiki).ThenBy(w => w.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (ctx.Json)
            return Output.WriteJson(wikis);
        if (wikis.Count == 0)
        {
            Console.Error.WriteLine("The project has no wiki.");
            return 0;
        }
        Output.Table(["NAME", "TYPE", "ID", "VERSIONS", "FOLDER"], wikis.Select(w => new[]
        {
            w.Name, w.IsCodeWiki ? "code" : "project", w.Id.ToString(),
            string.Join(", ", (w.Versions ?? []).Select(v => v.Version)), w.MappedPath ?? "",
        }));
        return 0;
    }

    /// <summary>ado wiki page list [path]: the page and every page below it (default: the whole wiki), one path per line.</summary>
    public static async Task<int> PageListAsync(Context ctx)
    {
        var (project, wiki, version) = await WikiAsync(ctx);
        var root = await ctx.Client.GetWikiPageTreeAsync(project, wiki, PagePath(ctx.Args.At(3) ?? "/"), version);
        var pages = Flatten(root).Where(p => p.Path != "/").ToList();
        if (ctx.Json)
            return Output.WriteJson(pages.Select(p => new { p.Path, p.Id, p.IsParentPage, p.Order, p.GitItemPath, p.RemoteUrl }));
        foreach (var p in pages)
            Console.WriteLine(p.Path);
        return 0;
    }

    /// <summary>
    /// ado wiki page show &lt;path&gt;: the page's Markdown, unchanged, so it can be redirected to a file and edited; --json
    /// adds the page version (eTag) to pass to 'page edit --if-match'.
    /// </summary>
    public static async Task<int> PageShowAsync(Context ctx)
    {
        var path = PagePath(Target(ctx, "show <path>"));
        var (project, wiki, version) = await WikiAsync(ctx);
        var (page, etag) = await ctx.Client.GetWikiPageAsync(project, wiki, path, version);
        if (ctx.Json)
            return Output.WriteJson(Result(wiki, version, page, etag));
        Console.Write(page.Content ?? "");
        if (page.Content is { Length: > 0 } c && !c.EndsWith('\n'))
            Console.WriteLine();
        return 0;
    }

    /// <summary>
    /// ado wiki page create|edit &lt;path&gt; (--file f | --content text): creates a page, or replaces the content of an existing
    /// one. edit replaces the version given by --if-match, else the one it reads just before saving; either way the server
    /// refuses (exit 6) if the page changed since. Unchanged content is not saved; --dry-run only reports what would change.
    /// </summary>
    public static async Task<int> PageSaveAsync(Context ctx, bool create)
    {
        var a = ctx.Args;
        var sub = create ? "create" : "edit";
        var path = PagePath(Target(ctx, $"{sub} <path> --file <file>|--content <text>"));
        var content = Content(a);
        if (create && a.Get("--if-match") is not null)
            throw AdoException.Usage("--if-match is for 'wiki page edit'; a new page has no version yet");

        var (project, wiki, version) = await WikiAsync(ctx);
        string? etag = null;
        string? current = null;
        if (!create)
        {
            var (page, latest) = await ctx.Client.GetWikiPageAsync(project, wiki, path, version);
            current = page.Content ?? "";
            if (a.Get("--if-match") is { } expected)
            {
                // Checked here for a clear message; the server checks it again when saving.
                if (latest is not null && !SameVersion(expected, latest))
                    throw new AdoException($"page {path} changed since version {expected.Trim('"')} (now {latest}); show it again and redo the change", AdoException.Conflict);
                etag = expected;
            }
            else
                etag = latest;
        }

        var where = $"page {path} of wiki {wiki.Name}{(version is null ? "" : $" ({version})")}";
        if (current is not null && Normalize(current) == Normalize(content))
        {
            Console.Error.WriteLine($"No changes to {where}.");
            return 0;
        }
        if (a.Has("--dry-run"))
        {
            Console.Error.WriteLine(create
                ? $"Would create {where} ({Lines(content)} lines)."
                : $"Would update {where}: {Summary(current!, content)}.");
            return 0;
        }

        var (saved, newTag) = await ctx.Client.PutWikiPageAsync(project, wiki, path, version, content, etag, a.Get("--comment"));
        if (ctx.Json)
            return Output.WriteJson(Result(wiki, version, saved, newTag) with { Content = null });
        Console.Error.WriteLine($"{(create ? "Created" : "Updated")} {where}");
        if (saved.RemoteUrl is { } url)
            Console.WriteLine(url);
        return 0;
    }

    /// <summary>
    /// The project, the wiki to use and its version (branch, for a code wiki): --wiki by name or id, else the project wiki,
    /// else the project's only wiki.
    /// </summary>
    public static async Task<(string Project, Wiki Wiki, string? Version)> WikiAsync(Context ctx)
    {
        var project = ctx.RequireProject();
        Wiki wiki;
        if (ctx.Args.Get("--wiki") is { Length: > 0 } name)
            wiki = await ctx.Client.GetWikiAsync(project, name);
        else
        {
            var wikis = await ctx.Client.GetWikisAsync(project);
            wiki = wikis.FirstOrDefault(w => !w.IsCodeWiki) ?? (wikis.Count == 1 ? wikis[0]
                : wikis.Count == 0 ? throw new AdoException($"project {project} has no wiki", AdoException.NotFound)
                : throw AdoException.Usage($"project {project} has {wikis.Count} code wikis and no project wiki; pass --wiki <name>: {string.Join(", ", wikis.Select(w => w.Name))}"));
        }

        var version = ctx.Args.Get("--branch") is { Length: > 0 } v ? v
            : wiki.IsCodeWiki ? wiki.Versions?.FirstOrDefault()?.Version ?? throw AdoException.Usage($"code wiki {wiki.Name} has no published branch; pass --branch <branch>")
            : null;
        if (version is not null && !wiki.IsCodeWiki)
            throw AdoException.Usage($"--branch is only for code wikis; {wiki.Name} is a project wiki");
        return (project, wiki, version is null ? null : Output.Branch(version));
    }

    /// <summary>A page path as the server expects it: starting with '/', without a trailing one, dashes kept as typed.</summary>
    public static string PagePath(string path) => "/" + path.Trim().Trim('/');

    /// <summary>The new content: --file (- reads stdin) or --content, exactly one of them.</summary>
    public static string Content(Args a)
    {
        var file = a.Get("--file");
        var text = a.Get("--content");
        if ((file is null) == (text is null))
            throw AdoException.Usage("pass the page content with --file <file> (- reads stdin) or --content <text>");
        if (text is not null)
            return text;
        if (file == "-")
            return Console.In.ReadToEnd();
        return File.Exists(file) ? File.ReadAllText(file!) : throw AdoException.Usage($"file not found: {file}");
    }

    /// <summary>The page and every page below it, depth first, in wiki order.</summary>
    public static IEnumerable<WikiPage> Flatten(WikiPage page)
    {
        yield return page;
        foreach (var child in (page.SubPages ?? []).OrderBy(p => p.Order ?? int.MaxValue))
            foreach (var p in Flatten(child))
                yield return p;
    }

    /// <summary>"3 lines added, 1 removed (12 → 14 lines)": a count of the lines only in one of the two versions.</summary>
    public static string Summary(string before, string after)
    {
        var old = Normalize(before).Split('\n');
        var now = Normalize(after).Split('\n');
        var removed = Multiset(old);
        var added = 0;
        foreach (var line in now)
        {
            if (removed.TryGetValue(line, out var n) && n > 0)
                removed[line] = n - 1;
            else
                added++;
        }
        return $"{added} line{(added == 1 ? "" : "s")} added, {removed.Values.Sum()} removed ({Lines(before)} → {Lines(after)} lines)";
    }

    static Dictionary<string, int> Multiset(IEnumerable<string> lines)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var l in lines)
            d[l] = d.GetValueOrDefault(l) + 1;
        return d;
    }

    static int Lines(string text) => Normalize(text) is { Length: > 0 } t ? t.Split('\n').Length : 0;

    // Line endings and a final newline do not count as a change.
    static string Normalize(string text) => text.ReplaceLineEndings("\n").TrimEnd('\n');

    static bool SameVersion(string a, string b) => a.Trim('"') == b.Trim('"');

    static PageResult Result(Wiki wiki, string? version, WikiPage page, string? etag) =>
        new(wiki.Name, version, page.Path, page.Id, etag, page.Content, page.GitItemPath, page.RemoteUrl);

    static string Target(Context ctx, string usage) =>
        ctx.Args.At(3) is { Length: > 0 } t ? t : throw AdoException.Usage($"usage: ado wiki page {usage}");
}
