#!/bin/bash
# One-time setup for a 64-bit Raspberry Pi that builds DIYLibrary on boot.
# Usage: sudo ./deploy/pi/install.sh [desktop-user]
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
# shellcheck source-path=SCRIPTDIR
# shellcheck source=lib.sh
source "${SCRIPT_DIR}/lib.sh"
# shellcheck source-path=SCRIPTDIR
# shellcheck source=blanking.sh
source "${SCRIPT_DIR}/blanking.sh"

if [[ "${EUID}" -ne 0 ]]; then
  echo "Run this script as root: sudo ./deploy/pi/install.sh" >&2
  exit 1
fi

if [[ "$(uname -m)" != "aarch64" ]]; then
  echo "This installer is for a 64-bit Raspberry Pi (aarch64). This machine is $(uname -m)." >&2
  exit 1
fi

requested_user="${1:-}"
kiosk_user=""
kiosk_group=""
kiosk_uid=""
kiosk_home=""
user_re='^[a-zA-Z_][a-zA-Z0-9_-]*$'
home_re='^/[A-Za-z0-9._/-]+$'

detect_user() {
  local user="${1:-}"
  local passwd_line
  if [[ -z "${user}" ]]; then
    user="${SUDO_USER:-}"
  fi
  if [[ -z "${user}" || "${user}" == "root" ]]; then
    user=""
    if passwd_line="$(getent passwd 1000)"; then
      user="${passwd_line%%:*}"
    fi
  fi
  printf '%s\n' "${user}"
}

apt_install() {
  DEBIAN_FRONTEND=noninteractive apt-get install -y "$@"
}

install_packages() {
  if ! command -v apt-get >/dev/null 2>&1; then
    log "apt-get is not available. Install git, curl, openssh-client, and the .NET 10 SDK yourself."
    return 0
  fi
  apt-get update
  apt_install git curl ca-certificates openssh-client rsync
  if ! apt_install chromium; then
    apt_install chromium-browser || log "Chromium was not installed. The kiosk cannot open until it is."
  fi
  apt_install unclutter-xfixes || apt_install unclutter || log "unclutter is unavailable. The pointer stays visible on X11."
  apt_install x11-xserver-utils || log "xset is unavailable. X11 screen blanking is only disabled in xorg.conf."
  apt_install wlopm || log "wlopm is unavailable. Wayland blanking still depends on the autostart edit."
  if ! ldconfig -p 2>/dev/null | grep -q 'libicuuc\.so'; then
    apt_install libicu76 || apt_install libicu74 || apt_install libicu72 || log "libicu was not installed. The app may fail to start without it."
  fi
}

install_dotnet() {
  if command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks 2>/dev/null | grep -E '^10\.' >/dev/null; then
    log "Using the .NET 10 SDK already on this machine."
    return 0
  fi
  if ! command -v curl >/dev/null 2>&1; then
    log "curl is required to install the .NET 10 SDK."
    exit 1
  fi
  log "Installing the .NET 10 SDK into /usr/share/dotnet."
  local installer
  installer="$(mktemp)"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "${installer}"
  bash "${installer}" --channel 10.0 --install-dir /usr/share/dotnet
  rm -f "${installer}"
  ln -sfn /usr/share/dotnet/dotnet /usr/local/bin/dotnet
}

install_cursor_theme() {
  local theme="/usr/share/icons/diylibrary-blank"
  local name
  local -a names
  mkdir -p "${theme}/cursors"
  install -m 0644 "${SCRIPT_DIR}/blank-cursor/index.theme" "${theme}/index.theme"
  install -m 0644 "${SCRIPT_DIR}/blank-cursor/cursors/left_ptr" "${theme}/cursors/left_ptr"
  names=(
    arrow default hand1 hand2 pointer text xterm ibeam crosshair watch wait
    progress help plus copy alias no-drop not-allowed grab grabbing
    col-resize row-resize n-resize s-resize e-resize w-resize
    ne-resize nw-resize se-resize sw-resize ew-resize ns-resize
    nesw-resize nwse-resize all-scroll move cell vertical-text
    context-menu zoom-in zoom-out
  )
  for name in "${names[@]}"; do
    ln -sfn left_ptr "${theme}/cursors/${name}"
  done
}

install_policies() {
  local dir
  for dir in /etc/chromium/policies/managed /etc/chromium-browser/policies/managed; do
    mkdir -p "${dir}"
    install -m 0644 "${SCRIPT_DIR}/chromium-policy.json" "${dir}/diylibrary-kiosk.json"
  done
}

write_env_file() {
  local user="$1"
  if [[ -f /etc/diylibrary/diylibrary.env ]]; then
    return 0
  fi
  awk -v user="${user}" '
    /^DIYLIBRARY_KIOSK_USER=/ { print "DIYLIBRARY_KIOSK_USER=" user; next }
    { print }
  ' "${SCRIPT_DIR}/diylibrary.env.example" > /etc/diylibrary/diylibrary.env
  chmod 0644 /etc/diylibrary/diylibrary.env
  log "Wrote /etc/diylibrary/diylibrary.env"
}

migrate_state() {
  mkdir -p "${DIYLIBRARY_STATE}"
  if [[ -d "${DIYLIBRARY_ROOT}/data" && ! -L "${DIYLIBRARY_ROOT}/data" && ! -e "${DIYLIBRARY_STATE}/data" ]]; then
    mv "${DIYLIBRARY_ROOT}/data" "${DIYLIBRARY_STATE}/data"
    log "Moved the existing database to ${DIYLIBRARY_STATE}/data"
  fi
  if [[ -f "${DIYLIBRARY_ROOT}/appsettings.Production.json" && ! -L "${DIYLIBRARY_ROOT}/appsettings.Production.json" && ! -e "${DIYLIBRARY_STATE}/appsettings.Production.json" ]]; then
    mv "${DIYLIBRARY_ROOT}/appsettings.Production.json" "${DIYLIBRARY_STATE}/appsettings.Production.json"
    log "Moved appsettings.Production.json to ${DIYLIBRARY_STATE}"
  fi
}

# A machine that was installed with deploy/setup.sh has the binary directly
# in /opt/diylibrary. Keep that publish as a fallback release before the
# git layout takes over the same directory.
import_legacy_publish() {
  local legacy="${DIYLIBRARY_ROOT}/DIYLibrary.Web"
  local staging dest entry base
  if [[ ! -x "${legacy}" || -L "${legacy}" || -L "${DIYLIBRARY_ROOT}/current" ]]; then
    return 0
  fi
  if ! command -v rsync >/dev/null 2>&1; then
    log "rsync is not installed, so the existing publish was left in ${DIYLIBRARY_ROOT}."
    return 0
  fi
  staging="$(mktemp -d)"
  if ! rsync -a \
    --exclude data \
    --exclude src \
    --exclude state \
    --exclude bin \
    --exclude releases \
    --exclude current \
    --exclude previous \
    --exclude appsettings.Production.json \
    "${DIYLIBRARY_ROOT}/" "${staging}/"; then
    rm -rf "${staging}"
    log "Could not copy the existing publish. It was left in place."
    return 0
  fi
  if [[ ! -x "${staging}/DIYLibrary.Web" ]]; then
    rm -rf "${staging}"
    return 0
  fi
  dest="${DIYLIBRARY_ROOT}/releases/imported"
  mkdir -p "${DIYLIBRARY_ROOT}/releases"
  rm -rf "${dest}"
  mv "${staging}" "${dest}"
  if ! link_state_into "${dest}"; then
    log "Could not attach the database to the imported publish."
    return 0
  fi
  if ! activate_release "imported"; then
    log "Could not activate the imported publish."
    return 0
  fi
  log "Kept the existing publish as releases/imported."
  for entry in "${DIYLIBRARY_ROOT}"/*; do
    [[ -e "${entry}" ]] || continue
    base="$(basename "${entry}")"
    case "${base}" in
      src|state|bin|releases|current|previous) continue ;;
      *) ;;
    esac
    rm -rf "${entry}"
  done
}

install_units() {
  local supp="" group
  install -m 0644 "${SCRIPT_DIR}/diylibrary-update.service" /etc/systemd/system/diylibrary-update.service
  install -m 0644 "${SCRIPT_DIR}/diylibrary.service" /etc/systemd/system/diylibrary.service
  if [[ -z "${kiosk_user}" ]]; then
    log "No desktop user was found. The app service is installed, and the Chromium service is not."
    return 0
  fi
  sed \
    -e "s/@KIOSK_USER@/${kiosk_user}/g" \
    -e "s/@KIOSK_GROUP@/${kiosk_group}/g" \
    -e "s/@KIOSK_UID@/${kiosk_uid}/g" \
    -e "s|@KIOSK_HOME@|${kiosk_home}|g" \
    "${SCRIPT_DIR}/diylibrary-kiosk.service.in" > /etc/systemd/system/diylibrary-kiosk.service
  chmod 0644 /etc/systemd/system/diylibrary-kiosk.service
  for group in render video input; do
    if getent group "${group}" >/dev/null 2>&1; then
      supp="${supp} ${group}"
    fi
  done
  supp="${supp# }"
  if [[ -n "${supp}" ]]; then
    sed -i "/^Group=/a SupplementaryGroups=${supp}" /etc/systemd/system/diylibrary-kiosk.service
  fi
  if [[ -f "/home/${kiosk_user}/.config/autostart/diylibrary-kiosk.desktop" || -f "${kiosk_home}/.config/autostart/diylibrary-kiosk.desktop" ]]; then
    rm -f "${kiosk_home}/.config/autostart/diylibrary-kiosk.desktop"
    log "Removed the desktop autostart entry so only diylibrary-kiosk.service launches Chromium."
  fi
}

main() {
  local detected key_comment polkit copied user_home
  mkdir -p /etc/diylibrary /var/log/diylibrary /var/cache/diylibrary/nuget /var/cache/diylibrary/dotnet /opt/diylibrary
  touch /var/log/diylibrary/update.log
  chmod 0644 /var/log/diylibrary/update.log
  chmod 0755 /etc/diylibrary

  if ! id diylibrary >/dev/null 2>&1; then
    useradd --system --home /opt/diylibrary --shell /usr/sbin/nologin diylibrary
  fi

  install_packages
  install_dotnet

  install -m 0644 "${SCRIPT_DIR}/ssh_config" /etc/diylibrary/ssh_config
  install -m 0644 "${SCRIPT_DIR}/github_known_hosts" /etc/diylibrary/known_hosts
  if [[ ! -f /etc/diylibrary/deploy_key ]]; then
    key_comment="diylibrary@$(hostname -s 2>/dev/null || hostname 2>/dev/null || echo pi)"
    copied=0
    if [[ -n "${SUDO_USER:-}" && "${SUDO_USER}" != "root" ]]; then
      user_home="$(getent passwd "${SUDO_USER}" | awk -F: '{print $6}')"
      if [[ -n "${user_home}" && -f "${user_home}/.ssh/diylibrary_deploy" ]]; then
        install -m 0600 "${user_home}/.ssh/diylibrary_deploy" /etc/diylibrary/deploy_key
        if [[ -f "${user_home}/.ssh/diylibrary_deploy.pub" ]]; then
          install -m 0644 "${user_home}/.ssh/diylibrary_deploy.pub" /etc/diylibrary/deploy_key.pub
        fi
        copied=1
        log "Installed the deploy key from ${user_home}/.ssh/diylibrary_deploy"
      fi
    fi
    if [[ "${copied}" -eq 0 ]]; then
      ssh-keygen -t ed25519 -f /etc/diylibrary/deploy_key -N "" -C "${key_comment}"
      log "Created /etc/diylibrary/deploy_key"
    fi
  fi
  chmod 0600 /etc/diylibrary/deploy_key
  if [[ ! -f /etc/diylibrary/deploy_key.pub ]]; then
    ssh-keygen -y -f /etc/diylibrary/deploy_key > /etc/diylibrary/deploy_key.pub
  fi
  chmod 0644 /etc/diylibrary/deploy_key.pub

  detected="$(detect_user "${requested_user}")"
  if [[ -n "${detected}" && ! "${detected}" =~ ${user_re} ]]; then
    log "Refusing desktop user name: ${detected}"
    exit 1
  fi
  write_env_file "${detected}"
  load_config
  if [[ -n "${requested_user}" ]]; then
    kiosk_user="${requested_user}"
  elif [[ -n "${DIYLIBRARY_KIOSK_USER}" ]]; then
    kiosk_user="${DIYLIBRARY_KIOSK_USER}"
  else
    kiosk_user="${detected}"
  fi
  if [[ -n "${kiosk_user}" && ! "${kiosk_user}" =~ ${user_re} ]]; then
    log "Refusing desktop user name: ${kiosk_user}"
    exit 1
  fi
  kiosk_group=""
  kiosk_uid=""
  kiosk_home=""
  if [[ -n "${kiosk_user}" ]]; then
    if ! id "${kiosk_user}" >/dev/null 2>&1; then
      log "Desktop user ${kiosk_user} does not exist."
      exit 1
    fi
    kiosk_uid="$(id -u "${kiosk_user}")"
    kiosk_group="$(id -gn "${kiosk_user}")"
    kiosk_home="$(getent passwd "${kiosk_user}" | awk -F: '{print $6}')"
    if [[ ! "${kiosk_home}" =~ ${home_re} ]]; then
      log "Refusing unusual home path: ${kiosk_home}"
      exit 1
    fi
  fi

  validate_config || exit 1
  migrate_state
  ensure_state || exit 1
  import_legacy_publish

  mkdir -p "${DIYLIBRARY_BIN}"
  install -m 0755 "${SCRIPT_DIR}/lib.sh" "${DIYLIBRARY_BIN}/lib.sh"
  install -m 0755 "${SCRIPT_DIR}/update.sh" "${DIYLIBRARY_BIN}/update.sh"
  install -m 0755 "${SCRIPT_DIR}/rollback.sh" "${DIYLIBRARY_BIN}/rollback.sh"
  install -m 0755 "${SCRIPT_DIR}/run-app.sh" "${DIYLIBRARY_BIN}/run-app.sh"
  install -m 0755 "${DEPLOY_DIR}/kiosk-browser.sh" "${DIYLIBRARY_BIN}/kiosk-browser.sh"
  ln -sfn "${DIYLIBRARY_BIN}/update.sh" /usr/local/sbin/diylibrary-update
  ln -sfn "${DIYLIBRARY_BIN}/rollback.sh" /usr/local/sbin/diylibrary-rollback

  polkit=/etc/polkit-1/rules.d
  if [[ -d "${polkit}" ]]; then
    install -m 0644 "${DEPLOY_DIR}/diylibrary-reboot.rules" "${polkit}/49-diylibrary-reboot.rules"
  else
    log "polkit rules directory ${polkit} was not found. The Reboot menu cannot restart the Pi until that rule is installed."
  fi

  install_policies
  install_cursor_theme
  install -m 0644 "${SCRIPT_DIR}/logrotate-diylibrary" /etc/logrotate.d/diylibrary
  if [[ -n "${kiosk_home}" && -d "${kiosk_home}" ]]; then
    disable_blanking_files "${kiosk_home}"
  else
    disable_blanking_files /root
  fi

  install_units
  systemctl daemon-reload
  systemctl enable diylibrary-update.service
  systemctl enable diylibrary.service
  if [[ -n "${kiosk_user}" ]]; then
    systemctl enable diylibrary-kiosk.service
  fi

  log "Running the first update."
  if "${DIYLIBRARY_BIN}/update.sh"; then
    log "Update finished."
  else
    log "The first update did not publish a build."
  fi

  if [[ -n "${kiosk_user}" ]]; then
    systemctl restart diylibrary-kiosk.service || log "Chromium did not start. It will try again at the next graphical login."
  fi

  echo
  echo "Deploy key (read-only). On GitHub: KabLabMakerSpace/DIYLibrary → Settings → Deploy keys."
  echo "Leave Allow write access unchecked. The private key stays on this Pi."
  echo
  cat /etc/diylibrary/deploy_key.pub
  echo
  if [[ -d "${DIYLIBRARY_SRC}/.git" ]]; then
    echo "Git checkout: ${DIYLIBRARY_SRC}"
  else
    echo "Git is not checked out yet. Add the deploy key on GitHub, then run: sudo diylibrary-update"
  fi
  if [[ -L "${DIYLIBRARY_ROOT}/current" ]]; then
    echo "Active build: $(readlink "${DIYLIBRARY_ROOT}/current")"
  else
    echo "No build yet."
  fi
  echo "Branch: ${DIYLIBRARY_BRANCH} (set DIYLIBRARY_BRANCH in /etc/diylibrary/diylibrary.env)"
  echo "Database: ${DIYLIBRARY_STATE}/data/library.db"
  echo "Settings: ${DIYLIBRARY_STATE}/appsettings.Production.json"
  echo "Logs: journalctl -u diylibrary-update -u diylibrary -u diylibrary-kiosk -b"
  echo "      tail -f /var/log/diylibrary/update.log"
  echo "Leave kiosk mode with: sudo systemctl stop diylibrary-kiosk"
}

main "$@"
