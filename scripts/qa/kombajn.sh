#!/usr/bin/env bash
# Build the optional SDK profile in a disposable repository with no remotes.
set -euo pipefail
: "${KOMBAJN_SDK_VERSION:?Select an installed Kombajn SDK version}"
command -v kombajn >/dev/null
cd "$(git rev-parse --show-toplevel)"
umask 077
stage=$(mktemp -d "${TMPDIR:-/tmp}/memory-qa.XXXXXXXX")
cleanup() {
  if [[ -d "$stage" && "$stage" == */memory-qa.???????? ]]; then
    rm -rf -- "$stage"
  fi
}
trap cleanup EXIT
mkdir "$stage/app"
git archive HEAD | tar -xf - -C "$stage/app"
cd "$stage/app"
git init -q

# Only this temporary repository tracks private runner assets.
cat >> .gitignore <<'IGNORE'

!/nuget/
!/nuget/*
!/tests/kombajn-smoke/kombajn-fixture.mjs
IGNORE
kombajn sync --app . --version "$KOMBAJN_SDK_VERSION" \
  --project src/Memory.Api/Memory.Api.csproj=Kombajn.AspNetCore,Kombajn.AI \
  --fixture tests/kombajn-smoke/kombajn-fixture.mjs --no-agent-docs

# The isolated runner traverses the parents and reads only the test directory.
chmod 0711 "$stage" . tests
chmod 0755 tests/kombajn-smoke
chmod 0644 tests/kombajn-smoke/*.mjs
git add -A
git -c user.name='Local QA' -c user.email=qa@example.test commit -q -m 'Prepare isolated SDK checkout'
kombajn sync --app . --check
kombajn provenance record --manifest kombajn.toml --publish "$stage/publish" --require-dotnet-fingerprint
kombajn gate --manifest kombajn.toml --publish "$stage/publish"
