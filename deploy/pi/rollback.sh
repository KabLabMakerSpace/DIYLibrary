#!/bin/bash
# Point the kiosk back at the previous publish and do not redeploy the
# commit we just left until the configured branch moves past it.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source-path=SCRIPTDIR
# shellcheck source=lib.sh
source "${SCRIPT_DIR}/lib.sh"

main() {
  local cur prev bad_sha
  load_config
  validate_config || exit 1
  if [[ ! -L "${DIYLIBRARY_ROOT}/previous" || ! -x "${DIYLIBRARY_ROOT}/previous/DIYLibrary.Web" ]]; then
    log "No previous build to restore."
    exit 1
  fi
  if [[ ! -L "${DIYLIBRARY_ROOT}/current" || ! -x "${DIYLIBRARY_ROOT}/current/DIYLibrary.Web" ]]; then
    log "No current build to roll back from."
    exit 1
  fi
  cur="$(readlink "${DIYLIBRARY_ROOT}/current")"
  prev="$(readlink "${DIYLIBRARY_ROOT}/previous")"
  if [[ "${cur}" == "${prev}" ]]; then
    log "Current and previous are the same build."
    exit 1
  fi
  bad_sha="$(basename "${cur}")"
  ln -sfn "${prev}" "${DIYLIBRARY_ROOT}/current.next"
  ln -sfn "${cur}" "${DIYLIBRARY_ROOT}/previous.next"
  mv -Tf "${DIYLIBRARY_ROOT}/current.next" "${DIYLIBRARY_ROOT}/current"
  mv -Tf "${DIYLIBRARY_ROOT}/previous.next" "${DIYLIBRARY_ROOT}/previous"
  mkdir -p "${DIYLIBRARY_STATE}"
  printf '%s\n' "${bad_sha}" > "${DIYLIBRARY_STATE}/skip-sha"
  log "Rolled back to ${prev}. ${bad_sha} stays skipped until ${DIYLIBRARY_BRANCH} moves."
  ensure_app_running 1
}

main "$@"
