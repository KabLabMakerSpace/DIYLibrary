#!/bin/bash
# Pull DIYLIBRARY_BRANCH and publish linux-arm64 when the commit changed.
# A failed pull or a failed publish leaves /opt/diylibrary/current on the
# last good release and exits 0 when that release exists.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source-path=SCRIPTDIR
# shellcheck source=lib.sh
source "${SCRIPT_DIR}/lib.sh"

main() {
  local sha skip current_target changed
  umask 022
  export GIT_TERMINAL_PROMPT=0
  load_config
  validate_config || exit 1
  mkdir -p "${DIYLIBRARY_ROOT}/releases" "${DIYLIBRARY_STATE}/data/backups" "${DIYLIBRARY_STATE}/data/covers"
  configure_dotnet
  log "Update started for ${DIYLIBRARY_BRANCH} (${DIYLIBRARY_REPO})."

  if ! git_sync; then
    log "Pull failed or the network is unreachable. Keeping the last good build."
    exit_with_current
  fi

  refresh_tools

  sha="$(git -c "safe.directory=${DIYLIBRARY_SRC}" -C "${DIYLIBRARY_SRC}" rev-parse HEAD)"
  skip="$(read_skip)"
  if [[ -n "${skip}" && "${skip}" == "${sha}" ]]; then
    log "Commit ${sha} was rolled back. Staying on the previous build until ${DIYLIBRARY_BRANCH} moves."
    ensure_app_running 0
    exit_with_current
  fi
  if [[ -n "${skip}" && "${skip}" != "${sha}" ]]; then
    rm -f "${DIYLIBRARY_STATE}/skip-sha"
  fi

  if ! ensure_state; then
    log "Production settings are missing. Keeping the last good build."
    exit_with_current
  fi

  current_target="$(readlink "${DIYLIBRARY_ROOT}/current" 2>/dev/null || true)"
  changed=0
  if [[ "${current_target}" == "releases/${sha}" && -x "${DIYLIBRARY_ROOT}/current/DIYLibrary.Web" ]]; then
    log "Commit ${sha} is already the running build. Not publishing."
    ensure_app_running 0
    exit 0
  fi

  if [[ -x "${DIYLIBRARY_ROOT}/releases/${sha}/DIYLibrary.Web" ]]; then
    log "Commit ${sha} is already published. Activating it."
    if ! link_state_into "${DIYLIBRARY_ROOT}/releases/${sha}"; then
      log "Could not link the database into the existing publish."
      exit_with_current
    fi
    if ! activate_release "${sha}"; then
      log "Could not switch to the existing publish."
      exit_with_current
    fi
    changed=1
  else
    log "Publishing ${sha} (Release, linux-arm64, DIYLibrary.Web only)."
    if ! publish_sha "${sha}"; then
      log "Build failed. Keeping the last good build."
      exit_with_current
    fi
    if ! activate_release "${sha}"; then
      log "Could not switch to the new build. Keeping the last good build."
      exit_with_current
    fi
    changed=1
    prune_releases
  fi

  log "Active build is ${sha}."
  ensure_app_running "${changed}"
}

main "$@"
