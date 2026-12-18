#!/bin/bash
# Shared helpers for the Raspberry Pi deploy scripts.
# This file is sourced. It does not run an update by itself.

# Print a timestamped line to stdout, the update log, and the system log.
log() {
  local now msg file dir
  now="$(date -Is)"
  msg="${now} ${*}"
  printf '%s\n' "${msg}"

  file="/var/log/diylibrary/update.log"
  if [[ -n "${DIYLIBRARY_LOG:-}" ]]; then
    file="${DIYLIBRARY_LOG}"
  fi
  dir="$(dirname "${file}")"
  if [[ -d "${dir}" && -w "${dir}" ]] || [[ -w "${file}" ]]; then
    printf '%s\n' "${msg}" >> "${file}" || true
  fi
  if command -v logger >/dev/null 2>&1; then
    logger -t diylibrary -- "${*}" || true
  fi
}

# Defaults, then /etc/diylibrary/diylibrary.env. Unknown keys are ignored.
load_config() {
  DIYLIBRARY_CONFIG="${DIYLIBRARY_CONFIG:-/etc/diylibrary/diylibrary.env}"
  DIYLIBRARY_SSH_CONFIG="${DIYLIBRARY_SSH_CONFIG:-/etc/diylibrary/ssh_config}"
  DIYLIBRARY_DEPLOY_KEY="${DIYLIBRARY_DEPLOY_KEY:-/etc/diylibrary/deploy_key}"
  DIYLIBRARY_ROOT="${DIYLIBRARY_ROOT:-/opt/diylibrary}"
  DIYLIBRARY_BRANCH="${DIYLIBRARY_BRANCH:-develop}"
  DIYLIBRARY_REPO="${DIYLIBRARY_REPO:-git@github.com:KabLabMakerSpace/DIYLibrary.git}"
  DIYLIBRARY_URL="${DIYLIBRARY_URL:-http://127.0.0.1:5000}"
  DIYLIBRARY_KIOSK_USER="${DIYLIBRARY_KIOSK_USER:-}"

  if [[ -f "${DIYLIBRARY_CONFIG}" ]]; then
    local line key value
    while IFS= read -r line || [[ -n "${line}" ]]; do
      [[ "${line}" =~ ^[[:space:]]*# ]] && continue
      [[ "${line}" =~ ^[[:space:]]*$ ]] && continue
      if [[ ! "${line}" =~ ^([A-Za-z_][A-Za-z0-9_]*)=(.*)$ ]]; then
        log "Ignoring invalid line in ${DIYLIBRARY_CONFIG}: ${line}"
        continue
      fi
      key="${BASH_REMATCH[1]}"
      value="${BASH_REMATCH[2]}"
      value="${value#"${value%%[![:space:]]*}"}"
      value="${value%"${value##*[![:space:]]}"}"
      if [[ "${value}" == \"*\" && "${value}" == *\" ]]; then
        value="${value:1:${#value}-2}"
      elif [[ "${value}" == \'*\' && "${value}" == *\' ]]; then
        value="${value:1:${#value}-2}"
      fi
      case "${key}" in
        DIYLIBRARY_ROOT) DIYLIBRARY_ROOT="${value}" ;;
        DIYLIBRARY_BRANCH) DIYLIBRARY_BRANCH="${value}" ;;
        DIYLIBRARY_REPO) DIYLIBRARY_REPO="${value}" ;;
        DIYLIBRARY_URL) DIYLIBRARY_URL="${value}" ;;
        DIYLIBRARY_KIOSK_USER) DIYLIBRARY_KIOSK_USER="${value}" ;;
        *) ;;
      esac
    done < "${DIYLIBRARY_CONFIG}"
  fi

  DIYLIBRARY_ROOT="${DIYLIBRARY_ROOT%/}"
  DIYLIBRARY_SRC="${DIYLIBRARY_ROOT}/src"
  DIYLIBRARY_STATE="${DIYLIBRARY_ROOT}/state"
  DIYLIBRARY_BIN="${DIYLIBRARY_ROOT}/bin"
}

# Reject branch names, repo URLs, and bind addresses that the scripts would
# otherwise pass to git or to Kestrel.
validate_config() {
  local branch_re repo_ssh repo_url file_re url_re
  branch_re='^[A-Za-z0-9][A-Za-z0-9._/-]*$'
  repo_ssh='^git@github\.com:[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+(\.git)?$'
  repo_url='^ssh://git@github\.com/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+(\.git)?$'
  file_re='^file:///+'
  url_re='^http://(127\.0\.0\.1|localhost)(:[0-9]{1,5})?$'

  if [[ "${DIYLIBRARY_ROOT}" != /* || "${#DIYLIBRARY_ROOT}" -lt 8 || "${DIYLIBRARY_ROOT}" == *[[:space:]]* ]]; then
    log "DIYLIBRARY_ROOT must be an absolute path without spaces."
    return 1
  fi
  if [[ "${DIYLIBRARY_ROOT}" == "/" ]]; then
    log "Refusing DIYLIBRARY_ROOT=/."
    return 1
  fi
  if [[ ! "${DIYLIBRARY_BRANCH}" =~ ${branch_re} || "${DIYLIBRARY_BRANCH}" == *..* ]]; then
    log "DIYLIBRARY_BRANCH is not a safe git branch name: ${DIYLIBRARY_BRANCH}"
    return 1
  fi
  if [[ "${DIYLIBRARY_REPO}" =~ ${repo_ssh} || "${DIYLIBRARY_REPO}" =~ ${repo_url} ]]; then
    :
  elif [[ "${DIYLIBRARY_TEST_HOOKS:-}" == 1 && "${DIYLIBRARY_REPO}" =~ ${file_re} ]]; then
    :
  else
    log "DIYLIBRARY_REPO must be an SSH URL on github.com."
    return 1
  fi
  if [[ ! "${DIYLIBRARY_URL}" =~ ${url_re} ]]; then
    log "DIYLIBRARY_URL must stay on localhost. Refusing ${DIYLIBRARY_URL}."
    return 1
  fi
  return 0
}

have_current() {
  [[ -x "${DIYLIBRARY_ROOT}/current/DIYLibrary.Web" ]]
}

read_skip() {
  local file="${DIYLIBRARY_STATE}/skip-sha"
  [[ -f "${file}" ]] || return 0
  tr -d '[:space:]' < "${file}"
}

# Production settings and the SQLite directory live under state/, never in src/.
# Callers invoke this from `if`, where set -e does not apply, so failures return 1.
ensure_state() {
  local candidate found example_dir
  mkdir -p "${DIYLIBRARY_STATE}/data/backups" "${DIYLIBRARY_STATE}/data/covers" || return 1
  if [[ ! -f "${DIYLIBRARY_STATE}/appsettings.Production.json" ]]; then
    found=""
    example_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
    for candidate in \
      "${DIYLIBRARY_SRC}/deploy/appsettings.Production.example.json" \
      "${example_dir}/../appsettings.Production.example.json"
    do
      if [[ -f "${candidate}" ]]; then
        found="${candidate}"
        break
      fi
    done
    if [[ -z "${found}" ]]; then
      log "No appsettings.Production.json and no example to copy."
      return 1
    fi
    install -m 0640 "${found}" "${DIYLIBRARY_STATE}/appsettings.Production.json" || return 1
    log "Wrote ${DIYLIBRARY_STATE}/appsettings.Production.json"
  fi
  if [[ "$(id -u)" -eq 0 ]] && id diylibrary >/dev/null 2>&1; then
    chown -R diylibrary:diylibrary "${DIYLIBRARY_STATE}/data"
    chown root:diylibrary "${DIYLIBRARY_STATE}/appsettings.Production.json"
    chmod 0640 "${DIYLIBRARY_STATE}/appsettings.Production.json"
    chmod 0750 "${DIYLIBRARY_STATE}/data"
  fi
}

# Point this publish at the shared database and production settings.
link_state_into() {
  local dest="$1"
  if [[ -e "${dest}/data" && ! -L "${dest}/data" ]]; then
    rm -rf "${dest}/data" || return 1
  fi
  if [[ -e "${dest}/appsettings.Production.json" && ! -L "${dest}/appsettings.Production.json" ]]; then
    rm -f "${dest}/appsettings.Production.json" || return 1
  fi
  ln -sfn "${DIYLIBRARY_STATE}/data" "${dest}/data" || return 1
  ln -sfn "${DIYLIBRARY_STATE}/appsettings.Production.json" "${dest}/appsettings.Production.json" || return 1
}

# Switch current to releases/<sha>. The previous target is kept for rollback.
activate_release() {
  local sha="$1"
  local new="releases/${sha}"
  local old
  if [[ ! -x "${DIYLIBRARY_ROOT}/${new}/DIYLibrary.Web" ]]; then
    log "Refusing to activate ${new}: DIYLibrary.Web is missing."
    return 1
  fi
  if [[ -L "${DIYLIBRARY_ROOT}/current" ]]; then
    old="$(readlink "${DIYLIBRARY_ROOT}/current")"
    if [[ "${old}" != "${new}" ]]; then
      ln -sfn "${old}" "${DIYLIBRARY_ROOT}/previous.next" || return 1
      mv -Tf "${DIYLIBRARY_ROOT}/previous.next" "${DIYLIBRARY_ROOT}/previous" || return 1
    fi
  fi
  ln -sfn "${new}" "${DIYLIBRARY_ROOT}/current.next" || return 1
  mv -Tf "${DIYLIBRARY_ROOT}/current.next" "${DIYLIBRARY_ROOT}/current" || return 1
}

# Keep the active release and the one rollback would restore.
prune_releases() {
  local keep_current="" keep_previous="" dir base
  if [[ -L "${DIYLIBRARY_ROOT}/current" ]]; then
    keep_current="$(readlink "${DIYLIBRARY_ROOT}/current")"
  fi
  if [[ -L "${DIYLIBRARY_ROOT}/previous" ]]; then
    keep_previous="$(readlink "${DIYLIBRARY_ROOT}/previous")"
  fi
  for dir in "${DIYLIBRARY_ROOT}/releases"/*; do
    [[ -e "${dir}" ]] || continue
    base="releases/$(basename "${dir}")"
    if [[ "${base}" == "${keep_current}" || "${base}" == "${keep_previous}" ]]; then
      continue
    fi
    rm -rf "${dir}" || log "Could not remove old release ${dir}."
  done
}

# Publish the web project only. DIYLibrary.Tests is a separate project and
# currently fails to compile (CoverImageServiceTests). A kiosk publish must
# not build it.
publish_sha() {
  local sha="$1"
  local partial="${DIYLIBRARY_ROOT}/releases/${sha}.partial"
  local final="${DIYLIBRARY_ROOT}/releases/${sha}"
  rm -rf "${partial}" || return 1
  mkdir -p "${partial}" || return 1
  if ! dotnet publish "${DIYLIBRARY_SRC}/DIYLibrary.Web/DIYLibrary.Web.csproj" \
    --configuration Release \
    --runtime linux-arm64 \
    --self-contained true \
    --output "${partial}" \
    --nologo \
    /p:UseAppHost=true; then
    log "dotnet publish failed for ${sha}."
    rm -rf "${partial}"
    return 1
  fi
  if [[ ! -x "${partial}/DIYLibrary.Web" ]]; then
    log "Publish for ${sha} did not produce DIYLibrary.Web."
    rm -rf "${partial}"
    return 1
  fi
  chmod 0755 "${partial}/DIYLibrary.Web" || true
  if ! link_state_into "${partial}"; then
    rm -rf "${partial}"
    return 1
  fi
  rm -rf "${final}" || return 1
  mv "${partial}" "${final}" || return 1
}

configure_dotnet() {
  DOTNET_ROOT="${DOTNET_ROOT:-/usr/share/dotnet}"
  export DOTNET_ROOT
  export DOTNET_CLI_TELEMETRY_OPTOUT=1
  export DOTNET_NOLOGO=1
  export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
  export NUGET_PACKAGES="${NUGET_PACKAGES:-/var/cache/diylibrary/nuget}"
  export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-/var/cache/diylibrary/dotnet}"
  if [[ -x "${DOTNET_ROOT}/dotnet" ]]; then
    PATH="${DOTNET_ROOT}:${PATH}"
    export PATH
  fi
}

configure_git_ssh() {
  if [[ "${DIYLIBRARY_TEST_HOOKS:-}" == 1 && "${DIYLIBRARY_REPO}" == file://* ]]; then
    unset GIT_SSH_COMMAND || true
    return 0
  fi
  if [[ ! -r "${DIYLIBRARY_DEPLOY_KEY}" ]]; then
    log "Deploy key ${DIYLIBRARY_DEPLOY_KEY} is missing or unreadable. Not pulling."
    return 1
  fi
  if [[ ! -r "${DIYLIBRARY_SSH_CONFIG}" ]]; then
    log "SSH config ${DIYLIBRARY_SSH_CONFIG} is missing. Not pulling."
    return 1
  fi
  GIT_SSH_COMMAND="ssh -F ${DIYLIBRARY_SSH_CONFIG} -o BatchMode=yes -o ConnectTimeout=15 -o ConnectionAttempts=1"
  export GIT_SSH_COMMAND
}

# Fetch DIYLIBRARY_BRANCH. A missing network or a rejected key returns 1
# and leaves any existing checkout where it was.
git_sync() {
  local git_cmd
  git_cmd=(git -c "safe.directory=${DIYLIBRARY_SRC}")
  if ! configure_git_ssh; then
    return 1
  fi
  if [[ ! -d "${DIYLIBRARY_SRC}/.git" ]]; then
    log "Cloning ${DIYLIBRARY_REPO} (branch ${DIYLIBRARY_BRANCH})."
    rm -rf "${DIYLIBRARY_SRC}" || return 1
    if ! git clone --quiet --depth 1 --branch "${DIYLIBRARY_BRANCH}" "${DIYLIBRARY_REPO}" "${DIYLIBRARY_SRC}"; then
      log "git clone failed."
      return 1
    fi
    return 0
  fi
  log "Fetching origin ${DIYLIBRARY_BRANCH}."
  if ! "${git_cmd[@]}" -C "${DIYLIBRARY_SRC}" remote set-url origin "${DIYLIBRARY_REPO}"; then
    return 1
  fi
  if ! "${git_cmd[@]}" -C "${DIYLIBRARY_SRC}" fetch --quiet --depth 1 origin "${DIYLIBRARY_BRANCH}"; then
    log "git fetch failed."
    return 1
  fi
  if ! "${git_cmd[@]}" -C "${DIYLIBRARY_SRC}" checkout --quiet -B "${DIYLIBRARY_BRANCH}"; then
    log "git checkout failed."
    return 1
  fi
  if ! "${git_cmd[@]}" -C "${DIYLIBRARY_SRC}" reset --quiet --hard FETCH_HEAD; then
    log "git reset failed."
    return 1
  fi
}

# Copy newer scripts into /opt/diylibrary/bin after a successful fetch.
# bash -n refuses a script that would not parse, and the previous copy stays.
refresh_tools() {
  local src_bin="${DIYLIBRARY_SRC}/deploy/pi"
  local name reload=0
  mkdir -p "${DIYLIBRARY_BIN}"
  for name in update.sh rollback.sh lib.sh run-app.sh; do
    if [[ -f "${src_bin}/${name}" ]] && bash -n "${src_bin}/${name}"; then
      install -m 0755 "${src_bin}/${name}" "${DIYLIBRARY_BIN}/${name}" || log "Could not refresh ${name}."
    fi
  done
  if [[ -f "${DIYLIBRARY_SRC}/deploy/kiosk-browser.sh" ]] && bash -n "${DIYLIBRARY_SRC}/deploy/kiosk-browser.sh"; then
    install -m 0755 "${DIYLIBRARY_SRC}/deploy/kiosk-browser.sh" "${DIYLIBRARY_BIN}/kiosk-browser.sh" \
      || log "Could not refresh kiosk-browser.sh."
  fi
  if [[ "${DIYLIBRARY_SKIP_SERVICE_RESTART:-}" == 1 ]] || ! command -v systemctl >/dev/null 2>&1; then
    return 0
  fi
  for name in diylibrary.service diylibrary-update.service; do
    if [[ -f "${src_bin}/${name}" && -f "/etc/systemd/system/${name}" ]]; then
      if ! cmp -s "${src_bin}/${name}" "/etc/systemd/system/${name}"; then
        install -m 0644 "${src_bin}/${name}" "/etc/systemd/system/${name}" || continue
        reload=1
      fi
    fi
  done
  if [[ "${reload}" -eq 1 ]]; then
    systemctl daemon-reload || log "systemctl daemon-reload failed."
  fi
}

# Restart only when this process is not the boot-time update unit that the
# app service is waiting on. Starting the app from inside that unit deadlocks.
ensure_app_running() {
  local changed="$1"
  if [[ "${DIYLIBRARY_SKIP_SERVICE_RESTART:-}" == 1 ]]; then
    return 0
  fi
  if ! command -v systemctl >/dev/null 2>&1; then
    return 0
  fi
  if systemctl is-active --quiet diylibrary.service; then
    if [[ "${changed}" -eq 1 ]]; then
      log "Restarting diylibrary.service onto the new build."
      systemctl restart diylibrary.service || log "Could not restart diylibrary.service."
    fi
  elif [[ -z "${INVOCATION_ID:-}" ]]; then
    log "Starting diylibrary.service."
    systemctl start diylibrary.service || log "Could not start diylibrary.service."
  fi
}

exit_with_current() {
  local target=""
  if have_current; then
    target="$(readlink "${DIYLIBRARY_ROOT}/current" || true)"
    log "Using last good build (${target})."
    exit 0
  fi
  log "No published build is available."
  exit 1
}
