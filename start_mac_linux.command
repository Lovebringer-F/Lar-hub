#!/bin/bash
cd "$(dirname "$0")"
if ! command -v node >/dev/null 2>&1; then
  echo "[ERROR] Node.js is required on macOS/Linux. Install from https://nodejs.org"
  exit 1
fi
node server/server.js
