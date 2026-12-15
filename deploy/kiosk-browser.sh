#!/bin/bash
# Wait until the app answers, then keep Chromium full screen on the touchscreen.
# Works from the Pi boot service and from the desktop autostart used by setup.sh.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if [[ -f "${SCRIPT_DIR}/lib.sh" ]]; then
  # shellcheck source-path=SCRIPTDIR/pi
  # shellcheck source=lib.sh
  source "${SCRIPT_DIR}/lib.sh"
  load_config
else
  DIYLIBRARY_URL="${DIYLIBRARY_URL:-http://127.0.0.1:5000}"
  config="${DIYLIBRARY_CONFIG:-/etc/diylibrary/diylibrary.env}"
  if [[ -f "${config}" ]]; then
    while IFS= read -r line || [[ -n "${line}" ]]; do
      [[ "${line}" =~ ^[[:space:]]*# ]] && continue
      if [[ "${line}" =~ ^DIYLIBRARY_URL=(.*)$ ]]; then
        DIYLIBRARY_URL="${BASH_REMATCH[1]}"
        DIYLIBRARY_URL="${DIYLIBRARY_URL%\"}"
        DIYLIBRARY_URL="${DIYLIBRARY_URL#\"}"
        DIYLIBRARY_URL="${DIYLIBRARY_URL%\'}"
        DIYLIBRARY_URL="${DIYLIBRARY_URL#\'}"
      fi
    done < "${config}"
  fi
fi

HEALTH="${DIYLIBRARY_URL%/}/health"
SESSION=""
BROWSER=""
browser_pid=""
unclutter_pid=""

log_kiosk() {
  printf '%s %s\n' "$(date -Is)" "$*"
  if command -v logger >/dev/null 2>&1; then
    logger -t diylibrary-kiosk -- "$*" || true
  fi
}

cleanup() {
  if [[ -n "${browser_pid}" ]]; then
    kill "${browser_pid}" 2>/dev/null || true
    wait "${browser_pid}" 2>/dev/null || true
    browser_pid=""
  fi
  if [[ -n "${unclutter_pid}" ]]; then
    kill "${unclutter_pid}" 2>/dev/null || true
    wait "${unclutter_pid}" 2>/dev/null || true
    unclutter_pid=""
  fi
}
trap cleanup EXIT INT TERM

wait_for_health() {
  local announced=0
  while ! curl -fsS --max-time 2 "${HEALTH}" >/dev/null 2>&1; do
    if [[ "${announced}" -eq 0 ]]; then
      log_kiosk "Waiting for ${HEALTH}"
      announced=1
    fi
    sleep 2
  done
  log_kiosk "App answered ${HEALTH}"
}

# Prefer a session the desktop already exported. Otherwise look for the
# logged-in user's Wayland socket (labwc or wayfire) or an X11 display.
detect_session() {
  local uid runtime candidate name
  uid="$(id -u)"
  runtime="${XDG_RUNTIME_DIR:-/run/user/${uid}}"
  if [[ -d "${runtime}" ]]; then
    export XDG_RUNTIME_DIR="${runtime}"
  fi

  if [[ -n "${WAYLAND_DISPLAY:-}" && -S "${runtime}/${WAYLAND_DISPLAY}" ]]; then
    SESSION=wayland
    return 0
  fi

  for candidate in "${runtime}"/wayland-*; do
    [[ -S "${candidate}" ]] || continue
    [[ "${candidate}" == *.lock ]] && continue
    name="$(basename "${candidate}")"
    export WAYLAND_DISPLAY="${name}"
    SESSION=wayland
    return 0
  done

  if [[ -n "${DISPLAY:-}" ]]; then
    SESSION=x11
    if [[ -z "${XAUTHORITY:-}" && -n "${HOME:-}" && -f "${HOME}/.Xauthority" ]]; then
      export XAUTHORITY="${HOME}/.Xauthority"
    fi
    return 0
  fi

  if [[ -S /tmp/.X11-unix/X0 ]]; then
    export DISPLAY=:0
    if [[ -z "${XAUTHORITY:-}" && -n "${HOME:-}" && -f "${HOME}/.Xauthority" ]]; then
      export XAUTHORITY="${HOME}/.Xauthority"
    fi
    SESSION=x11
    return 0
  fi
  return 1
}

wait_for_session() {
  local announced=0
  until detect_session; do
    if [[ "${announced}" -eq 0 ]]; then
      log_kiosk "Waiting for a Wayland or X11 session."
      announced=1
    fi
    sleep 2
  done
  log_kiosk "Using the ${SESSION} display."
}

apply_runtime_blanking() {
  if command -v pkill >/dev/null 2>&1; then
    pkill -u "$(id -u)" swayidle >/dev/null 2>&1 || true
  fi
  if [[ "${SESSION}" == "wayland" ]] && command -v wlopm >/dev/null 2>&1; then
    wlopm --on '*' || true
  fi
  if [[ -n "${DISPLAY:-}" ]] && command -v xset >/dev/null 2>&1; then
    xset s off || true
    xset s noblank || true
    xset -dpms || true
  fi
}

hide_cursor() {
  export XCURSOR_THEME="${XCURSOR_THEME:-diylibrary-blank}"
  export XCURSOR_SIZE="${XCURSOR_SIZE:-24}"
  if [[ -n "${unclutter_pid}" ]]; then
    return 0
  fi
  if [[ -z "${DISPLAY:-}" ]]; then
    return 0
  fi
  if command -v unclutter-xfixes >/dev/null 2>&1; then
    unclutter-xfixes -idle 0 >/dev/null 2>&1 &
    unclutter_pid=$!
  elif command -v unclutter >/dev/null 2>&1; then
    unclutter -idle 0 -root >/dev/null 2>&1 &
    unclutter_pid=$!
  fi
}

prepare_profile() {
  local dir="${HOME}/.cache/diylibrary/chromium/Default"
  mkdir -p "${dir}"
  cat > "${dir}/Preferences" <<'EOF'
{"session":{"restore_on_startup":5},"profile":{"exit_type":"Normal","exited_cleanly":true}}
EOF
}

find_browser() {
  if command -v chromium >/dev/null 2>&1; then
    BROWSER=chromium
    return 0
  fi
  if command -v chromium-browser >/dev/null 2>&1; then
    BROWSER=chromium-browser
    return 0
  fi
  return 1
}

launch_browser() {
  local -a args
  # --touch-events=enabled makes the official touchscreen report touches.
  # Without it, Chromium on Raspberry Pi OS often turns a finger into mouse
  # clicks only, so a swipe cannot drag the cover gallery.
  # Incognito plus the crash-bubble flags stop the "restore pages" prompt
  # and the password-save bubble from covering the kiosk.
  args=(
    --kiosk
    --incognito
    --start-fullscreen
    --noerrdialogs
    --disable-infobars
    --disable-session-crashed-bubble
    --hide-crash-restore-bubble
    "--disable-features=InfiniteSessionRestore,TranslateUI"
    --no-first-run
    --no-default-browser-check
    --disable-translate
    --disable-sync
    --disable-component-update
    --check-for-update-interval=31536000
    --autoplay-policy=no-user-gesture-required
    --touch-events=enabled
    --overscroll-history-navigation=0
    --disable-pinch
    --password-store=basic
    "--user-data-dir=${HOME}/.cache/diylibrary/chromium"
  )
  if [[ "${SESSION}" == "wayland" ]]; then
    args+=(--ozone-platform=wayland)
  else
    args+=(--ozone-platform=x11)
  fi
  log_kiosk "Launching ${BROWSER} at ${DIYLIBRARY_URL}"
  "${BROWSER}" "${args[@]}" "${DIYLIBRARY_URL}" &
  browser_pid=$!
}

while true; do
  wait_for_health
  wait_for_session
  apply_runtime_blanking
  hide_cursor
  prepare_profile
  if ! find_browser; then
    log_kiosk "Chromium is not installed. Retrying."
    sleep 5
    continue
  fi
  launch_browser
  failures=0
  while [[ -n "${browser_pid}" ]] && kill -0 "${browser_pid}" 2>/dev/null; do
    if curl -fsS --max-time 2 "${HEALTH}" >/dev/null 2>&1; then
      failures=0
    else
      failures=$((failures + 1))
      if [[ "${failures}" -ge 5 ]]; then
        log_kiosk "App stopped answering. Closing Chromium until it is back."
        kill "${browser_pid}" 2>/dev/null || true
        wait "${browser_pid}" 2>/dev/null || true
        browser_pid=""
        break
      fi
    fi
    sleep 2
  done
  if [[ -n "${browser_pid}" ]]; then
    wait "${browser_pid}" 2>/dev/null || true
    browser_pid=""
    log_kiosk "Chromium exited. Launching it again when the app answers."
  fi
done
