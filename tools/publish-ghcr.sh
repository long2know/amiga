#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

# Respect an existing GHCR login or credential helper instead of replacing it
# with the GitHub CLI's potentially narrower OAuth grant.
if ! python3 - <<'PY'
import json, os
from pathlib import Path

path = Path(os.environ.get("DOCKER_CONFIG") or Path.home() / ".docker") / "config.json"
config = json.loads(path.read_text()) if path.exists() else {}
configured = (config.get("credsStore") or config.get("credHelpers", {}).get("ghcr.io")
              or "ghcr.io" in config.get("auths", {}))
raise SystemExit(0 if configured else 1)
PY
then
    if ! gh api --hostname github.com -i user | grep -i '^x-oauth-scopes:' | grep -w 'write:packages' >/dev/null; then
        if [[ ! -t 0 ]]; then
            echo 'No GHCR login. Run gh auth refresh -h github.com -s write:packages in this terminal or docker login ghcr.io.' >&2
            exit 1
        fi
        gh auth refresh -h github.com -s write:packages
    fi
    DOCKER_CONFIG=$(mktemp -d)
    export DOCKER_CONFIG
    trap 'rm -f "$DOCKER_CONFIG/config.json"; rmdir "$DOCKER_CONFIG"' EXIT
    gh auth token --hostname github.com | docker login ghcr.io -u long2know --password-stdin
fi
python3 tools/amiga_runtime.py
dotnet publish src/Colonization.Web -c Release -r linux-x64 --no-self-contained \
    -p:PublishProfile=Ghcr -t:PublishContainer
docker buildx imagetools inspect ghcr.io/long2know/amiga:latest
