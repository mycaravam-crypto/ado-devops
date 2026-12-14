# Wiki

`ado wiki` reads and edits the pages of a project's wikis: the project wiki and code wikis (wikis published from a
folder of a Git repository). The token needs the **Wiki (read & write)** scope.

```bash
ado wiki list                                   # wikis of the project, with type, id and published branches
ado wiki page list                              # every page path, depth first in wiki order
ado wiki page list "/Release notes"             # that page and the pages below it
ado wiki page show /Home                        # the page's Markdown, as stored
ado wiki page create "/Release notes/v1.2" --file notes.md
ado wiki page edit /Home --file home.md --comment "Fix links"
echo "# Draft" | ado wiki page edit /Drafts/Idea --file -
```

## Which wiki

Without `--wiki <name|id>` the project wiki is used; a project without one but with exactly one code wiki uses that.
A code wiki is read and written on `--branch` (default: its first published branch), and every save is a commit to
that branch. `--branch` is refused for a project wiki.

## Editing safely

`page edit` replaces the whole content of an existing page. It never overwrites a change someone else saved:

* Without `--if-match`, it reads the page's current version just before saving and sends it with the update.
* For a round trip through a file, keep the version from `page show --json` (`eTag`) and pass it back. If the page
  changed in between, nothing is saved and `ado` exits with 6 (conflict):

```bash
ado wiki page show /Home --json > home.json
jq -r .content home.json > home.md && $EDITOR home.md
ado wiki page edit /Home --file home.md --if-match "$(jq -r .eTag home.json)"
```

Content that is unchanged (ignoring line endings and a final newline) is not saved. `--dry-run` reports what would
change (`2 lines added, 1 removed (12 → 13 lines)`) and saves nothing. `page create` fails if the page exists; parent
pages must exist first.

With `--json`, `page show` prints `wiki`, `version` (branch, code wikis only), `path`, `id`, `eTag`, `content`,
`gitItemPath` and `remoteUrl`; `page create` and `page edit` print the same without `content`, with the new `eTag`.
