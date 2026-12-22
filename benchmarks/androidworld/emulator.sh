# The virtual phone, without a window: Pixel 6, API 33, google_apis x86_64, as AndroidWorld asks. Runs until stopped with
# "$ADB" -s "$SERIAL" emu kill
. "$(dirname "$0")/env.sh"
"$ADB" start-server >/dev/null 2>&1
exec "$ANDROID_HOME/emulator/emulator.exe" -avd AndroidWorldAvd -no-window -no-audio -no-boot-anim -no-snapshot \
  -gpu swiftshader_indirect -cores 6 -memory 4096 -port 5600 -grpc 8600
