#!/usr/bin/env bash
set -Eeuo pipefail
umask 077

state=/root/.local/state/farm-deploy
projects=/root/projects
backend=$projects/FarmManagementV2
frontend=$projects/theFarm
api=$backend/out
web=/var/www/html
mkdir -p "$state"
exec 9>"$state/lock"
flock -n 9 || exit 0
export GIT_TERMINAL_PROMPT=0 NG_CLI_ANALYTICS=false

git -C "$backend" fetch origin main
git -C "$frontend" fetch origin main
api_rev=$(git -C "$backend" rev-parse origin/main)
web_rev=$(git -C "$frontend" rev-parse origin/main)

is_deployed() {
    test -f "$state/$1.revision" && test "$(cat "$state/$1.revision")" = "$2"
}

if is_deployed api "$api_rev" && is_deployed web "$web_rev"; then
    exit 0
fi

stage=$(mktemp -d "$state/stage.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT
chmod 755 "$stage"

if ! is_deployed api "$api_rev"; then
    mkdir "$stage/api-src" "$stage/api-output"
    git -C "$backend" archive "$api_rev" |
        tar -x -C "$stage/api-src" --exclude=bin --exclude=obj --exclude=out --exclude=publish --exclude=.vs
    dotnet publish "$stage/api-src/FarmManagement.API.csproj" -c Release -o "$stage/api-output"
    test -s "$stage/api-output/FarmManagement.API.dll"
fi

if ! is_deployed web "$web_rev"; then
    mkdir "$stage/web-src"
    git -C "$frontend" archive "$web_rev" | tar -x -C "$stage/web-src"
    cp -p "$frontend/src/environments/environment.ts" "$stage/web-src/src/environments/environment.ts"
    cp -p "$frontend/src/favicon.ico" "$stage/web-src/src/favicon.ico"
    (
        cd "$stage/web-src"
        npm ci --no-audit --no-fund
        npm run build_prod
    )
    test -s "$stage/web-src/dist/ourfarm/index.html"
fi

api_ready() {
    local status
    for _ in {1..45}; do
        status=$(curl -sS --max-time 2 -o /dev/null -w '%{http_code}' http://127.0.0.1:5112/ 2>/dev/null) || status=000
        case "$status" in
            2??|3??|4??) systemctl is-active --quiet farmapi && return 0 ;;
        esac
        sleep 2
    done
    return 1
}

if ! is_deployed api "$api_rev"; then
    stamp=$(date -u +%Y%m%dT%H%M%S)-$$
    previous=$state/api-$stamp
    mkdir "$stage/api-release"
    cp -a "$api/." "$stage/api-release/"
    for config in "$stage"/api-output/appsettings*.json; do
        test ! -f "$config" || rm -- "$config"
    done
    cp -a "$stage/api-output/." "$stage/api-release/"
    systemctl stop farmapi
    if ! mv -T "$api" "$previous"; then
        systemctl start farmapi
        exit 1
    fi
    if ! mv -T "$stage/api-release" "$api" || ! systemctl start farmapi || ! api_ready; then
        systemctl stop farmapi || true
        if test -e "$api"; then
            mv -T "$api" "$state/api-failed-$stamp"
        fi
        mv -T "$previous" "$api"
        systemctl start farmapi
        echo "API startup failed. Previous binaries restored; applied database migrations may remain." >&2
        exit 1
    fi
    printf '%s\n' "$api_rev" > "$state/api.revision"
    printf 'API deployed: %s\n' "$api_rev"
fi

if ! is_deployed web "$web_rev"; then
    dist=$stage/web-src/dist/ourfarm
    cp -p "$web/index.html" "$state/web-index-$(date -u +%Y%m%dT%H%M%S)-$$.html"
    mv "$dist/index.html" "$stage/index.html"
    chmod -R a+rX "$dist"
    cp -a "$dist/." "$web/"
    install -m 0644 "$stage/index.html" "$web/.farm-index-$$"
    mv -T "$web/.farm-index-$$" "$web/index.html"
    cmp "$stage/index.html" "$web/index.html"
    printf '%s\n' "$web_rev" > "$state/web.revision"
    printf 'Frontend deployed: %s\n' "$web_rev"
fi
