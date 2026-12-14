namespace AdoCli.Tests;

using System.Net;
using System.Text;
using AdoCli.Api;
using AdoCli.Cli;

[Collection("Console output tests")]
public class WikiTests
{
    const string ProjectWikiId = "11111111-1111-1111-1111-111111111111";
    const string CodeWikiId = "22222222-2222-2222-2222-222222222222";

    const string Wikis = $$"""
        {"value":[
          {"id":"{{CodeWikiId}}","name":"Docs.wiki","type":"codeWiki","mappedPath":"/docs","versions":[{"version":"main"}]},
          {"id":"{{ProjectWikiId}}","name":"Platform.wiki","type":"projectWiki"}]}
        """;

    const string CodeWikiOnly = $$"""
        {"value":[{"id":"{{CodeWikiId}}","name":"Docs.wiki","type":"codeWiki","versions":[{"version":"main"}]}]}
        """;

    const string HomePage = """{"id":7,"path":"/Home","content":"# Home\nold line\n","remoteUrl":"https://tfs/Platform/_wiki/wikis/Platform.wiki/7/Home"}""";

    static Context Ctx(StubHandler stub, params string[] argv) =>
        new(Args.Parse(argv), new Config(), new AdoClient("https://tfs", "pat", handler: stub));

    static HttpResponseMessage Page(string body, string etag, HttpStatusCode status = HttpStatusCode.OK)
    {
        var r = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue($"\"{etag}\"");
        return r;
    }

    static async Task<(int Code, string Out, string Err)> Capture(Func<Task<int>> run)
    {
        var (o, e) = (Console.Out, Console.Error);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (await run(), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(o);
            Console.SetError(e);
        }
    }

    [Fact]
    public async Task ShowPrintsTheMarkdownOfTheProjectWikiPage()
    {
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(Wikis) : Page(HomePage, "v1"));

        var (code, output, _) = await Capture(() => WikiCommands.RunAsync(Ctx(stub, "wiki", "page", "show", "Home", "--project", "Platform")));

        Assert.Equal(0, code);
        Assert.Equal("# Home\nold line\n", output.ReplaceLineEndings("\n"));
        Assert.Equal("https://tfs/Platform/_apis/wiki/wikis?api-version=5.0", stub.Requests[0].Url);
        Assert.Equal($"https://tfs/Platform/_apis/wiki/wikis/{ProjectWikiId}/pages?path=%2FHome&includeContent=true&api-version=5.0", stub.Requests[1].Url);
    }

    [Fact]
    public async Task ShowJsonIncludesTheETagWithoutQuotes()
    {
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(Wikis) : Page(HomePage, "abc123"));

        var (_, output, _) = await Capture(() => WikiCommands.RunAsync(Ctx(stub, "wiki", "page", "show", "/Home", "--project", "Platform", "--json")));

        Assert.Contains("\"eTag\": \"abc123\"", output);
        Assert.Contains("\"wiki\": \"Platform.wiki\"", output);
    }

    [Fact]
    public async Task EditSendsTheVersionItReadAsIfMatch()
    {
        var stub = new StubHandler(n => n switch
        {
            0 => StubHandler.Json(Wikis),
            1 => Page(HomePage, "v1"),
            _ => Page("""{"id":7,"path":"/Home","content":"# Home\nnew line\n"}""", "v2"),
        });
        var ctx = Ctx(stub, "wiki", "page", "edit", "/Home", "--project", "Platform", "--content", "# Home\nnew line\n", "--comment", "Fix");

        var (code, _, err) = await Capture(() => WikiCommands.RunAsync(ctx));

        Assert.Equal(0, code);
        var put = stub.Requests[2];
        Assert.Equal(HttpMethod.Put, put.Method);
        Assert.Equal($"https://tfs/Platform/_apis/wiki/wikis/{ProjectWikiId}/pages?path=%2FHome&comment=Fix&api-version=5.0", put.Url);
        Assert.Contains("\"content\":", put.Body);
        Assert.Contains("new line", put.Body);
        Assert.Contains("Updated page /Home of wiki Platform.wiki", err);
    }

    [Fact]
    public async Task EditPutsTheQuotedIfMatchHeader()
    {
        var headers = new List<string>();
        var handler = new RecordingHandler(req =>
        {
            if (req.Headers.TryGetValues("If-Match", out var v))
                headers.AddRange(v);
            return req.Method == HttpMethod.Put ? Page("""{"path":"/Home"}""", "v2")
                : req.RequestUri!.AbsolutePath.EndsWith("/pages") ? Page(HomePage, "v1")
                : StubHandler.Json(Wikis);
        });
        var ctx = new Context(Args.Parse(["wiki", "page", "edit", "/Home", "--project", "Platform", "--content", "x"]), new Config(),
            new AdoClient("https://tfs", "pat", handler: handler));

        await Capture(() => WikiCommands.RunAsync(ctx));

        Assert.Equal(["\"v1\""], headers);
    }

    [Fact]
    public async Task EditWithAStaleIfMatchIsAConflictAndSavesNothing()
    {
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(Wikis) : Page(HomePage, "v2"));
        var ctx = Ctx(stub, "wiki", "page", "edit", "/Home", "--project", "Platform", "--content", "x", "--if-match", "v1");

        var e = await Assert.ThrowsAsync<AdoException>(() => WikiCommands.RunAsync(ctx));

        Assert.Equal(AdoException.Conflict, e.ExitCode);
        Assert.DoesNotContain(stub.Requests, r => r.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task ServerRejectingTheVersionIsAConflict()
    {
        var stub = new StubHandler(n => n switch
        {
            0 => StubHandler.Json(Wikis),
            1 => Page(HomePage, "v1"),
            _ => new HttpResponseMessage(HttpStatusCode.PreconditionFailed) { Content = new StringContent("""{"message":"The page has changed"}""") },
        });
        var ctx = Ctx(stub, "wiki", "page", "edit", "/Home", "--project", "Platform", "--content", "x");

        var e = await Assert.ThrowsAsync<AdoException>(() => WikiCommands.RunAsync(ctx));

        Assert.Equal(AdoException.Conflict, e.ExitCode);
    }

    [Fact]
    public async Task EditWithUnchangedContentSavesNothing()
    {
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(Wikis) : Page(HomePage, "v1"));
        var ctx = Ctx(stub, "wiki", "page", "edit", "/Home", "--project", "Platform", "--content", "# Home\r\nold line");

        var (code, _, err) = await Capture(() => WikiCommands.RunAsync(ctx));

        Assert.Equal(0, code);
        Assert.Equal(2, stub.Requests.Count);
        Assert.Contains("No changes", err);
    }

    [Fact]
    public async Task DryRunReportsTheChangeAndSavesNothing()
    {
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(Wikis) : Page(HomePage, "v1"));
        var ctx = Ctx(stub, "wiki", "page", "edit", "/Home", "--project", "Platform", "--content", "# Home\nnew line\nmore\n", "--dry-run");

        var (code, _, err) = await Capture(() => WikiCommands.RunAsync(ctx));

        Assert.Equal(0, code);
        Assert.Equal(2, stub.Requests.Count);
        Assert.Contains("Would update page /Home of wiki Platform.wiki: 2 lines added, 1 removed (2 → 3 lines)", err);
    }

    [Fact]
    public async Task CreatePutsWithoutIfMatchAndWithoutReadingFirst()
    {
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(Wikis) : Page("""{"path":"/New page"}""", "v1", HttpStatusCode.Created));
        var ctx = Ctx(stub, "wiki", "page", "create", "/New page", "--project", "Platform", "--content", "hello");

        var (code, _, err) = await Capture(() => WikiCommands.RunAsync(ctx));

        Assert.Equal(0, code);
        Assert.Equal(2, stub.Requests.Count);
        Assert.Equal(HttpMethod.Put, stub.Requests[1].Method);
        Assert.Contains("Created page /New page", err);
    }

    [Fact]
    public async Task ACodeWikiUsesItsFirstPublishedBranch()
    {
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(CodeWikiOnly) : Page(HomePage, "v1"));

        await Capture(() => WikiCommands.RunAsync(Ctx(stub, "wiki", "page", "show", "/Home", "--project", "Platform")));

        Assert.Equal($"https://tfs/Platform/_apis/wiki/wikis/{CodeWikiId}/pages?path=%2FHome&versionDescriptor.version=main&versionDescriptor.versionType=branch&includeContent=true&api-version=5.0",
            stub.Requests[1].Url);
    }

    [Fact]
    public async Task WikiOptionReadsThatWikiAndBranchOverridesTheVersion()
    {
        var stub = new StubHandler(n => n == 0
            ? StubHandler.Json($$"""{"id":"{{CodeWikiId}}","name":"Docs.wiki","type":"codeWiki","versions":[{"version":"main"}]}""")
            : Page(HomePage, "v1"));

        await Capture(() => WikiCommands.RunAsync(Ctx(stub, "wiki", "page", "show", "/Home", "--project", "Platform", "--wiki", "Docs.wiki", "--branch", "refs/heads/release")));

        Assert.Equal("https://tfs/Platform/_apis/wiki/wikis/Docs.wiki?api-version=5.0", stub.Requests[0].Url);
        Assert.Contains("versionDescriptor.version=release&", stub.Requests[1].Url);
    }

    [Fact]
    public async Task SeveralCodeWikisAndNoProjectWikiNeedWiki()
    {
        var two = $$"""{"value":[{"id":"{{CodeWikiId}}","name":"A","type":"codeWiki"},{"id":"{{ProjectWikiId}}","name":"B","type":"codeWiki"}]}""";
        var stub = new StubHandler(HttpStatusCode.OK, two);

        var e = await Assert.ThrowsAsync<AdoException>(() => WikiCommands.RunAsync(Ctx(stub, "wiki", "page", "show", "/Home", "--project", "P")));

        Assert.Equal(AdoException.InvalidUsage, e.ExitCode);
        Assert.Contains("--wiki", e.Message);
    }

    [Fact]
    public async Task PageListPrintsTheTreeDepthFirstInWikiOrder()
    {
        const string tree = """
            {"path":"/","subPages":[
              {"path":"/B","order":1,"subPages":[{"path":"/B/Child","order":0}]},
              {"path":"/A","order":0}]}
            """;
        var stub = new StubHandler(n => n == 0 ? StubHandler.Json(Wikis) : StubHandler.Json(tree));

        var (code, output, _) = await Capture(() => WikiCommands.RunAsync(Ctx(stub, "wiki", "page", "list", "--project", "Platform")));

        Assert.Equal(0, code);
        Assert.Equal(["/A", "/B", "/B/Child"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Contains("recursionLevel=full", stub.Requests[1].Url);
    }

    [Fact]
    public async Task ListShowsEveryWikiProjectWikiFirst()
    {
        var stub = new StubHandler(HttpStatusCode.OK, Wikis);

        var (code, output, _) = await Capture(() => WikiCommands.RunAsync(Ctx(stub, "wiki", "list", "--project", "Platform")));

        Assert.Equal(0, code);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Platform.wiki", lines[1]);
        Assert.StartsWith("Docs.wiki", lines[2]);
        Assert.Contains("main", lines[2]);
    }

    [Theory]
    [InlineData("Home", "/Home")]
    [InlineData("/Home/", "/Home")]
    [InlineData(" /Release notes/2026 ", "/Release notes/2026")]
    [InlineData("/", "/")]
    public void PagePathStartsWithASlash(string input, string expected) => Assert.Equal(expected, WikiCommands.PagePath(input));

    [Fact]
    public void ContentNeedsExactlyOneSource()
    {
        Assert.Throws<AdoException>(() => WikiCommands.Content(Args.Parse(["wiki"])));
        Assert.Throws<AdoException>(() => WikiCommands.Content(Args.Parse(["wiki", "--file", "a.md", "--content", "x"])));
        Assert.Equal("x", WikiCommands.Content(Args.Parse(["wiki", "--content", "x"])));
    }

    [Fact]
    public async Task CreateRejectsIfMatch()
    {
        var stub = new StubHandler(HttpStatusCode.OK, Wikis);

        var e = await Assert.ThrowsAsync<AdoException>(() => WikiCommands.RunAsync(
            Ctx(stub, "wiki", "page", "create", "/X", "--project", "P", "--content", "x", "--if-match", "v1")));

        Assert.Equal(AdoException.InvalidUsage, e.ExitCode);
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public void HelpHasAWikiPage()
    {
        Assert.Contains("ado wiki page edit", Help.For("wiki"));
        Assert.Contains("wiki", Help.Overview);
    }

    sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(respond(request));
    }
}
