# Ansight development integration

Echo iOS links the aggregate Ansight Swift package. SDK startup and the developer UI are compiled only in Debug builds. The standard tool policy keeps reflection, secure storage and writes disabled.

Build with `bash scripts/build-ios.sh`. Run `ansight host status --json`, or `ansight host run` if no host is running. Simulator builds register automatically.

For an iPhone, run `ansight pairing issue --qr` on the Mac. In Echo, open **About Echo → Connect Ansight** and scan the enrollment QR once. Subsequent developer launches reconnect automatically.

Discover the installation with `ansight session list --connected --app-id com.alphaoutdoors.echo.mobile --json`. Inspect its available capabilities with `ansight app tools SESSION_ID --detail summary --include-unavailable --max-results 50 --json`.
