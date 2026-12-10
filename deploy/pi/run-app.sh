#!/bin/bash
# Start the published app. Migrations run inside the process, the same way
# they do for `dotnet run`. The database path stays the relative
# data/library.db from appsettings, which follows the data symlink into
# /opt/diylibrary/state and is never inside the git checkout.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source-path=SCRIPTDIR
# shellcheck source=lib.sh
source "${SCRIPT_DIR}/lib.sh"

load_config
validate_config || exit 1

if [[ ! -x "${DIYLIBRARY_ROOT}/current/DIYLibrary.Web" ]]; then
  log "No binary at ${DIYLIBRARY_ROOT}/current/DIYLibrary.Web"
  exit 1
fi

cd "${DIYLIBRARY_ROOT}/current" || exit 1
export ASPNETCORE_ENVIRONMENT=Production
# Loopback only. Chromium on this Pi opens the kiosk. The app is not served
# on the LAN, so librarian card numbers are not sent in the clear.
export ASPNETCORE_URLS="${DIYLIBRARY_URL}"
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0
exec ./DIYLibrary.Web
