#!/usr/bin/env bash
# Build a Zharfa release bundle for an install that runs prebuilt images
# (the manager's laptop): no source, no build tools, no network needed there.
#
#   deploy/release/build-release.sh <version> [--allow-dirty] [--include-postgres] [--platform linux/amd64]
#
# Output: dist/release/zharfa-<version>.zip, holding one folder zharfa-<version>/ with
#   VERSION, manifest.json       version, git commit, build time, platform, image tags, images.tar.gz SHA-256
#   images.tar.gz                zharfa-api:<version> + zharfa-web:<version> (+ postgres:18-alpine with --include-postgres)
#   docker-compose.yml           deploy/docker-compose.yml with `build:` removed, tags pinned to <version>, pull_policy never
#   backup/backup-agent.sh       the backup service script the compose file mounts
#   zharfa.ps1                   the install helper (up/down/update/rollback...), deploy/release/zharfa.ps1
#   README.md                    deploy/release/README.md (install + update guide)
#   .env.example                 template for the install's config/.env
#
# The version is stamped into both images (label org.opencontainers.image.version) and into
# the API assembly, so GET /api/health reports it. Never ships deploy/.env, mabna-config
# contents or backups: the bundle is checked for them before it is zipped.
set -euo pipefail

usage() {
  echo "usage: $0 <version> [--allow-dirty] [--include-postgres] [--platform linux/amd64]" >&2
  exit 2
}

VERSION=""
ALLOW_DIRTY=0
INCLUDE_PG=0
PLATFORM="linux/amd64"
while [ $# -gt 0 ]; do
  case "$1" in
    --allow-dirty) ALLOW_DIRTY=1 ;;
    --include-postgres) INCLUDE_PG=1 ;;
    --platform) shift; PLATFORM="${1:-}" ;;
    -h|--help) usage ;;
    -*) usage ;;
    *) [ -z "$VERSION" ] || usage; VERSION="$1" ;;
  esac
  shift
done
[ -n "$VERSION" ] || usage
# x.y.z with an optional -prerelease; the updater compares versions with this shape.
if ! printf '%s' "$VERSION" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$'; then
  echo "version must look like 1.4.0 or 1.5.0-rc.1, got: $VERSION" >&2
  exit 2
fi

cd "$(dirname "$0")/../.."
ROOT="$(pwd)"

COMMIT="$(git rev-parse --short=12 HEAD)"
if [ -n "$(git status --porcelain)" ]; then
  if [ "$ALLOW_DIRTY" -ne 1 ]; then
    echo "working tree has uncommitted changes; commit them or pass --allow-dirty" >&2
    exit 1
  fi
  COMMIT="$COMMIT-dirty"
fi

NAME="zharfa-$VERSION"
OUT="$ROOT/dist/release"
STAGE="$OUT/$NAME"
ZIP="$OUT/$NAME.zip"
rm -rf "$STAGE" "$ZIP"
mkdir -p "$STAGE/backup"

API_IMAGE="zharfa-api:$VERSION"
WEB_IMAGE="zharfa-web:$VERSION"
PG_IMAGE="postgres:18-alpine"

echo "==> building $API_IMAGE and $WEB_IMAGE for $PLATFORM (commit $COMMIT)"
docker buildx build --platform "$PLATFORM" --load \
  --build-arg ZHARFA_VERSION="$VERSION" \
  -f backend/Dockerfile -t "$API_IMAGE" .
docker buildx build --platform "$PLATFORM" --load \
  --build-arg ZHARFA_VERSION="$VERSION" \
  -f deploy/web/Dockerfile -t "$WEB_IMAGE" .

IMAGES=("$API_IMAGE" "$WEB_IMAGE")
if [ "$INCLUDE_PG" -eq 1 ]; then
  echo "==> pulling $PG_IMAGE for $PLATFORM"
  docker pull --platform "$PLATFORM" "$PG_IMAGE"
  IMAGES+=("$PG_IMAGE")
fi

want_os="${PLATFORM%%/*}"
want_arch="${PLATFORM#*/}"
for image in "${IMAGES[@]}"; do
  got="$(docker image inspect --format '{{.Os}}/{{.Architecture}}' "$image")"
  if [ "$got" != "$want_os/$want_arch" ]; then
    echo "$image is $got, expected $PLATFORM" >&2
    exit 1
  fi
done
for image in "$API_IMAGE" "$WEB_IMAGE"; do
  label="$(docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.version"}}' "$image")"
  if [ "$label" != "$VERSION" ]; then
    echo "$image carries version label '$label', expected $VERSION" >&2
    exit 1
  fi
done

echo "==> saving images"
docker save --platform "$PLATFORM" "${IMAGES[@]}" | gzip -1 > "$STAGE/images.tar.gz"

echo "==> writing compose file"
# Drop each service's `build:` block (the bundle has no source), pin the image tags to
# this version and never pull: an offline laptop must fail fast on a missing image.
awk -v version="$VERSION" '
  /^    build:[[:space:]]*$/ { skipping = 1; next }
  skipping && /^      / { next }
  { skipping = 0 }
  /^    image: zharfa-(api|web):\$\{ZHARFA_VERSION:-dev\}[[:space:]]*$/ {
    sub(/\$\{ZHARFA_VERSION:-dev\}/, version)
    print
    print "    pull_policy: never"
    next
  }
  { print }
' deploy/docker-compose.yml > "$STAGE/docker-compose.yml"
{
  printf '# Zharfa %s release bundle (commit %s): generated from deploy/docker-compose.yml by\n' "$VERSION" "$COMMIT"
  printf '# deploy/release/build-release.sh. Run it through zharfa.ps1, which supplies --env-file and the\n'
  printf '# absolute ZHARFA_BACKUP_DIR / ZHARFA_MABNA_CONFIG_DIR; do not edit it on the install.\n'
  cat "$STAGE/docker-compose.yml"
} > "$STAGE/docker-compose.yml.tmp" && mv "$STAGE/docker-compose.yml.tmp" "$STAGE/docker-compose.yml"

if grep -Eq '^[[:space:]]+build:' "$STAGE/docker-compose.yml"; then
  echo "generated compose still has a build: section" >&2
  exit 1
fi
for image in "$API_IMAGE" "$WEB_IMAGE"; do
  grep -q "image: $image\$" "$STAGE/docker-compose.yml" || { echo "generated compose lacks $image" >&2; exit 1; }
done
# Compose must accept it (placeholders only; the real values come from the install's config/.env).
POSTGRES_PASSWORD=check ZHARFA_DATA_MODE=production \
  docker compose -f "$STAGE/docker-compose.yml" config --quiet

cp deploy/backup/backup-agent.sh "$STAGE/backup/backup-agent.sh"
cp deploy/release/zharfa.ps1 "$STAGE/zharfa.ps1"
cp deploy/release/README.md "$STAGE/README.md"
cp deploy/.env.example "$STAGE/.env.example"
printf '%s\n' "$VERSION" > "$STAGE/VERSION"

if command -v sha256sum >/dev/null 2>&1; then
  SHA="$(sha256sum "$STAGE/images.tar.gz" | cut -d' ' -f1)"
else
  SHA="$(shasum -a 256 "$STAGE/images.tar.gz" | cut -d' ' -f1)"
fi
images_json="$(printf '"%s",' "${IMAGES[@]}")"
cat > "$STAGE/manifest.json" <<JSON
{
  "name": "zharfa",
  "version": "$VERSION",
  "commit": "$COMMIT",
  "builtAt": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "platform": "$PLATFORM",
  "images": [${images_json%,}],
  "imagesFile": "images.tar.gz",
  "imagesSha256": "$SHA"
}
JSON

# The bundle carries no install data or secrets.
bad="$(cd "$STAGE" && find . \( -name '.env' -o -name '*.dump' -o -path './mabna-config*' -o -name '*.pem' -o -name '*.key' \) -print)"
if [ -n "$bad" ]; then
  echo "bundle contains files that must never ship:" >&2
  echo "$bad" >&2
  exit 1
fi

echo "==> zipping"
(cd "$OUT" && zip -q -r "$NAME.zip" "$NAME")
rm -rf "$STAGE"

echo ""
echo "Release bundle: $ZIP"
echo "  version  $VERSION  (commit $COMMIT, $PLATFORM)"
echo "  size     $(du -h "$ZIP" | cut -f1)"
echo "Copy it into the install's bundles folder and run the 'Zharfa update' shortcut,"
echo "or: powershell -ExecutionPolicy Bypass -File C:\\Zharfa\\zharfa.ps1 update -Bundle <zip>"
