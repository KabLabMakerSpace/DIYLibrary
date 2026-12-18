#!/bin/bash
# Exercise update, rollback, config checks, and blanking edits without a Pi.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
PI="${REPO_ROOT}/deploy/pi"

fail() {
  printf 'FAIL: %s\n' "$*" >&2
  exit 1
}

ok() {
  printf 'ok: %s\n' "$*"
}

export GIT_CONFIG_COUNT=1
export GIT_CONFIG_KEY_0=protocol.file.allow
export GIT_CONFIG_VALUE_0=always

# shellcheck source-path=SCRIPTDIR/..
# shellcheck source=lib.sh
source "${PI}/lib.sh"
# shellcheck source-path=SCRIPTDIR/..
# shellcheck source=blanking.sh
source "${PI}/blanking.sh"

test_config() {
  DIYLIBRARY_CONFIG=/nonexistent/diylibrary.env
  DIYLIBRARY_ROOT=/opt/diylibrary
  DIYLIBRARY_BRANCH=develop
  DIYLIBRARY_REPO=git@github.com:KabLabMakerSpace/DIYLibrary.git
  DIYLIBRARY_URL=http://127.0.0.1:5000
  DIYLIBRARY_TEST_HOOKS=1
  load_config
  validate_config || fail "default config should be valid"

  DIYLIBRARY_BRANCH="feature/kiosk"
  validate_config || fail "a branch with one slash should be valid"

  DIYLIBRARY_BRANCH="../main"
  if validate_config; then
    fail "a branch with .. should be rejected"
  fi

  DIYLIBRARY_BRANCH=develop
  DIYLIBRARY_URL="http://0.0.0.0:5000"
  if validate_config; then
    fail "a non-loopback URL should be rejected"
  fi

  DIYLIBRARY_URL="http://127.0.0.1:5000"
  DIYLIBRARY_REPO="https://github.com/KabLabMakerSpace/DIYLibrary.git"
  if validate_config; then
    fail "an https repo URL should be rejected"
  fi
  ok "config validation"
}

test_blanking() {
  local home xorg ini auto
  home="$(mktemp -d)"
  xorg="$(mktemp)"
  mkdir -p "${home}/.config/labwc"
  auto="${home}/.config/labwc/autostart"
  printf '%s\n' 'panel &' "swayidle -w timeout 600 'wlopm --off \\*' &" 'panel-rest &' > "${auto}"
  ini="${home}/.config/wayfire.ini"
  printf '%s\n' '[command]' 'binding=x' '' '[idle]' 'dpms_timeout=600' 'screensaver_timeout=300' > "${ini}"

  DIYLIBRARY_TEST_HOOKS=1
  DIYLIBRARY_XORG_BLANKING="${xorg}"
  disable_blanking_files "${home}"

  if grep -q swayidle "${auto}"; then
    fail "swayidle line should have been removed"
  fi
  grep -q 'panel &' "${auto}" || fail "other autostart lines should remain"
  grep -q '^dpms_timeout=-1$' "${ini}" || fail "dpms_timeout should be -1"
  grep -q '^screensaver_timeout=-1$' "${ini}" || fail "screensaver_timeout should be -1"
  grep -q 'binding=x' "${ini}" || fail "unrelated wayfire settings should remain"
  grep -q 'BlankTime' "${xorg}" || fail "xorg blanking file should be written"

  local empty="${home}/missing-wayfire.ini"
  set_ini_key "${empty}" idle dpms_timeout -1
  if [[ -f "${empty}" ]]; then
    fail "wayfire.ini should not be created when it does not exist"
  fi
  ok "blanking files"
}

make_origin() {
  local bare="$1"
  local work="$2"
  git init -q --bare "${bare}"
  git init -q -b kiosk "${work}"
  git -C "${work}" config user.email "diylibrary-test@example.com"
  git -C "${work}" config user.name "DIYLibrary Test"
  mkdir -p "${work}/DIYLibrary.Web"
  printf '%s\n' '<Project />' > "${work}/DIYLibrary.Web/DIYLibrary.Web.csproj"
  printf '%s\n' 'one' > "${work}/marker.txt"
  git -C "${work}" add .
  git -C "${work}" -c commit.gpgsign=false commit -q -m "one"
  git -C "${work}" remote add origin "${bare}"
  git -C "${work}" push -q origin kiosk
}

push_marker() {
  local work="$1"
  local message="$2"
  printf '%s\n' "${message}" >> "${work}/marker.txt"
  git -C "${work}" add marker.txt
  git -C "${work}" -c commit.gpgsign=false commit -q -m "${message}"
  git -C "${work}" push -q origin kiosk
}

write_cfg() {
  local cfg="$1"
  local bare="$2"
  local root="$3"
  cat > "${cfg}" <<EOF
# test config
DIYLIBRARY_BRANCH=kiosk
DIYLIBRARY_REPO=file://${bare}
DIYLIBRARY_URL=http://127.0.0.1:5000
DIYLIBRARY_ROOT=${root}
EOF
}

run_update() {
  local cfg="$1"
  local root="$2"
  DIYLIBRARY_CONFIG="${cfg}" \
    DIYLIBRARY_LOG="${root}/update.log" \
    DIYLIBRARY_TEST_HOOKS=1 \
    DIYLIBRARY_SKIP_SERVICE_RESTART=1 \
    DOTNET_ROOT="${root}/no-dotnet" \
    DIYLIBRARY_DOTNET_LOG="${root}/dotnet.log" \
    DIYLIBRARY_DOTNET_FAIL="${root}/dotnet-fail" \
    PATH="${FAKE_BIN}:${PATH}" \
    bash "${PI}/update.sh"
}

dotnet_calls() {
  local root="$1"
  if [[ ! -f "${root}/dotnet.log" ]]; then
    printf '0\n'
    return 0
  fi
  wc -l < "${root}/dotnet.log" | tr -d ' '
}

test_update_flow() {
  local tmp bare work root cfg sha_a sha_b sha_c calls
  tmp="$(mktemp -d)"
  bare="${tmp}/bare.git"
  work="${tmp}/work"
  root="${tmp}/opt"
  cfg="${tmp}/diylibrary.env"
  mkdir -p "${root}/no-dotnet" "${FAKE_BIN}"
  make_origin "${bare}" "${work}"
  write_cfg "${cfg}" "${bare}" "${root}"

  # No build and no network: the update must fail instead of pretending to start.
  cat > "${cfg}.offline" <<EOF
DIYLIBRARY_BRANCH=kiosk
DIYLIBRARY_REPO=file:///tmp/diylibrary-missing-${$}-does-not-exist
DIYLIBRARY_URL=http://127.0.0.1:5000
DIYLIBRARY_ROOT=${root}
EOF
  if DIYLIBRARY_CONFIG="${cfg}.offline" \
    DIYLIBRARY_LOG="${root}/update.log" \
    DIYLIBRARY_TEST_HOOKS=1 \
    DIYLIBRARY_SKIP_SERVICE_RESTART=1 \
    DOTNET_ROOT="${root}/no-dotnet" \
    PATH="${FAKE_BIN}:${PATH}" \
    bash "${PI}/update.sh"; then
    fail "offline update with no build should exit non-zero"
  fi
  ok "offline with no build fails"

  run_update "${cfg}" "${root}"
  sha_a="$(git -C "${work}" rev-parse HEAD)"
  [[ "$(readlink "${root}/current")" == "releases/${sha_a}" ]] || fail "current should be ${sha_a}"
  [[ -x "${root}/current/DIYLibrary.Web" ]] || fail "published binary missing"
  [[ "$(readlink "${root}/current/data")" == "${root}/state/data" ]] || fail "data symlink should point at state"
  [[ "$(readlink "${root}/current/appsettings.Production.json")" == "${root}/state/appsettings.Production.json" ]] || fail "settings symlink should point at state"
  [[ "${root}/state" != "${root}/src/"* ]] || fail "state must stay outside src"
  if find "${root}/src" \( -name 'library.db' -o -name 'appsettings.Production.json' \) | grep -q .; then
    fail "the git checkout should not contain the database or production settings"
  fi
  [[ "$(dotnet_calls "${root}")" == "1" ]] || fail "first update should publish once"
  grep -q 'DIYLibrary.Web/DIYLibrary.Web.csproj' "${root}/dotnet.log" || fail "publish should target the web project"
  grep -q -- '--configuration Release' "${root}/dotnet.log" || fail "publish should be Release"
  grep -q 'linux-arm64' "${root}/dotnet.log" || fail "publish should target linux-arm64"
  grep -q -- '--self-contained true' "${root}/dotnet.log" || fail "publish should be self-contained"
  if grep -q 'DIYLibrary.Tests' "${root}/dotnet.log" || grep -q 'slnx' "${root}/dotnet.log"; then
    fail "publish must not build the test project"
  fi
  ok "first publish"

  run_update "${cfg}" "${root}"
  [[ "$(dotnet_calls "${root}")" == "1" ]] || fail "unchanged commit should not publish again"
  ok "unchanged commit skips publish"

  push_marker "${work}" "two"
  sha_b="$(git -C "${work}" rev-parse HEAD)"
  touch "${root}/dotnet-fail"
  run_update "${cfg}" "${root}"
  [[ "$(readlink "${root}/current")" == "releases/${sha_a}" ]] || fail "failed publish should keep ${sha_a}"
  if compgen -G "${root}/releases/*.partial" > /dev/null; then
    fail "a failed publish should remove its partial directory"
  fi
  rm -f "${root}/dotnet-fail"
  ok "failed build keeps the last good release"

  run_update "${cfg}" "${root}"
  [[ "$(readlink "${root}/current")" == "releases/${sha_b}" ]] || fail "current should advance to ${sha_b}"
  [[ "$(readlink "${root}/previous")" == "releases/${sha_a}" ]] || fail "previous should be ${sha_a}"
  ok "successful build switches current and keeps previous"

  DIYLIBRARY_CONFIG="${cfg}" \
    DIYLIBRARY_LOG="${root}/update.log" \
    DIYLIBRARY_TEST_HOOKS=1 \
    DIYLIBRARY_SKIP_SERVICE_RESTART=1 \
    bash "${PI}/rollback.sh"
  [[ "$(readlink "${root}/current")" == "releases/${sha_a}" ]] || fail "rollback should restore ${sha_a}"
  [[ "$(readlink "${root}/previous")" == "releases/${sha_b}" ]] || fail "rollback should demote ${sha_b}"
  [[ "$(tr -d '[:space:]' < "${root}/state/skip-sha")" == "${sha_b}" ]] || fail "skip file should record ${sha_b}"

  calls="$(dotnet_calls "${root}")"
  run_update "${cfg}" "${root}"
  [[ "$(readlink "${root}/current")" == "releases/${sha_a}" ]] || fail "skipped commit should not be redeployed"
  [[ "$(dotnet_calls "${root}")" == "${calls}" ]] || fail "skipped commit should not publish"
  ok "rollback sticks until the branch moves"

  push_marker "${work}" "three"
  sha_c="$(git -C "${work}" rev-parse HEAD)"
  run_update "${cfg}" "${root}"
  [[ "$(readlink "${root}/current")" == "releases/${sha_c}" ]] || fail "a new commit should become current"
  [[ ! -d "${root}/releases/${sha_b}" ]] || fail "the skipped release should be pruned"
  [[ -d "${root}/releases/${sha_a}" ]] || fail "previous release should be kept"
  [[ ! -f "${root}/state/skip-sha" ]] || fail "skip file should be cleared when the branch moves"
  ok "new commit clears the rollback skip and prunes old releases"

  cat > "${cfg}.offline" <<EOF
DIYLIBRARY_BRANCH=kiosk
DIYLIBRARY_REPO=file:///tmp/diylibrary-missing-${$}-does-not-exist
DIYLIBRARY_URL=http://127.0.0.1:5000
DIYLIBRARY_ROOT=${root}
EOF
  DIYLIBRARY_CONFIG="${cfg}.offline" \
    DIYLIBRARY_LOG="${root}/update.log" \
    DIYLIBRARY_TEST_HOOKS=1 \
    DIYLIBRARY_SKIP_SERVICE_RESTART=1 \
    DOTNET_ROOT="${root}/no-dotnet" \
    PATH="${FAKE_BIN}:${PATH}" \
    bash "${PI}/update.sh"
  [[ "$(readlink "${root}/current")" == "releases/${sha_c}" ]] || fail "offline update should keep ${sha_c}"
  ok "offline boot keeps the last good build"

  cat > "${root}/current/DIYLibrary.Web" <<EOF
#!/bin/bash
printf '%s\n' "\${ASPNETCORE_URLS}" > "${root}/url.txt"
EOF
  chmod +x "${root}/current/DIYLibrary.Web"
  DIYLIBRARY_CONFIG="${cfg}" \
    DIYLIBRARY_LOG="${root}/update.log" \
    DIYLIBRARY_TEST_HOOKS=1 \
    bash "${PI}/run-app.sh"
  [[ "$(cat "${root}/url.txt")" == "http://127.0.0.1:5000" ]] || fail "the app should bind the configured loopback URL"
  ok "run-app binds the loopback URL"

  rm -rf "${tmp}"
}

FAKE_BIN="$(mktemp -d)"
cat > "${FAKE_BIN}/dotnet" <<'EOF'
#!/bin/bash
set -euo pipefail
printf '%s\n' "$*" >> "${DIYLIBRARY_DOTNET_LOG}"
for arg in "$@"; do
  case "${arg}" in
    *DIYLibrary.Tests*|*slnx*)
      echo "refusing ${arg}" >&2
      exit 2
      ;;
  esac
done
output=""
prev=""
for arg in "$@"; do
  if [[ "${prev}" == "--output" ]]; then
    output="${arg}"
  fi
  prev="${arg}"
done
if [[ -z "${output}" ]]; then
  echo "dotnet fake: missing --output" >&2
  exit 2
fi
if [[ -n "${DIYLIBRARY_DOTNET_FAIL:-}" && -f "${DIYLIBRARY_DOTNET_FAIL}" ]]; then
  echo "forced publish failure" >&2
  exit 1
fi
mkdir -p "${output}"
printf '%s\n' '#!/bin/bash' 'exit 0' > "${output}/DIYLibrary.Web"
chmod +x "${output}/DIYLibrary.Web"
EOF
chmod +x "${FAKE_BIN}/dotnet"

test_config
test_blanking
test_update_flow
ok "all deploy tests passed"
