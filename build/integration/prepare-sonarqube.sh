#!/usr/bin/env bash
# Prepares a fresh SonarQube container for the integration test (integration.yml):
#   1. waits until the server is UP,
#   2. replaces the default admin password with a random one,
#   3. creates a user token,
#   4. analyses tests/integration-project with the scanner container and waits for the background task,
#   5. writes SONARMCP_IT_URL, SONARMCP_IT_TOKEN and SONARMCP_IT_PROJECT to $GITHUB_ENV.
# Password and token are masked in the log and never passed on a command line.
set -euo pipefail

URL="${SONAR_URL:-http://localhost:9000}"
PROJECT="sonarmcp-it"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
SCANNER_IMAGE="${SCANNER_IMAGE:-sonarsource/sonar-scanner-cli:11}"

json() { python3 -c "import json,sys; d=json.load(sys.stdin); print(eval(sys.argv[1], {'d': d}))" "$1"; }

# curl with credentials from stdin (-K -), so they do not show up in the process list.
api() {
  local user="$1"; shift
  printf 'user = "%s"\n' "$user" | curl -fsS -K - "$@"
}

echo "Waiting for SonarQube at $URL"
status=""
for _ in $(seq 1 120); do
  status="$(curl -fsS "$URL/api/system/status" 2>/dev/null | json 'd["status"]' 2>/dev/null || true)"
  [ "$status" = "UP" ] && break
  sleep 5
done
if [ "$status" != "UP" ]; then
  echo "SonarQube did not come up (status: ${status:-none})" >&2
  exit 1
fi
echo "SonarQube $(curl -fsS "$URL/api/server/version") is up"

PASSWORD="It-$(openssl rand -hex 16)!"
echo "::add-mask::$PASSWORD"
api "admin:admin" -X POST "$URL/api/users/change_password" \
  --data-urlencode "login=admin" --data-urlencode "previousPassword=admin" --data-urlencode "password=$PASSWORD"

TOKEN="$(api "admin:$PASSWORD" -X POST "$URL/api/user_tokens/generate" --data-urlencode "name=sonarmcp-it-$(date +%s)" | json 'd["token"]')"
echo "::add-mask::$TOKEN"

echo "Analysing tests/integration-project"
SONAR_TOKEN="$TOKEN" docker run --rm --network host \
  -e SONAR_HOST_URL="$URL" -e SONAR_TOKEN \
  -v "$ROOT/tests/integration-project:/usr/src" \
  "$SCANNER_IMAGE"

echo "Waiting for the background task"
for _ in $(seq 1 60); do
  ce="$(api "$TOKEN:" "$URL/api/ce/component?component=$PROJECT")"
  queued="$(printf '%s' "$ce" | json 'len(d.get("queue", []))')"
  current="$(printf '%s' "$ce" | json 'd.get("current", {}).get("status", "")')"
  if [ "$queued" = "0" ] && [ "$current" = "SUCCESS" ]; then
    break
  fi
  if [ "$current" = "FAILED" ] && [ "$queued" = "0" ]; then
    echo "Analysis failed on the server" >&2
    exit 1
  fi
  sleep 3
done

open="$(api "$TOKEN:" "$URL/api/issues/search?componentKeys=$PROJECT&resolved=false&ps=1" | json 'd["total"]')"
echo "Open findings in $PROJECT: $open"
if [ "$open" = "0" ]; then
  echo "The analysis produced no findings – the integration test would prove nothing" >&2
  exit 1
fi

if [ -n "${GITHUB_ENV:-}" ]; then
  {
    echo "SONARMCP_IT_URL=$URL"
    echo "SONARMCP_IT_TOKEN=$TOKEN"
    echo "SONARMCP_IT_PROJECT=$PROJECT"
  } >> "$GITHUB_ENV"
else
  echo "Set SONARMCP_IT_URL=$URL SONARMCP_IT_PROJECT=$PROJECT and SONARMCP_IT_TOKEN (not printed) to run the tests."
fi
