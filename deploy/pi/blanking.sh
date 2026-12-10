#!/bin/bash
# Turn off screen blanking for the kiosk.
# labwc (current Raspberry Pi OS) blanks with swayidle in labwc autostart.
# wayfire (older Pi OS images) blanks from dpms_timeout in wayfire.ini.
# X11 blanks unless the server flags in 10-blanking.conf disable DPMS.
# The kiosk script also turns outputs back on at launch, because a setting
# written here only takes effect the next time the desktop starts.

strip_swayidle() {
  local file="$1"
  local tmp owner group mode
  [[ -f "${file}" ]] || return 0
  tmp="${file}.diylibrary-tmp"
  owner="$(stat -c '%u' "${file}")"
  group="$(stat -c '%g' "${file}")"
  mode="$(stat -c '%a' "${file}")"
  grep -v 'swayidle' "${file}" > "${tmp}" || true
  chown "${owner}:${group}" "${tmp}" 2>/dev/null || true
  chmod "${mode}" "${tmp}"
  mv "${tmp}" "${file}"
}

set_ini_key() {
  local file="$1"
  local section="$2"
  local key="$3"
  local value="$4"
  local tmp owner group mode
  [[ -f "${file}" ]] || return 0
  tmp="${file}.diylibrary-tmp"
  owner="$(stat -c '%u' "${file}")"
  group="$(stat -c '%g' "${file}")"
  mode="$(stat -c '%a' "${file}")"
  awk -v section="${section}" -v key="${key}" -v value="${value}" '
    function emit() { print key "=" value }
    BEGIN { in_section = 0; found = 0; done = 0 }
    /^\[/ {
      if (in_section && !found) { emit(); done = 1 }
      in_section = ($0 == "[" section "]")
      found = 0
    }
    in_section && $0 ~ "^" key "[[:space:]]*=" {
      emit()
      found = 1
      done = 1
      next
    }
    { print }
    END {
      if (!done) {
        print ""
        print "[" section "]"
        emit()
      }
    }
  ' "${file}" > "${tmp}"
  chown "${owner}:${group}" "${tmp}" 2>/dev/null || true
  chmod "${mode}" "${tmp}"
  mv "${tmp}" "${file}"
}

write_xorg_blanking() {
  local dest="${DIYLIBRARY_XORG_BLANKING:-/etc/X11/xorg.conf.d/10-blanking.conf}"
  mkdir -p "$(dirname "${dest}")"
  cat > "${dest}" <<'EOF'
Section "Extensions"
    Option "DPMS" "Disable"
EndSection

Section "ServerLayout"
    Identifier "ServerLayout0"
    Option "StandbyTime" "0"
    Option "SuspendTime" "0"
    Option "OffTime" "0"
    Option "BlankTime" "0"
EndSection
EOF
}

# home is the desktop user's home directory. System paths are edited only
# outside the test hook, so a unit test cannot rewrite /etc.
disable_blanking_files() {
  local home="$1"
  strip_swayidle "${home}/.config/labwc/autostart"
  set_ini_key "${home}/.config/wayfire.ini" idle dpms_timeout -1
  set_ini_key "${home}/.config/wayfire.ini" idle screensaver_timeout -1
  if [[ "${DIYLIBRARY_TEST_HOOKS:-}" == 1 ]]; then
    if [[ -n "${DIYLIBRARY_XORG_BLANKING:-}" ]]; then
      write_xorg_blanking
    fi
    return 0
  fi
  strip_swayidle /etc/xdg/labwc/autostart
  strip_swayidle /etc/xdg/labwc-greeter/autostart
  set_ini_key /etc/wayfire/defaults.ini idle dpms_timeout -1
  set_ini_key /etc/wayfire/defaults.ini idle screensaver_timeout -1
  write_xorg_blanking
  if command -v raspi-config >/dev/null 2>&1; then
    raspi-config nonint do_blanking 1 || true
  fi
}
