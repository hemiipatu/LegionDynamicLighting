# Contributing

## Commit messages

This repo uses [Conventional Commits](https://www.conventionalcommits.org/):

```
<type>(<optional scope>): <short imperative summary>

<optional body: what changed and why>
```

Types:

| Type | Use for |
| --- | --- |
| `init` | the very first commit |
| `feat` | a new feature or user-visible capability |
| `fix` | a bug fix |
| `style` | look and layout (no behaviour change) |
| `perf` | speed or smoothness improvements |
| `refactor` | code changes that don't change behaviour |
| `docs` | README, guides, comments |
| `test` | adding or changing tests |
| `build` | build, packaging and tooling |
| `ci` | GitHub workflows and repository automation (`.github/workflows/`, `dependabot.yml`) |
| `chore` | everything else (version bumps, housekeeping) |

Scopes: `core` (src/core), `driver` (src/driver), `tests`, `docs`.
Keep the subject lowercase, under ~72 characters, without a trailing full stop.

## Pull requests

Open a pull request against `master` and fill in the template: summary, changed files, why, impact and testing.
Tick only the checks you actually ran.

By opening a pull request you agree that your work is licensed under the GPL v3 with the additional permission in [LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md), and confirm that you may license it that way. Code copied from another GPL project cannot be accepted unless its authors agree to that permission too.

## Before committing

Run the core unit tests (Linux or WSL):

```bash
make -C tests
```

The driver itself only builds with the Windows Driver Kit; CI builds it on every push and pull request.

## Releases

The driver and the app share one version, in the `VERSION` file.

1. Change `VERSION` in a pull request and merge it. To introduce the release in its notes, add `docs/releases/v<version>.md` too.
2. Run **Build and Create Release** from the Actions tab on `master` with the same version. It starts as a dry run, which only builds the files and notes to look at.
3. Run it again with **Dry run** unticked to publish. It makes the `v<version>` tag and the release, with checksums and notes from the commits since the last one.
