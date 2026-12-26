#!/bin/bash
# Pictures of the Android keyboard, as the iPhone's keyboard-smoke takes them: installs the debug
# APK in an emulator, makes MSTrans the keyboard, opens a message box (the debug build's
# KeyboardHostActivity) and takes screenshots, light and dark. Run from android/ after
# `./gradlew :app:assembleDebug`; the pictures go to android/screens. (Kept under android/ so that
# a change to it starts only the Android workflow.)
set -uo pipefail

APK=${1:-app/build/outputs/apk/debug/app-debug.apk}
OUT=screens
APP=vn.mocsinh.mstrans
IME=$APP/.keyboard.MSTransKeyboard
HOST=$APP/.debug.KeyboardHostActivity
IMAGE="system-images;android-34;default;x86_64"
SDKMANAGER="$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager"
AVDMANAGER="$ANDROID_HOME/cmdline-tools/latest/bin/avdmanager"
ADB="$ANDROID_HOME/platform-tools/adb"
mkdir -p "$OUT"

echo "::group::Emulator"
# The runner's user may use KVM: without it the emulator takes many minutes to start.
echo 'KERNEL=="kvm", GROUP="kvm", MODE="0666", OPTIONS+="static_node=kvm"' | sudo tee /etc/udev/rules.d/99-kvm4all.rules >/dev/null
sudo udevadm control --reload-rules
sudo udevadm trigger --name-match=kvm
yes | "$SDKMANAGER" --licenses >/dev/null 2>&1 || true
"$SDKMANAGER" "platform-tools" "emulator" "$IMAGE" >/dev/null || { echo "::error::The emulator image did not install"; exit 1; }
# One place for the device, for avdmanager and the emulator alike: on GitHub's runners avdmanager
# writes under ~/.config and the emulator looks under ~/.android.
export ANDROID_AVD_HOME="$HOME/.android/avd"
mkdir -p "$ANDROID_AVD_HOME"
echo no | "$AVDMANAGER" create avd -n mstrans -k "$IMAGE" -d pixel_6 --force >/dev/null || exit 1
"$ANDROID_HOME/emulator/emulator" -avd mstrans -no-window -no-audio -no-boot-anim -no-snapshot \
    -gpu swiftshader_indirect -camera-back none -camera-front none >"$OUT/emulator.log" 2>&1 &
EMULATOR=$!
booted=
for _ in $(seq 1 100); do
    kill -0 "$EMULATOR" 2>/dev/null || break
    if [ "$(timeout 10 "$ADB" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" = 1 ]; then booted=1; break; fi
    sleep 3
done
[ -n "$booted" ] || { echo "::error::The emulator did not start"; tail -30 "$OUT/emulator.log"; exit 1; }
"$ADB" shell input keyevent 82
"$ADB" shell settings put global window_animation_scale 0
"$ADB" shell settings put global transition_animation_scale 0
"$ADB" shell settings put global animator_duration_scale 0
echo "::endgroup::"

echo "::group::Install and choose the keyboard"
"$ADB" install -r "$APK" || { echo "::error::The APK did not install"; exit 1; }
# Android learns of a newly installed keyboard a moment after the install.
for _ in $(seq 1 20); do
    "$ADB" shell ime list -a -s | tr -d '\r' | grep -q -x -F "$IME" && break
    sleep 2
done
"$ADB" shell ime enable "$IME"
"$ADB" shell ime set "$IME"
"$ADB" shell ime list -a -s
CURRENT=$("$ADB" shell settings get secure default_input_method | tr -d '\r')
[ "$CURRENT" = "$IME" ] || { echo "::error::MSTrans is not the keyboard: $CURRENT"; exit 1; }
echo "::endgroup::"

FAILED=0
shot() {
    local name=$1 text=${2:-}
    # A new message box each time, without stopping the app: Android takes the keyboard away from an
    # app that is force-stopped and goes back to its own. One string for the phone's shell, the
    # draft in quotes: it has spaces.
    timeout 60 "$ADB" shell "am start -W -n $HOST --activity-clear-task${text:+ --es text '$text'}" >/dev/null
    sleep 6
    "$ADB" exec-out screencap -p > "$OUT/$name.png"
    # The keyboard's window is up when the input method says it is shown, and it is MSTrans's.
    local current
    current=$("$ADB" shell settings get secure default_input_method | tr -d '\r')
    if [ "$current" = "$IME" ] && "$ADB" shell dumpsys input_method | grep -q -E 'mInputShown=true|mShowRequested=true'; then
        echo "$name.png: keyboard shown"
    else
        FAILED=1
        echo "::error::MSTrans's keyboard did not come up for $name.png (keyboard: $current)"
    fi
}

echo "::group::Pictures"
"$ADB" shell cmd uimode night no
shot light
shot light-draft "Chào anh, em gửi lại báo giá tháng này nhé."
"$ADB" shell cmd uimode night yes
shot dark
shot dark-draft "Chào anh, em gửi lại báo giá tháng này nhé."
# The same native views as Settings, using an isolated in-memory sample.
for theme in dark light; do
    if [ "$theme" = light ]; then "$ADB" shell cmd uimode night no; fi
    timeout 30 "$ADB" shell "am start -W -n $HOST --activity-clear-task --ez previewCosts true" >/dev/null
    sleep 2
    "$ADB" exec-out screencap -p > "$OUT/models-$theme.png"
done
"$ADB" logcat -d -t 400 AndroidRuntime:E '*:S' > "$OUT/crashes.log" 2>&1
if grep -q "$APP" "$OUT/crashes.log"; then
    FAILED=1
    echo "::error::The app or its keyboard crashed"
    cat "$OUT/crashes.log"
fi
echo "::endgroup::"
timeout 20 "$ADB" emu kill >/dev/null 2>&1
exit $FAILED
