# Versioning

Each piece has its own version and releases on its own:

| Piece | Marker |
|---|---|
| Celvi: compiler, language server, standard library, documentation | `[~]` |
| Launcher | `[~launcher]` |
| `celvi bind` | `[~bind]` |
| Rider plugin | `[~rider]` |
| VS Code extension | `[~vscode]` |

## Commit

If users would notice the change, end the commit message with the piece's marker and a note. It goes into the changelog.

## Release

1. On GitHub, run **Prepare release** and pick the piece, the branch and the kind of release:
   - **Patch:** fixes only.
   - **Minor:** anything else. Before 1.0, it may break old code.
2. It opens a pull request with the new version and the changelog. Edit the changelog there if you like.
3. Merge it. GitHub tests, builds and publishes. If that fails, push a fix and it tries again.

## Fix an older version

Each supported version has a branch, such as `release/0.2`. Fix it there and release a patch from that branch.

If the same fix also belongs on `main`, make it there first, then run **Backport** on GitHub to copy it to the branch.

## Stop supporting a version

Delete its branch. Its releases and documentation stay available. To support it again, make the branch again from its last release, such as `git switch -c release/0.2 v0.2.9`.
