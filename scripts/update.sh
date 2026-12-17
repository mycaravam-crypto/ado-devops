#!/usr/bin/env bash
# Install the exact stable release at main HEAD; no credentials or config changes.
set -euo pipefail

fail() { printf 'Update failed: %s\n' "$*" >&2; exit 1; }
allow_downgrade=false
case "${1:-}" in
  "") ;;
  --allow-downgrade) allow_downgrade=true ;;
  *) fail "usage: bash scripts/update.sh [--allow-downgrade]" ;;
esac
[[ $# -le 1 ]] || fail "too many arguments"
cd "$(dirname "$0")/.."
command -v git >/dev/null || fail "git not found"
command -v dotnet >/dev/null || fail ".NET 10 SDK required"
[[ "$(git branch --show-current)" == main ]] || fail "switch to main first"
[[ -z "$(git status --porcelain --untracked-files=no)" ]] || fail "tracked working tree is not clean"
git pull --ff-only origin main
git fetch --tags
[[ "$(git rev-parse HEAD)" == "$(git rev-parse origin/main)" ]] || fail "main differs from origin/main"
tag=$(git describe --tags --exact-match --match 'v[0-9]*.[0-9]*.[0-9]*' HEAD) || fail "HEAD has no release tag; install after release is published"
[[ "$tag" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail "expected stable vX.Y.Z release tag"
version="${tag#v}"
printf 'Installing AdoCli %s\n' "$version"
dotnet build -c Release
dotnet test -c Release

# Keep NuGet sources isolated from stale packages and public feeds.
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
# Pass Windows-native paths to dotnet when invoked from Git Bash.
native_tmp="$tmp"
if command -v cygpath >/dev/null 2>&1; then native_tmp=$(cygpath -am "$tmp"); fi
dotnet pack src/AdoCli -c Release -p:Version="$version" -o "$native_tmp"
[[ -f "$tmp/AdoCli.$version.nupkg" ]] || fail "expected versioned package not produced"
cat > "$tmp/NuGet.Config" <<'XML'
<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear/><add key="release" value="." /></packageSources></configuration>
XML
config="$native_tmp/NuGet.Config"
installed=$(dotnet tool list --global | awk 'tolower($1)=="adocli" {print $2}')
if [[ -z "$installed" ]]; then
  dotnet tool install --global AdoCli --configfile "$config" --version "$version"
else
  args=(--global AdoCli --configfile "$config" --version "$version")
  if "$allow_downgrade"; then args+=(--allow-downgrade); fi
  dotnet tool update "${args[@]}"
fi
hash -r
tool="$HOME/.dotnet/tools/ado"
[[ -x "$tool" ]] || tool="$tool.exe"
[[ -x "$tool" ]] || fail "global ado executable missing"
actual=$("$tool" --version)
[[ "$actual" == "ado $version" ]] || fail "global executable reports $actual, expected ado $version"
if command -v ado >/dev/null 2>&1; then
  actual=$(ado --version)
  [[ "$actual" == "ado $version" ]] || fail "PATH resolves to $actual; inspect type -a ado and prioritize global tool directory"
else
  fail "global tool installed; add HOME/.dotnet/tools to PATH"
fi
printf 'Verified %s\n' "$actual"
printf 'In your interactive shell, run: hash -r; ado --version\n'
