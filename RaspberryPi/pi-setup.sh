#!/usr/bin/env bash
# Arcademia Raspberry Pi setup
# Run all stages: ./pi-setup.sh
# Run some stages: ./pi-setup.sh launcher kiosk
set -euo pipefail

ROOT="${ARCADEMIA_ROOT:-$HOME/Arcademia}"
SRC="${ARCADEMIA_SRC:-$HOME/src}"
LAUNCHER_REPO="${LAUNCHER_REPO:-https://github.com/Arcademia-Project/Arcademia-Launcher.git}"
LAUNCHER_BRANCH="${LAUNCHER_BRANCH:-main}"
WINE_ASSET_PATTERN="${WINE_ASSET_PATTERN:-^wine-[0-9.]+-amd64\.tar\.xz$}"
DOTNET_DIR=/opt/dotnet
WINE_DIR=/opt/wine
BOOT_CONFIG=/boot/firmware/config.txt

MODEL="$(tr -d '\0' < /proc/device-tree/model)"
IS_PI5=false
[[ "$MODEL" == *"Raspberry Pi 5"* ]] && IS_PI5=true

log() { printf '\n\033[1;35m== %s ==\033[0m\n' "$*"; }

if [[ "$(uname -m)" != "aarch64" ]]; then
    echo "This needs the 64-bit Raspberry Pi OS (uname -m reports $(uname -m))."
    exit 1
fi

# Packages
stage_packages() {
    log "System packages"
    sudo apt-get update
    sudo apt-get full-upgrade -y
    sudo apt-get install -y \
        git curl ca-certificates unzip zip xz-utils jq cabextract \
        build-essential cmake python3 gcc-mingw-w64-x86-64 \
        xserver-xorg xinit openbox x11-xserver-utils xdotool unclutter-xfixes \
        libx11-6 libxtst6 libice6 libsm6 libxrandr2 libxi6 libxcursor1 \
        fontconfig fonts-dejavu-core libicu-dev \
        mesa-utils mesa-vulkan-drivers vulkan-tools libgl1-mesa-dri \
        pipewire pipewire-pulse wireplumber \
        libsdl2-2.0-0 libxkbregistry0 gstreamer1.0-plugins-base gstreamer1.0-plugins-good \
        htop
}

# Boot settings
stage_boot() {
    log "Boot settings ($MODEL)"
    sudo raspi-config nonint do_boot_behaviour B2
    sudo raspi-config nonint do_blanking 1

    if $IS_PI5 && ! grep -q '^kernel=kernel8.img' "$BOOT_CONFIG"; then
        echo "Pi 5: switching to the 4K page kernel that box64 and Wine need"
        echo 'kernel=kernel8.img' | sudo tee -a "$BOOT_CONFIG" > /dev/null
    fi
}

# Box64
stage_box64() {
    log "Box64"
    local flag=RPI4ARM64
    $IS_PI5 && flag=RPI5ARM64

    mkdir -p "$SRC"
    if [[ -d "$SRC/box64/.git" ]]; then
        git -C "$SRC/box64" pull --ff-only
    else
        git clone --depth 1 https://github.com/ptitSeb/box64 "$SRC/box64"
    fi

    cmake -S "$SRC/box64" -B "$SRC/box64/build" -D "$flag=1" -D CMAKE_BUILD_TYPE=RelWithDebInfo
    cmake --build "$SRC/box64/build" -j"$(nproc)"
    sudo cmake --install "$SRC/box64/build"
    sudo systemctl restart systemd-binfmt
    box64 --version
}

# Wine
stage_wine() {
    log "Wine (x86_64, run through box64)"
    local url
    url="$(curl -fsSL https://api.github.com/repos/Kron4ek/Wine-Builds/releases/latest \
        | jq -r --arg re "$WINE_ASSET_PATTERN" '.assets[] | select(.name | test($re)) | .browser_download_url' \
        | head -n 1)"

    if [[ -z "$url" ]]; then
        echo "No Wine build matched $WINE_ASSET_PATTERN"
        exit 1
    fi

    echo "Downloading $url"
    curl -fL "$url" -o /tmp/wine.tar.xz
    sudo rm -rf "$WINE_DIR"
    sudo mkdir -p "$WINE_DIR"
    sudo tar -xJf /tmp/wine.tar.xz -C "$WINE_DIR" --strip-components=1
    rm /tmp/wine.tar.xz

    for bin in wine wine64 wineserver wineboot winecfg; do
        if [[ -e "$WINE_DIR/bin/$bin" ]]; then
            sudo ln -sf "$WINE_DIR/bin/$bin" "/usr/local/bin/$bin"
        fi
    done

    curl -fsSL https://raw.githubusercontent.com/Winetricks/winetricks/master/src/winetricks -o /tmp/winetricks
    sudo install -m 755 /tmp/winetricks /usr/local/bin/winetricks
    rm /tmp/winetricks
    wine --version
}

# .NET SDK
stage_dotnet() {
    log ".NET 10 SDK"
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
    sudo bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$DOTNET_DIR"
    rm /tmp/dotnet-install.sh
    sudo ln -sf "$DOTNET_DIR/dotnet" /usr/local/bin/dotnet

    if ! grep -q DOTNET_ROOT "$HOME/.profile"; then
        {
            echo "export DOTNET_ROOT=$DOTNET_DIR"
            echo 'export DOTNET_CLI_TELEMETRY_OPTOUT=1'
        } >> "$HOME/.profile"
    fi

    dotnet --version
}

# Launcher build
stage_launcher() {
    log "Arcademia Launcher (linux-arm64)"
    export DOTNET_ROOT="$DOTNET_DIR"
    export DOTNET_CLI_TELEMETRY_OPTOUT=1
    local repo="$SRC/Arcademia-Launcher"

    mkdir -p "$SRC" "$ROOT"
    if [[ -d "$repo/.git" ]]; then
        git -C "$repo" fetch origin
        git -C "$repo" checkout "$LAUNCHER_BRANCH"
        git -C "$repo" pull --ff-only
    else
        git clone --branch "$LAUNCHER_BRANCH" "$LAUNCHER_REPO" "$repo"
    fi

    rm -rf "$ROOT/Launcher.new"
    dotnet publish "$repo/Arcademia-Launcher.csproj" -c Release \
        -r linux-arm64 --self-contained true -o "$ROOT/Launcher.new"
    chmod +x "$ROOT/Launcher.new/Arcademia-Launcher"

    mkdir -p "$ROOT/Launcher"
    cp -a "$ROOT/Launcher.new/." "$ROOT/Launcher/"
    rm -rf "$ROOT/Launcher.new"
    echo "Installed to $ROOT/Launcher (games and launcher data kept)"
}

# Kiosk session
stage_kiosk() {
    log "Kiosk session (X11 + openbox)"
    mkdir -p "$ROOT" "$HOME/.config/openbox"

    if [[ ! -f "$ROOT/Config.json" ]]; then
        cat > "$ROOT/Config.json" <<'JSON'
{
  "ApiHost": "https://your-manager-host",
  "ApiUser": "MachineUsername",
  "ApiPass": "MachinePassword",
  "NoInputTimeout_ms": 120000
}
JSON
        echo "Wrote a placeholder $ROOT/Config.json: fill in the machine credentials"
    fi

    cat > "$ROOT/start-launcher.sh" <<EOF
#!/usr/bin/env bash
export WINEDEBUG=-all
export BOX64_LOG=0
export MESA_GL_VERSION_OVERRIDE=\${MESA_GL_VERSION_OVERRIDE:-3.3}
export MESA_GLSL_VERSION_OVERRIDE=\${MESA_GLSL_VERSION_OVERRIDE:-330}
cd "$ROOT"
while true; do
    "$ROOT/Launcher/Arcademia-Launcher" >> "$ROOT/launcher-console.log" 2>&1
    sleep 3
done
EOF
    chmod +x "$ROOT/start-launcher.sh"

    cat > "$HOME/.config/openbox/autostart" <<EOF
xset s off
xset s noblank
xset -dpms
unclutter --start-hidden --timeout 1 --ignore-scrolling &
[ -f "$ROOT/.no-autostart" ] || "$ROOT/start-launcher.sh" &
EOF

    echo 'exec openbox-session' > "$HOME/.xinitrc"

    if ! grep -q 'exec startx' "$HOME/.bash_profile" 2>/dev/null; then
        cat >> "$HOME/.bash_profile" <<'EOF'
[ -f ~/.profile ] && . ~/.profile
if [ -z "$DISPLAY" ] && [ "$(tty)" = "/dev/tty1" ]; then
    exec startx
fi
EOF
    fi
}

# Wine prefix
stage_prefix() {
    log "Wine prefix"
    mkdir -p "$ROOT/Proton"
    WINEPREFIX="$ROOT/Proton/prefix" WINEDEBUG=-all WINEDLLOVERRIDES="mscoree,mshtml=" wineboot --init || true
    WINEPREFIX="$ROOT/Proton/prefix" wineserver -w || true
}

stage_info() {
    log "Summary"
    echo "Model:   $MODEL"
    echo "Kernel:  $(uname -r) (page size $(getconf PAGESIZE))"
    command -v box64 > /dev/null && echo "Box64:   $(box64 --version 2>&1 | head -n 1)"
    command -v wine > /dev/null && echo "Wine:    $(wine --version 2>/dev/null)"
    command -v dotnet > /dev/null && echo ".NET:    $(dotnet --version)"
    [[ -x "$ROOT/Launcher/Arcademia-Launcher" ]] && echo "Launcher: $ROOT/Launcher"
    echo "Reboot to start the kiosk session: sudo reboot"
}

STAGES=("$@")
[[ ${#STAGES[@]} -eq 0 ]] && STAGES=(packages boot box64 wine dotnet launcher kiosk prefix)

for stage in "${STAGES[@]}"; do
    "stage_$stage"
done

stage_info
