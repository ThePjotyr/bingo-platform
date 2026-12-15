#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/../.." && pwd)"

IMAGE_NAME="${BINGO_PELICAN_IMAGE:-ghcr.io/thepjotyr/bingo-pelican}"
TAG="${BINGO_PELICAN_TAG:-latest}"
PLATFORMS="linux/arm64"
DO_PUSH=0
DO_LOAD=0
BUNDLE_OUT=""

usage() {
  cat <<'EOF'
Usage: bash deploy/pelican/build-and-push.sh [options]

Options:
  --image <repo/name>   Image name (default: ghcr.io/thepjotyr/bingo-pelican)
  --tag <tag>           Primary tag (default: latest)
  --platforms <list>    Comma-separated platforms (default: linux/arm64)
  --push                Push image to registry via buildx
  --load                Load single-arch image into local Docker daemon
  --bundle <dir>        Export self-update tarball + .sha256 into <dir>
  -h, --help            Show this help message
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --image)     IMAGE_NAME="${2:?Missing value for --image}"; shift 2 ;;
    --tag)       TAG="${2:?Missing value for --tag}"; shift 2 ;;
    --platforms) PLATFORMS="${2:?Missing value for --platforms}"; shift 2 ;;
    --push)      DO_PUSH=1; shift ;;
    --load)      DO_LOAD=1; shift ;;
    --bundle)    BUNDLE_OUT="${2:?Missing value for --bundle}"; shift 2 ;;
    -h|--help)   usage; exit 0 ;;
    *)           echo "Unknown option: $1" >&2; usage >&2; exit 2 ;;
  esac
done

GIT_SHA="$(git -C "${REPO_ROOT}" rev-parse --short HEAD 2>/dev/null || echo dev)"
BUILD_ID="${BINGO_IMAGE_BUILD_ID:-$(date -u +%Y%m%dT%H%M%SZ)-${GIT_SHA}}"

if [[ -n "${BUNDLE_OUT}" && "${PLATFORMS}" == *","* ]]; then
  echo "ERROR: --bundle requires a single --platforms target (e.g. linux/arm64)." >&2
  exit 2
fi

BUILDX_ARGS=(
  docker buildx build
  --platform "${PLATFORMS}"
  -f "${SCRIPT_DIR}/Dockerfile"
  --build-arg "BINGO_IMAGE_BUILD_ID=${BUILD_ID}"
  -t "${IMAGE_NAME}:${TAG}"
  -t "${IMAGE_NAME}:${GIT_SHA}"
)

if [[ -n "${BINGO_BUILDX_CACHE_FROM:-}" ]]; then
  IFS=';' read -ra _cache_from <<< "${BINGO_BUILDX_CACHE_FROM}"
  for _entry in "${_cache_from[@]}"; do
    [[ -n "${_entry}" ]] && BUILDX_ARGS+=(--cache-from "${_entry}")
  done
fi
if [[ -n "${BINGO_BUILDX_CACHE_TO:-}" ]]; then
  BUILDX_ARGS+=(--cache-to "${BINGO_BUILDX_CACHE_TO}")
fi

if [[ "${DO_PUSH}" -eq 1 && -z "${BUNDLE_OUT}" ]]; then
  BUILDX_ARGS+=(--push)
elif [[ "${DO_LOAD}" -eq 1 || -n "${BUNDLE_OUT}" ]]; then
  BUILDX_ARGS+=(--load)
fi

echo "Building ${IMAGE_NAME}:${TAG} (build_id=${BUILD_ID}, platforms=${PLATFORMS})..."
"${BUILDX_ARGS[@]}" "${REPO_ROOT}"

if [[ -n "${BUNDLE_OUT}" ]]; then
  ARCH="${PLATFORMS#linux/}"
  mkdir -p "${BUNDLE_OUT}"
  TAR_NAME="bingo-pelican-linux-${ARCH}.tar.gz"
  TAR_PATH="${BUNDLE_OUT%/}/${TAR_NAME}"

  echo "Exporting self-update bundle ${TAR_PATH}..."
  CID="$(docker create --platform "${PLATFORMS}" "${IMAGE_NAME}:${TAG}")"
  TMP_EXPORT="$(mktemp -d)"
  trap 'rm -rf "${TMP_EXPORT}"; docker rm -f "${CID}" >/dev/null 2>&1 || true' EXIT
  docker cp "${CID}:/opt/bingo/." "${TMP_EXPORT}/"
  tar -C "${TMP_EXPORT}" -czf "${TAR_PATH}" api IMAGE_BUILD_ID
  (cd "${BUNDLE_OUT}" && sha256sum "${TAR_NAME}" > "${TAR_NAME}.sha256")
  echo "Bundle ready: ${TAR_PATH}"
fi

if [[ "${DO_PUSH}" -eq 1 && -n "${BUNDLE_OUT}" ]]; then
  echo "Pushing ${IMAGE_NAME}:${TAG} and ${IMAGE_NAME}:${GIT_SHA}..."
  docker push "${IMAGE_NAME}:${TAG}"
  docker push "${IMAGE_NAME}:${GIT_SHA}"
fi
