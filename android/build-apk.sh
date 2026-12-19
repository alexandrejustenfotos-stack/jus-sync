#!/usr/bin/env bash
set -euo pipefail

project="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
app="$project/app/src/main"
sdk="${ANDROID_SDK_ROOT:?Configure o caminho do Android SDK em ANDROID_SDK_ROOT.}"
tools="$sdk/build-tools/36.0.0"
android="$sdk/platforms/android-36/android.jar"
core="${JUSSYNC_ZXING_JAR:?Informe o caminho do JAR ZXing Core 3.5.4.}"
key="${JUSSYNC_APK_KEYSTORE:?Informe o caminho da chave de assinatura Android.}"
alias="${JUSSYNC_APK_KEY_ALIAS:-jussync-android}"
: "${JUSSYNC_APK_PASSWORD:?Defina JUSSYNC_APK_PASSWORD para assinar.}"
output="${1:-$project/JusSync_V1.1.0_Android.apk}"
mkdir -p -- "$(dirname -- "$output")"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
mkdir -p "$work"/{generated,classes,dex,assets}

"$tools/aapt2" compile --dir "$app/res" -o "$work/res.zip"
cp "$project/ZXing-LICENSE.txt" "$work/assets/ZXing-LICENSE.txt"
"$tools/aapt2" link -o "$work/resources.apk" -I "$android" \
    --manifest "$app/AndroidManifest.xml" --java "$work/generated" -A "$work/assets" \
    --min-sdk-version 26 --target-sdk-version 36 --version-code 110 --version-name 1.1.0 \
    "$work/res.zip"

if command -v javac >/dev/null 2>&1; then
    compiler=(javac)
else
    compiler=(java -m jdk.compiler/com.sun.tools.javac.Main)
fi
mapfile -d '' source < <(find "$app/java" "$work/generated" -name '*.java' -print0)
"${compiler[@]}" -encoding UTF-8 -source 8 -target 8 -Xlint:-options -bootclasspath "$tools/core-lambda-stubs.jar:$android" -cp "$core" -d "$work/classes" "${source[@]}"
(
    cd "$work/classes"
    zip -qr "$work/app.jar" .
)
"$tools/d8" --release --min-api 26 --lib "$android" --output "$work/dex" "$work/app.jar" "$core"
(
    cd "$work/dex"
    zip -q "$work/resources.apk" classes*.dex
)
"$tools/zipalign" -f -P 16 4 "$work/resources.apk" "$work/aligned.apk"
"$tools/apksigner" sign --ks "$key" --ks-key-alias "$alias" \
    --ks-pass env:JUSSYNC_APK_PASSWORD --key-pass env:JUSSYNC_APK_PASSWORD \
    --out "$output" "$work/aligned.apk"
"$tools/apksigner" verify --verbose "$output"
"$tools/zipalign" -c -P 16 4 "$output"
