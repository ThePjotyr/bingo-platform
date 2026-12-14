#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/../.." && pwd)"

SSH_HOST="${BINGO_SSH_HOST:-wings}"
REMOTE_DIR="${BINGO_REMOTE_DIR:-bingo-build}"
IMAGE_NAME="${BINGO_PELICAN_IMAGE:-ghcr.io/thepjotyr/bingo-pelican}"
TAG="${BINGO_PELICAN_TAG:-latest}"
DO_PUSH=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --host)       SSH_HOST="${2:?Missing value for --host}"; shift 2 ;;
    --remote-dir) REMOTE_DIR="${2:?Missing value for --remote-dir}"; shift 2 ;;
    --image)      IMAGE_NAME="${2:?Missing value for --image}"; shift 2 ;;
    --tag)        TAG="${2:?Missing value for --tag}"; shift 2 ;;
    --push)       DO_PUSH=1; shift ;;
    *)            echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

GIT_SHA="$(git -C "${REPO_ROOT}" rev-parse --short HEAD 2>/dev/null || echo dev)"
BUILD_ID="$(date -u +%Y%m%dT%H%M%SZ)-${GIT_SHA}"

echo "=== Syncing source to ${SSH_HOST}:${REMOTE_DIR} ==="
tar -czf - \
  --exclude='.git' \
  --exclude='node_modules' \
  --exclude='frontend/dist' \
  --exclude='bin' \
  --exclude='obj' \
  --exclude='server/tests' \
  --exclude='data' \
  --exclude='backups' \
  -C "${REPO_ROOT}" . | ssh "${SSH_HOST}" "rm -rf '${REMOTE_DIR}.next' && mkdir -p '${REMOTE_DIR}.next' && tar -xzf - -C '${REMOTE_DIR}.next' && rm -rf '${REMOTE_DIR}' && mv '${REMOTE_DIR}.next' '${REMOTE_DIR}'"

echo "=== Building ${IMAGE_NAME}:${TAG} on ${SSH_HOST} (build_id=${BUILD_ID}) ==="
ssh "${SSH_HOST}" "cd '${REMOTE_DIR}' && sudo DOCKER_BUILDKIT=1 docker build -f deploy/pelican/Dockerfile --build-arg BINGO_IMAGE_BUILD_ID=${BUILD_ID} -t ${IMAGE_NAME}:${TAG} -t ${IMAGE_NAME}:${GIT_SHA} ."

if [[ "${DO_PUSH}" -eq 1 ]]; then
  ssh "${SSH_HOST}" "sudo docker push ${IMAGE_NAME}:${TAG} && sudo docker push ${IMAGE_NAME}:${GIT_SHA}"
fi
