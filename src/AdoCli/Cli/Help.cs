namespace AdoCli.Cli;

/// <summary>Console help: an overview for 'ado --help', and one page per command group for 'ado &lt;command&gt; --help'.</summary>
public static class Help
{
    public const string Overview = """
        ado - a small CLI for Azure DevOps Server

        Usage:
          ado <command> <subcommand> [arguments] [flags]
          ado <command> --help      subcommands, flags and examples of one command

        Commands:
          auth      login, status, logout
          config    list, get, set, unset
          repo      list, show, clone, status
          pr        list, show, context, diff, checkout, create, approve, merge
          commit    context
          workitem  list, show, create, edit, template
          testplan  list, show, export, import, coverage, progress, report, trace-export
          metrics   PR throughput, coverage and annual work item dashboard by area or repository
          build     list, show, run
          wiki      list, page list, page show, page create, page edit

        Inside a cloned Azure DevOps repository, project and repository are detected
        from the origin remote. Otherwise pass --project <name> and --repo <name>,
        or set a default project with ADO_PROJECT.

        Settings are taken from flags, then environment variables (ADO_SERVER, ADO_PAT,
        ADO_PROJECT, ADO_API_VERSION, ADO_INSECURE, ADO_CA_CERT, ADO_PROXY), then
        ~/.ado/config.json. 'ado config list' shows which one applies.

        Global flags:
          --project <name>  Azure DevOps project to use
          --repo <name>     repository to use
          --json            machine-readable output on stdout; messages go to stderr
          --debug           log HTTP requests and show stack traces
          --insecure        skip TLS certificate checks (internal servers only);
                            --insecure=false overrides a saved setting
          --ca-cert <file>  also trust the CA certificate(s) in this PEM file;
                            --ca-cert none overrides a saved one
          --limit <n>       list commands fetch at most n items (default: all)
          --proxy <url>     use this HTTP(S) or SOCKS proxy; --proxy none connects
                            directly (default: HTTPS_PROXY or system settings)
          --help, -h        show help
          --version         show version

        Exit codes:
          0 success   1 general failure   2 invalid usage   3 not logged in
          4 permission denied   5 not found   6 conflict
        """;

    const string Auth = """
        ado auth - log in to Azure DevOps Server

        Usage:
          ado auth login <server-url>   log in with a personal access token (prompts for it,
                                        or reads it from stdin); checks it before saving
          ado auth status               show server, user, TLS mode and proxy in effect
          ado auth logout               remove stored credentials (~/.ado/config.json)

        The token needs the scopes Code read & write, Work items read & write,
        Build read & execute, for testplan Test management read and, for wiki, Wiki read & write. Instead of logging in, CI can set ADO_SERVER and ADO_PAT.

        Examples:
          ado auth login https://tfs.company.local/tfs/DefaultCollection
          echo "$PAT" | ado auth login https://tfs.company.local/tfs/DefaultCollection
        """;

    const string Config = """
        ado config - view and change settings

        Usage:
          ado config list               show every setting, its value and where it comes from
          ado config get <key>          print one setting (exit 1 if not set)
          ado config set <key> <value>  save a setting in ~/.ado/config.json
          ado config unset <key>        remove a setting from ~/.ado/config.json

        Keys (environment variable in brackets):
          server      server URL, e.g. https://tfs.company.local/tfs/DefaultCollection [ADO_SERVER]
          project     default project [ADO_PROJECT]
          apiVersion  REST API version, default 5.0 [ADO_API_VERSION]
          insecure    true to skip TLS certificate checks [ADO_INSECURE]
          caCert      PEM file with extra CA certificates to trust [ADO_CA_CERT]
          proxy       proxy URL, or none for a direct connection [ADO_PROXY]
        The token is set only by 'ado auth login' [ADO_PAT].

        Examples:
          ado config set caCert ~/company-ca.pem
          ado config set proxy http://proxy.company.local:8080
          ado config unset insecure
        """;

    const string Repo = """
        ado repo - repositories

        Usage:
          ado repo list                 list repositories (of the current project, if known)
          ado repo show [<repo>]        show repository details
          ado repo clone <repo> [dir]   clone a repository with git (uses the TLS and proxy settings)
          ado repo status               show the server, project and repository of the current clone

        Examples:
          ado repo list --project Platform
          ado repo clone backend
          ado repo status --json
        """;

    const string Pr = """
        ado pr - pull requests

        Usage:
          ado pr list                   list pull requests of the repository (or of the project
                                        outside a clone) with their target branch
              --status <s>              active (default), completed, abandoned or all
              --mine                    only pull requests you created
          ado pr show <id>              show a pull request with its reviewers' votes
          ado pr context <id>           pull request with commits, changed files and work items,
                                        as JSON
          ado pr diff <id>              show the changes with git; --json lists changed files
          ado pr checkout <id>          check out as local branch pr/<id> (fast-forwards if it exists)
          ado pr create                 create a pull request; prompts unless --title is given
              --title <t> --description <d>
              --source <branch>         default: the current branch
              --target <branch>         default: the repository's default branch
          ado pr approve <id>           approve a pull request
          ado pr merge <id>             complete a pull request after confirming
              --squash                  squash the commits
              --yes, -y                 do not ask

        diff and checkout run git and must run inside a clone of the PR's repository.

        Examples:
          ado pr list --mine --status all
          ado pr create --title "Fix login" --target develop
          ado pr merge 142 --squash --yes
        """;

    const string Commit = """
        ado commit - commits

        Usage:
          ado commit context <commit>   a commit and the work items explicitly linked to it,
                                        as JSON (schema ado.commit-context/v1); read-only

        <commit> is a full 40-character SHA. Inside a clone of the repository, a short SHA,
        HEAD or a branch also works (resolved with git rev-parse). The repository comes from
        the clone or --repo/--project; ado never searches other repositories.

        workItems.status is "verified" when the server reported the commit's links (items may
        be empty: no links) and "unavailable" when it did not; warnings say why.

        Examples:
          ado commit context HEAD
          ado commit context 4b825dc642cb6eb9a060e54bf8d69288fbee4904 --project Platform --repo backend
          ado commit context HEAD | jq '.workItems.items[].id'
        """;

    const string WorkItem = """
        ado workitem - work items

        Usage:
          ado workitem list             list work items assigned to you, open ones by default
          ado workitem export --area <path> [--output <file>]
                                        versioned area-scoped inventory (read-only); all users and states
              --description-field <ref> custom description field
              --criteria-field <ref>    custom acceptance criteria field
              --summary                 count and breakdown by type, state and priority
          ado workitem show <id>        show a work item with every field
          ado workitem context <id>     requirement context as JSON (schema ado.requirement-context/v1):
                                        title, description, acceptance criteria, parent/child/related
                                        links; read-only
              --revision <n>            the text as it was at revision n (links: unavailable)
              --description-field <ref> read the description from this field instead of
                                        System.Description, then Microsoft.VSTS.TCM.ReproSteps
              --criteria-field <ref>    read acceptance criteria from this field instead of
                                        Microsoft.VSTS.Common.AcceptanceCriteria
          ado workitem search <query>   work items whose title resembles the query, despite typos,
                                        partial words or word order; any state, everyone's
              --type, --state           narrow the search down, as for list
              --limit <n>               the n best (default 10)
              --json                    as JSON (schema ado.workitem-search/v1)
          ado workitem create           create a work item; prompts unless --type and --title are given
          ado workitem edit <id>...     change fields of one or more work items; - reads ids from stdin
          ado workitem template list    work item templates of the team (--type <type> narrows down)
          ado workitem template show <name|id>
                                        a template and the field values it sets
          ado workitem template create --name <n> --type <type> [fields]
                                        a template that sets the given fields (see Fields below)
          ado workitem template edit <name|id> [fields]
                                        change field values; others are kept
              --name <n>                rename
              --remove-field <ref>      stop setting this field; can be repeated
          ado workitem template delete <name|id> [--yes]

        Templates belong to a team:
          --team <name>                 the team; default: the project's default team
          --template-description <d>    (template create/edit) what the template is for

        list filters (all must match):
          --all                         everyone's items, not just yours
          --assigned-to <who>           assigned to who (@me for you)
          --type <type>                 e.g. Bug; repeat or comma-separate for several
          --state <state>               e.g. Active,Resolved; 'any' includes closed items
          --area <path>                 under this area path
          --iteration <path>            under this iteration path
          --tag <tag>                   with this tag; repeat for several (all must match)
          --title-contains <text>       text in the title (ignoring case)
          --contains <text>             text in the title or the description
          --wiql <condition>            your own WIQL condition
          --ids                         print only ids, one per line, for 'workitem edit -'

        Fields, for create and edit:
          --type <type>                 (create only) e.g. Bug, Task, "User Story"
          --template <name|id>          (create only) start from a template's type and values;
                                        the other options override them
          --title <t>  --description <d>  --state <s>  --assigned-to <who> ("" unassigns)
          --area <path>  --iteration <path>  --tags "a; b" (replaces existing tags)
          --comment <text>              add a comment to the discussion
          --field Name=value            any field by reference name; can be repeated

        edit only:
          --replace-title <old> --with <new>   replace text in each title; titles without it are skipped
          --yes, -y                     do not ask before changing several items
                                        (required when stdin is not a terminal)
          --dry-run                     print what would change, change nothing

        Examples:
          ado workitem list --type Bug --state Active,Resolved
          ado workitem list --limit 200 --summary
          ado workitem context 4711 --revision 3
          ado workitem search "login fehler" --type Bug
          ado workitem list --all --state any --contains timeout
          ado workitem create --type Task --title "Update docs" --field Microsoft.VSTS.Common.Priority=2
          ado workitem template create --name "Standard story" --type "User Story" \
            --title "As a <role>, I want <goal>" --field Microsoft.VSTS.Scheduling.StoryPoints=3
          ado workitem create --template "Standard story" --title "As a tester, I want reports"
          ado workitem edit 4711 --state Active --assigned-to jane@company.local --comment "Picked up"
          ado workitem list --all --type Bug --tag xyz --ids | ado workitem edit - --state Closed --yes
          ado workitem list --all --state any --title-contains abc --ids |
            ado workitem edit - --replace-title abc --with xyz --dry-run
        """;

    const string TestPlan = """
        ado testplan - export test plans to a JSON file, edit it, import the changes

        Usage:
          ado testplan list             list test plans of the project
          ado testplan show <id>        display plan metadata, suites and unique case count
              --with details           test cases, steps and expected results
              --with results           execution outcomes from test runs
              --with all               both details and execution outcomes
              --json                    structured output
          ado testplan export <id>      write the plan's suites and test cases, with their steps,
                                        as JSON to stdout
              --format json|html        JSON for edit/import (default), HTML for offline viewing
              --with-results           include point-based progress in HTML (HTML only)
              --exclude-parameters     omit parameter values/definitions in HTML only
              --area <path>            optional area filter for HTML progress
              --output <file>           write to this file instead
          ado testplan coverage <id>   requirement and execution coverage for one Area Path
              --area <path>            required; includes subareas
              --format text|json|html   default: text
              --output <file>          write report to file
          ado testplan progress <id>   point-based progress by suite and run history
              --area <path>            optional software area, including subareas
              --days 14|30             run history window (default: 14)
              --format text|json|html   default: text
              --output <file>          write output to file
          ado testplan trace-export [id]  all matching plans (v2); optional id for one plan (v1)
              --area <path>            required; includes subareas
              --output <file>          save JSON instead of stdout
          ado testplan import <file>    update the test cases edited in the file
              --dry-run                 show what would change, change nothing
              --yes, -y                 do not ask before updating several test cases
                                        (required when stdin is not a terminal)

        import changes only the title, the fields listed and the steps of test cases that
        differ from the exported revision; suites and other fields stay as they are. If a
        test case changed on the server since the export, nothing is imported (exit code 6).

        Examples:
          ado testplan list
          ado testplan show 12 --json
          ado testplan export 12 --output plan.json
          ado testplan export 12 --format html --output plan.html
          ado testplan coverage 12 --area "Product\\ALPHA" --format html --output coverage.html
          ado testplan import plan.json --dry-run
          ado testplan import plan.json --yes
        """;

    const string Metrics = """
        ado metrics - development KPIs for an Azure DevOps Area Path or repository

        Usage:
          ado metrics --area <path> [--months 12] [--developers] [--format html|json] [--output file]
          ado metrics --scope repository --repo <name> [--months 12] [--developers] [--format html|json] [--output file]

        PRs are attributed only through linked work items in the selected Area Path
        or its descendants. Unlinked PRs are excluded. Closed includes abandoned PRs.
        Use --scope repository to include all PRs in a named repository without Area Path filtering.
        Overall repository reports count PR-linked items and verified story-linked test cases, independently of --months.
        Both scopes normalize known localized work item names; optional --type-aliases "Name=Canonical Type,...".
        The annual HTML chart has year and type selectors; PR metrics and coverage are not filtered by them.
        Plan assignment uses the selected project.
        Progress messages are written to stderr (safe for JSON/HTML on stdout).
        Monthly counts and elapsed closure time use UTC dates.

        --developers generates a standalone contributor dashboard (HTML or JSON), skipping test coverage.
        Work item history is included; optional comma-separated filters:
          --workitem-types <types> --resolved-states <states> --closed-states <states>
        Defaults: all types, Resolved, Closed/Done. Repository scope uses linked work items.
        Counts are not individual productivity or quality scores; restrict access to the report.

        Examples:
          ado metrics --area "Product\\ALPHA" --months 12 --format html --output metrics.html
          ado metrics --area "Product\\ALPHA" --format json
        """;

    const string Build = """
        ado build - builds

        Usage:
          ado build list                list builds of the project, newest first
          ado build show <id>           show a build
          ado build run <definition-id> queue a build
              --branch <branch>         default: the definition's default branch

        Examples:
          ado build list --limit 10
          ado build run 12 --branch feature/login
        """;

    const string Wiki = """
        ado wiki - wikis and wiki pages

        Usage:
          ado wiki list                 wikis of the project: the project wiki and code wikis
          ado wiki page list [path]     paths of the page and every page below it (default: all)
          ado wiki page show <path>     the page's Markdown as stored; --json adds its version (eTag)
          ado wiki page create <path>   create a page (parent pages must exist)
          ado wiki page edit <path>     replace the content of an existing page
              --file <file>             the new Markdown; - reads stdin
              --content <text>          the new Markdown, given inline
              --if-match <eTag>         (edit) only save if the page is still at this version, e.g. the
                                        eTag 'page show --json' printed before you edited the file
              --comment <text>          the change message saved with the page
              --dry-run                 report what would change, save nothing

        Options for every subcommand:
          --wiki <name|id>              default: the project wiki, else the project's only wiki
          --branch <branch>             branch of a code wiki (default: its first published one)

        Page paths start at the wiki root, e.g. /Home or "/Release notes/2026". An edit
        never overwrites a change someone else saved in between: the server refuses it
        (exit 6, conflict); show the page again and redo the change. Unchanged content
        is not saved. A code wiki's page is a commit to its branch.

        Examples:
          ado wiki page list
          ado wiki page show /Home --json > home.json
          ado wiki page show /Home > home.md && $EDITOR home.md
          ado wiki page edit /Home --file home.md --if-match <eTag from home.json> --comment "Fix links"
          ado wiki page create "/Release notes/v1.2" --file notes.md
          ado wiki page edit /Runbook --wiki Docs.wiki --branch main --file runbook.md --dry-run
        """;

    /// <summary>The help page of a command group ("pr", "workitem", ...), or null for an unknown one.</summary>
    public static string? For(string? command) => command switch
    {
        "auth" => Auth,
        "config" => Config,
        "repo" => Repo,
        "pr" => Pr,
        "commit" => Commit,
        "workitem" => WorkItem,
        "testplan" => TestPlan,
        "metrics" => Metrics,
        "build" => Build,
        "wiki" => Wiki,
        _ => null,
    };
}
