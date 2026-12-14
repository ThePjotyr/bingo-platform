#!/usr/bin/env bash
set -euo pipefail

CONTAINER_HOME="${HOME:-/home/container}"
DATA_DIR="${BINGO_DATA_DIR:-${CONTAINER_HOME}/data}"
BACKUPS_DIR="${DATA_DIR}/backups"
STATE_ENV="${CONTAINER_HOME}/.bingo.env"
APP_OVERRIDE_DIR="${CONTAINER_HOME}/app"
IMAGE_DIR="/opt/bingo"

SERVER_PORT="${SERVER_PORT:-8080}"
BINGO_SELF_UPDATE="${BINGO_SELF_UPDATE:-0}"
BINGO_GITHUB_REPO="${BINGO_GITHUB_REPO:-}"
BINGO_UPDATE_TOKEN="${BINGO_UPDATE_TOKEN:-}"
BINGO_UPDATE_URL="${BINGO_UPDATE_URL:-}"
BINGO_UPDATE_SHA256="${BINGO_UPDATE_SHA256:-}"

mkdir -p "${CONTAINER_HOME}" "${DATA_DIR}" "${BACKUPS_DIR}"

if [[ ! -f "${STATE_ENV}" ]]; then
  touch "${STATE_ENV}"
  chmod 600 "${STATE_ENV}"
fi

read_state_var() {
  local key="$1"
  if [[ -f "${STATE_ENV}" ]]; then
    grep -E "^${key}=" "${STATE_ENV}" | head -n 1 | cut -d'=' -f2- || true
  fi
}

IMAGE_BUILD_ID="dev"
if [[ -f "${IMAGE_DIR}/IMAGE_BUILD_ID" ]]; then
  IMAGE_BUILD_ID="$(tr -d '[:space:]' < "${IMAGE_DIR}/IMAGE_BUILD_ID")"
fi

LAST_IMAGE_BUILD_ID=""
if [[ -f "${CONTAINER_HOME}/.image_build_id" ]]; then
  LAST_IMAGE_BUILD_ID="$(tr -d '[:space:]' < "${CONTAINER_HOME}/.image_build_id")"
fi

if [[ "${IMAGE_BUILD_ID}" != "${LAST_IMAGE_BUILD_ID}" ]]; then
  echo "[bingo] Detected image version '${IMAGE_BUILD_ID}' (previous: '${LAST_IMAGE_BUILD_ID:-none}')."
  if [[ -d "${APP_OVERRIDE_DIR}" ]]; then
    rm -rf "${APP_OVERRIDE_DIR}"
  fi
  printf '%s\n' "${IMAGE_BUILD_ID}" > "${CONTAINER_HOME}/.image_build_id"
fi

download_file() {
  local url="$1"
  local dest="$2"
  local token="$3"
  if [[ -n "${token}" && "${url}" == https://api.github.com/* ]]; then
    curl -fsSL \
      -H "Authorization: Bearer ${token}" \
      -H "Accept: application/octet-stream" \
      -H "User-Agent: bingo-pelican-updater" \
      "${url}" -o "${dest}"
  else
    curl -fsSL -H "User-Agent: bingo-pelican-updater" "${url}" -o "${dest}"
  fi
}

run_self_update() {
  if [[ "${BINGO_SELF_UPDATE}" != "1" ]]; then
    return 0
  fi

  local token="${BINGO_UPDATE_TOKEN:-$(read_state_var BINGO_UPDATE_TOKEN)}"
  local arch
  case "$(uname -m)" in
    aarch64|arm64) arch="arm64" ;;
    x86_64|amd64)  arch="amd64" ;;
    *)             arch="$(uname -m)" ;;
  esac

  local resolved_url="${BINGO_UPDATE_URL}"
  local resolved_sha="${BINGO_UPDATE_SHA256}"
  local resolved_ver=""

  if [[ -z "${resolved_url}" && -n "${BINGO_GITHUB_REPO}" ]]; then
    echo "[bingo] Checking GitHub releases for ${BINGO_GITHUB_REPO} (${arch})..."
    local api_url="https://api.github.com/repos/${BINGO_GITHUB_REPO}/releases/latest"
    local json_file="/tmp/bingo-release.json"
    local rc=0
    if [[ -n "${token}" ]]; then
      curl -fsSL -H "Authorization: Bearer ${token}" -H "Accept: application/vnd.github+json" -H "User-Agent: bingo-pelican-updater" "${api_url}" -o "${json_file}" || rc=$?
    else
      curl -fsSL -H "Accept: application/vnd.github+json" -H "User-Agent: bingo-pelican-updater" "${api_url}" -o "${json_file}" || rc=$?
    fi
    if [[ "${rc}" -ne 0 ]]; then
      echo "[bingo] Warning: Self-update check failed; keeping existing installation." >&2
      rm -f "${json_file}"
      return 0
    fi

    local asset_name="bingo-pelican-linux-${arch}.tar.gz"
    local sha_name="${asset_name}.sha256"
    local tag_name
    tag_name="$(tr -d '\n' < "${json_file}" | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p')"

    local url_field="browser_download_url"
    if [[ -n "${token}" ]]; then
      url_field="url"
    fi

    resolved_url="$(grep -oE "\"${url_field}\"[[:space:]]*:[[:space:]]*\"[^\"]*${asset_name}[^\"]*\"" "${json_file}" | head -n 1 | cut -d'"' -f4 || true)"
    if [[ -z "${resolved_url}" && -n "${token}" ]]; then
      # GitHub API asset `url` does not contain the filename; match asset block with name
      resolved_url="$(tr '{}' '\n' < "${json_file}" | grep "\"name\"[[:space:]]*:[[:space:]]*\"${asset_name}\"" | sed -n 's/.*"url"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n 1 || true)"
    fi
    local sha_url
    sha_url="$(tr '{}' '\n' < "${json_file}" | grep "\"name\"[[:space:]]*:[[:space:]]*\"${sha_name}\"" | sed -n "s/.*\"${url_field}\"[[:space:]]*:[[:space:]]*\"\([^\"]*\)\".*/\1/p" | head -n 1 || true)"
    rm -f "${json_file}"

    if [[ -z "${resolved_url}" ]]; then
      echo "[bingo] Warning: Asset ${asset_name} not found in latest release ${tag_name}." >&2
      return 0
    fi
    resolved_ver="${tag_name}"

    if [[ -n "${sha_url}" && -z "${resolved_sha}" ]]; then
      local sha_file="/tmp/bingo-update.sha256"
      if download_file "${sha_url}" "${sha_file}" "${token}"; then
        resolved_sha="$(awk '{print $1}' "${sha_file}" | tr -d '[:space:]' || true)"
      fi
      rm -f "${sha_file}"
    fi
  fi

  if [[ -z "${resolved_url}" ]]; then
    return 0
  fi

  local installed_ver=""
  if [[ -f "${APP_OVERRIDE_DIR}/.version" ]]; then
    installed_ver="$(tr -d '[:space:]' < "${APP_OVERRIDE_DIR}/.version")"
  fi
  if [[ -n "${resolved_ver}" && "${resolved_ver}" == "${installed_ver}" && -f "${APP_OVERRIDE_DIR}/api/Bingo.Api.dll" ]]; then
    echo "[bingo] Self-update: already at '${resolved_ver}'."
    return 0
  fi

  if [[ ! "${resolved_sha}" =~ ^[0-9a-fA-F]{64}$ ]]; then
    echo "[bingo] ERROR: Missing valid SHA-256 checksum for update bundle; keeping current installation." >&2
    return 0
  fi

  echo "[bingo] Downloading update bundle (${resolved_ver:-latest})..."
  local tmp_dir="${CONTAINER_HOME}/.update-tmp"
  local archive="${tmp_dir}/bingo-update.tar.gz"
  local stage="${tmp_dir}/stage"
  rm -rf "${tmp_dir}"
  mkdir -p "${stage}"

  if ! download_file "${resolved_url}" "${archive}" "${token}"; then
    echo "[bingo] Warning: Download failed; keeping current installation." >&2
    rm -rf "${tmp_dir}"
    return 0
  fi

  if ! printf '%s  %s\n' "${resolved_sha}" "${archive}" | sha256sum -c - >/dev/null 2>&1; then
    echo "[bingo] ERROR: SHA-256 verification failed; aborting update." >&2
    rm -rf "${tmp_dir}"
    return 0
  fi

  if ! tar -xzf "${archive}" -C "${stage}" || [[ ! -f "${stage}/api/Bingo.Api.dll" ]]; then
    echo "[bingo] ERROR: Invalid update archive; aborting update." >&2
    rm -rf "${tmp_dir}"
    return 0
  fi

  printf '%s\n' "${resolved_ver:-custom}" > "${stage}/.version"
  rm -rf "${APP_OVERRIDE_DIR}.old"
  if [[ -d "${APP_OVERRIDE_DIR}" ]]; then
    mv "${APP_OVERRIDE_DIR}" "${APP_OVERRIDE_DIR}.old"
  fi
  mv "${stage}" "${APP_OVERRIDE_DIR}"
  rm -rf "${APP_OVERRIDE_DIR}.old" "${tmp_dir}"
  echo "[bingo] Self-update applied (${resolved_ver:-custom})."
}

run_self_update

APP_DIR="${IMAGE_DIR}"
if [[ -f "${APP_OVERRIDE_DIR}/api/Bingo.Api.dll" ]]; then
  APP_DIR="${APP_OVERRIDE_DIR}"
  echo "[bingo] Booting self-updated bundle from ${APP_DIR} ($(cat "${APP_DIR}/.version" 2>/dev/null || echo unknown))."
else
  echo "[bingo] Booting image bundle (${IMAGE_BUILD_ID})."
fi

# Back up existing database before starting/migrating.
if [[ -f "${DATA_DIR}/bingo.db" ]]; then
  dotnet "${APP_DIR}/api/Bingo.Api.dll" cli backup >/dev/null 2>&1 || true
fi

API_PID=""
SHUTTING_DOWN=0

start_api() {
  export ASPNETCORE_ENVIRONMENT="Production"
  export ASPNETCORE_URLS="http://0.0.0.0:${SERVER_PORT}"
  export BINGO_DATA_DIR="${DATA_DIR}"
  dotnet "${APP_DIR}/api/Bingo.Api.dll" --contentRoot "${APP_DIR}/api" &
  API_PID=$!

  for _ in $(seq 1 45); do
    if curl -fsS "http://127.0.0.1:${SERVER_PORT}/health/ready" >/dev/null 2>&1; then
      echo "Bingo is ready"
      return 0
    fi
    if ! kill -0 "${API_PID}" 2>/dev/null; then
      echo "[bingo] ERROR: Bingo.Api exited early." >&2
      wait "${API_PID}" || true
      return 1
    fi
    sleep 1
  done

  echo "[bingo] ERROR: Timed out waiting for /health/ready." >&2
  return 1
}

shutdown() {
  if [[ "${SHUTTING_DOWN}" == "1" ]]; then
    return 0
  fi
  SHUTTING_DOWN=1
  echo "[bingo] Shutting down..."
  if [[ -n "${API_PID}" ]] && kill -0 "${API_PID}" 2>/dev/null; then
    kill -TERM "${API_PID}" 2>/dev/null || true
    wait "${API_PID}" 2>/dev/null || true
  fi
}

on_signal() {
  shutdown
  exit 0
}
trap on_signal SIGTERM SIGINT

start_api

# Interactive console loop (handles EOF cleanly when stdin is detached).
while [[ "${SHUTTING_DOWN}" == "0" ]]; do
  if ! kill -0 "${API_PID}" 2>/dev/null; then
    echo "[bingo] Bingo.Api exited unexpectedly." >&2
    exit 1
  fi

  if read -r -t 2 line; then
    trimmed="$(echo "${line}" | sed 's/^[[:space:]]*//;s/[[:space:]]*$//')"
    [[ -z "${trimmed}" ]] && continue
    if [[ "${trimmed}" == "restart" ]]; then
      echo "[bingo] Restarting Bingo.Api..."
      kill -TERM "${API_PID}" 2>/dev/null || true
      wait "${API_PID}" 2>/dev/null || true
      start_api
    else
      # shellcheck disable=SC2086
      dotnet "${APP_DIR}/api/Bingo.Api.dll" cli ${trimmed} || true
    fi
  else
    rc=$?
    # read returns >128 on timeout, 1 on EOF
    if [[ "${rc}" -eq 1 ]]; then
      wait "${API_PID}" || true
      break
    fi
  fi
done
