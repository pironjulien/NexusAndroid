# Sourced by every command of this bench. BENCH holds everything it downloads and writes; nothing goes in the repository.
export BENCH="${BENCH:-$HOME/.nexus/build/nexus-android/androidworld}"
export ANDROID_HOME="$(cygpath -m "${ANDROID_HOME:-$LOCALAPPDATA/Android/Sdk}")" ANDROID_SDK_ROOT="$(cygpath -m "${ANDROID_HOME:-$LOCALAPPDATA/Android/Sdk}")"
export ANDROID_AVD_HOME="$(cygpath -m "$BENCH/avd")" ADB="$ANDROID_HOME/platform-tools/adb.exe" PYTHONUTF8=1
# An adb server of its own, without network discovery: a real phone plugged in or paired on 5037 is never seen.
export ANDROID_ADB_SERVER_PORT=5038 ADB_MDNS=0 ADB_MDNS_AUTO_CONNECT=0 ADB_LOCAL_TRANSPORT_MAX_PORT=5610
export SERIAL=emulator-5600
