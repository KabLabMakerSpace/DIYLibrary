#!/bin/sh
# Wait until the kiosk answers, then open Chromium full screen.
set -eu

URL="http://localhost:5000"
i=0
while [ "$i" -lt 60 ]; do
  if curl -fsS "$URL/health" >/dev/null 2>&1; then
    break
  fi
  i=$((i + 1))
  sleep 1
done

if command -v chromium >/dev/null 2>&1; then
  BROWSER=chromium
elif command -v chromium-browser >/dev/null 2>&1; then
  BROWSER=chromium-browser
else
  echo "Chromium is not installed." >&2
  exit 1
fi

# --touch-events=enabled makes the official touchscreen report touches.
# Without it, Chromium on Raspberry Pi OS often turns a finger into mouse
# clicks only, so a swipe cannot drag the cover gallery.
exec "$BROWSER" \
  --kiosk \
  --incognito \
  --noerrdialogs \
  --disable-infobars \
  --disable-session-crashed-bubble \
  --disable-translate \
  --check-for-update-interval=31536000 \
  --autoplay-policy=no-user-gesture-required \
  --touch-events=enabled \
  --disable-smooth-scrolling \
  "$URL"
