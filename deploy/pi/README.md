# DIYLibrary on a Raspberry Pi

This is the boot setup for the lending kiosk. A 64-bit Raspberry Pi OS desktop image pulls a private GitHub branch, publishes the web app when that commit changed, and opens Chromium full screen on the touchscreen.

The Pi keeps three things outside the git checkout, so a pull cannot replace them:

| Path | What it is |
| --- | --- |
| `/opt/diylibrary/src` | Git working tree. This is the only directory `git` updates. |
| `/opt/diylibrary/state/data/library.db` | SQLite database, backups, and cover cache. |
| `/opt/diylibrary/state/appsettings.Production.json` | Production settings, including any SMTP password. |
| `/etc/diylibrary/diylibrary.env` | Branch, repository URL, and the loopback URL. |
| `/etc/diylibrary/deploy_key` | Read-only SSH private key. Never copy this into git. |

`/opt/diylibrary/current` points at the last publish that succeeded. `/opt/diylibrary/previous` is the one before it. Each publish gets a `data` symlink and an `appsettings.Production.json` symlink into `state/`, so the app still opens `data/library.db` relative to its content root.

The app applies its embedded SQL migrations when the process starts, the same way `dotnet run` does. The shell scripts do not run SQL.

The service binds `http://127.0.0.1:5000` (`ASPNETCORE_URLS`). It is not reachable from other machines on the LAN.

## First-time setup

Use the 64-bit Raspberry Pi OS desktop image, with automatic login, on the Pi 5. The first install needs a network connection. Later boots do not.

1. Boot the Pi, join the network, and open a terminal (or SSH in).

2. Install git:

```bash
sudo apt-get update
sudo apt-get install -y git
```

3. Create a deploy key the desktop user can use for the first clone:

```bash
mkdir -p ~/.ssh
ssh-keygen -t ed25519 -f ~/.ssh/diylibrary_deploy -N "" -C "diylibrary-kiosk"
cat ~/.ssh/diylibrary_deploy.pub
```

4. On GitHub, open **KabLabMakerSpace/DIYLibrary → Settings → Deploy keys → Add deploy key**. Paste the public key. Leave **Allow write access** unchecked. The Pi only fetches.

5. Clone and install. `install.sh` copies `~/.ssh/diylibrary_deploy` to `/etc/diylibrary/deploy_key` (mode 600, root) and does not replace a key already there.

```bash
GIT_SSH_COMMAND='ssh -i ~/.ssh/diylibrary_deploy -o IdentitiesOnly=yes -o StrictHostKeyChecking=accept-new' \
  git clone --depth 1 --branch develop git@github.com:KabLabMakerSpace/DIYLibrary.git ~/DIYLibrary
cd ~/DIYLibrary
sudo ./deploy/pi/install.sh
```

The installer installs git, curl, OpenSSH, Chromium, the .NET 10 SDK, the systemd units, and a blank cursor theme. It then publishes the branch named in `/etc/diylibrary/diylibrary.env`. The first publish can take several minutes. Chromium stays closed until `http://127.0.0.1:5000/health` answers.

6. Check the branch. The default is `develop`. Edit `DIYLIBRARY_BRANCH` to track a different branch, then run `sudo diylibrary-update`.

```bash
sudo nano /etc/diylibrary/diylibrary.env
```

7. Edit production settings if this kiosk needs SMTP or a Google Books key. The database file is created on first start. Do not commit this file.

```bash
sudo nano /opt/diylibrary/state/appsettings.Production.json
```

8. Add the first librarian, if nobody is one yet. Stop the app so two processes do not open the database.

```bash
sudo systemctl stop diylibrary
sudo -u diylibrary bash -c 'cd /opt/diylibrary/current && ASPNETCORE_ENVIRONMENT=Production ./DIYLibrary.Web --add-librarian M-0001 "Full Name"'
sudo systemctl start diylibrary
```

9. Reboot and leave the touchscreen on the desktop session:

```bash
sudo reboot
```

On each boot the Pi fetches the configured branch, publishes only when the commit changed, starts the app, waits until `/health` answers, and opens Chromium full screen. The desktop image must log in automatically, which is the Raspberry Pi OS desktop default. The browser session has to be the user named by `DIYLIBRARY_KIOSK_USER`.

You can delete `~/.ssh/diylibrary_deploy` after install. Boot uses `/etc/diylibrary/deploy_key` only. Do not copy that private key into the repository.

Re-running `sudo ./deploy/pi/install.sh` refreshes units and packages. It does not replace the deploy key, the database, or `appsettings.Production.json`.

## Deploy key

GitHub authenticates the Pi with a deploy key, not a personal access token and not a password stored in the repo.

- The private key on the Pi is `/etc/diylibrary/deploy_key`.
- The matching public key is `/etc/diylibrary/deploy_key.pub`.
- `/etc/diylibrary/ssh_config` forces that key and pins GitHub's public host keys from `deploy/pi/github_known_hosts`.
- The GitHub deploy key is read-only. Write access stays off.
- `DIYLIBRARY_REPO` in `/etc/diylibrary/diylibrary.env` is the SSH URL, `git@github.com:KabLabMakerSpace/DIYLibrary.git`.

To replace a lost key, generate a new one, install it over `/etc/diylibrary/deploy_key` with mode 600, add the new public key on GitHub, and remove the old deploy key. Then run `sudo diylibrary-update`.

## What happens on boot

1. `diylibrary-update.service` runs `update.sh`. It does not wait for the network to be online. `git fetch` gives up after 15 seconds.
2. If the fetch fails, or the publish fails, `/opt/diylibrary/current` stays on the last good release and the app still starts.
3. If the commit is already the active release, nothing is built.
4. A new commit is published with:

```bash
dotnet publish DIYLibrary.Web/DIYLibrary.Web.csproj \
  --configuration Release \
  --runtime linux-arm64 \
  --self-contained true
```

   The test project is not built. `CoverImageServiceTests` does not compile on `develop`, and the kiosk does not need it.
5. `diylibrary.service` runs the app as the `diylibrary` user and restarts it if the process crashes.
6. `diylibrary-kiosk.service` waits for `/health` and for a Wayland (`labwc` or `wayfire`) or X11 session, then launches Chromium. If Chromium exits, or the app stops answering, the browser is opened again when `/health` returns.

Chromium is started with kiosk mode, incognito, `--noerrdialogs`, the crash-restore flags, and a managed policy that turns session restore off. Screen blanking is turned off for labwc (the `swayidle` line), wayfire (`dpms_timeout=-1` when that ini file already exists), and X11 (`xset` and a DPMS xorg snippet). On X11, `unclutter` hides the pointer when that package is installed. On Wayland the pointer uses the blank cursor theme `diylibrary-blank`. `--touch-events=enabled` stays set so a swipe can move the cover row.

## How to update

Boot already updates. To update without rebooting:

```bash
sudo diylibrary-update
```

That fetches, publishes if the commit changed, and restarts the app when a new build is activated.

To track another branch, change `DIYLIBRARY_BRANCH` and run the same command.

If a new build is running and you want the one before it:

```bash
sudo diylibrary-rollback
```

Rollback keeps that commit skipped until the branch moves to a different commit. A bad migration may already have been applied to the database; rollback only switches the published binary.

## Logs

```bash
journalctl -u diylibrary-update -u diylibrary -u diylibrary-kiosk -b
tail -f /var/log/diylibrary/update.log
```

`/var/log/diylibrary/update.log` is the fetch and publish log. The app and Chromium write to the journal. `logrotate` keeps eight weekly archives.

## How to leave kiosk mode

From another machine:

```bash
ssh <user>@<pi>
sudo systemctl stop diylibrary-kiosk
```

The service restarts Chromium if you only close the window. Stopping the service is what leaves the desktop usable.

With a USB keyboard on the Pi: **Ctrl+Alt+F2**, log in, and run the same `systemctl stop` command. **Ctrl+Alt+F1** returns to the Wayland desktop on current Pi OS. On an X11 session, try **Ctrl+Alt+F7**.

Start the kiosk again:

```bash
sudo systemctl start diylibrary-kiosk
```

## If the network is down

The boot does not wait on `network-online`. A failed fetch is logged and the last good build runs. The same happens when GitHub rejects the key or `dotnet publish` fails: `current` is left alone, and `previous` is still there for `sudo diylibrary-rollback`.

The first boot, before any publish has succeeded, has nothing to fall back to. Connect the network, add the deploy key if the log says it was rejected, and run `sudo diylibrary-update`.

## Copied publish

`deploy/setup.sh` is the other path: publish `linux-arm64` on another machine, copy it over, and install that folder. Use that when the Pi should not compile. The Pi boot path above is the one that tracks GitHub. Do not run both against the same machine unless you mean to. `install.sh` imports an existing `setup.sh` publish into `releases/imported` and moves `data/` and `appsettings.Production.json` under `state/` so the database is kept.
