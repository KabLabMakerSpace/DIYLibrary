#!/usr/bin/env bash
# Install a self-contained DIYLibrary publish onto 64-bit Raspberry Pi OS.
# Usage: sudo ./deploy/setup.sh /path/to/publish [desktop-user]
# A Pi that should pull GitHub and build on boot uses deploy/pi/install.sh instead.
set -euo pipefail

if [[ "${EUID}" -ne 0 ]]; then
  echo "Run this script as root: sudo ./deploy/setup.sh /path/to/publish" >&2
  exit 1
fi

PUBLISH="${1:-}"
if [[ -z "${PUBLISH}" || ! -x "${PUBLISH}/DIYLibrary.Web" ]]; then
  echo "Pass the folder that contains the self-contained DIYLibrary.Web binary." >&2
  echo "Build it with: dotnet publish DIYLibrary.Web -c Release -r linux-arm64 --self-contained true -o publish" >&2
  exit 1
fi

DESKTOP_USER="${2:-${SUDO_USER:-}}"
INSTALL_DIR=/opt/diylibrary
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if ! id diylibrary >/dev/null 2>&1; then
  useradd --system --home "${INSTALL_DIR}" --shell /usr/sbin/nologin diylibrary
fi

if command -v apt-get >/dev/null 2>&1; then
  apt-get update
  apt-get install -y curl rsync
  apt-get install -y chromium || apt-get install -y chromium-browser || true
fi

if ! command -v rsync >/dev/null 2>&1; then
  echo "rsync is required so an existing data/ directory and appsettings.Production.json are not overwritten." >&2
  exit 1
fi

mkdir -p "${INSTALL_DIR}"
rsync -a --delete \
  --exclude data \
  --exclude appsettings.Production.json \
  "${PUBLISH}/" "${INSTALL_DIR}/"

mkdir -p "${INSTALL_DIR}/data/backups"
chown -R diylibrary:diylibrary "${INSTALL_DIR}/data"
chmod 755 "${INSTALL_DIR}/DIYLibrary.Web"

install -m 0644 "${SCRIPT_DIR}/diylibrary.service" /etc/systemd/system/diylibrary.service
install -m 0755 "${SCRIPT_DIR}/kiosk-browser.sh" "${INSTALL_DIR}/kiosk-browser.sh"

POLKIT_RULES=/etc/polkit-1/rules.d
if [[ -d "${POLKIT_RULES}" ]]; then
  install -m 0644 "${SCRIPT_DIR}/diylibrary-reboot.rules" "${POLKIT_RULES}/49-diylibrary-reboot.rules"
else
  echo "polkit rules directory ${POLKIT_RULES} was not found. The Reboot menu will not restart the Pi until that rule is installed." >&2
fi

if [[ ! -f "${INSTALL_DIR}/appsettings.Production.json" ]]; then
  install -m 0640 "${SCRIPT_DIR}/appsettings.Production.example.json" "${INSTALL_DIR}/appsettings.Production.json"
  chown diylibrary:diylibrary "${INSTALL_DIR}/appsettings.Production.json"
  echo "Wrote ${INSTALL_DIR}/appsettings.Production.json"
fi

systemctl daemon-reload
systemctl enable --now diylibrary.service
echo "DIYLibrary is running. Kiosk URL: http://localhost:5000"
echo "If no one is a librarian yet, add the first one by membership card:"
echo "  cd ${INSTALL_DIR} && sudo -u diylibrary ASPNETCORE_ENVIRONMENT=Production ./DIYLibrary.Web --add-librarian M-0001 'Full Name'"

if [[ -n "${DESKTOP_USER}" && -d "/home/${DESKTOP_USER}" ]]; then
  AUTOSTART="/home/${DESKTOP_USER}/.config/autostart"
  mkdir -p "${AUTOSTART}"
  install -m 0644 "${SCRIPT_DIR}/diylibrary-kiosk.desktop" "${AUTOSTART}/diylibrary-kiosk.desktop"
  chown -R "${DESKTOP_USER}:${DESKTOP_USER}" "/home/${DESKTOP_USER}/.config"
  echo "Chromium kiosk autostart installed for ${DESKTOP_USER}."
else
  echo "No desktop user was detected. Copy deploy/diylibrary-kiosk.desktop into the kiosk user's ~/.config/autostart/."
fi
