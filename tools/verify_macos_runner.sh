#!/bin/sh
set -eu
if [ "$(uname -m)" != arm64 ]; then
  echo 'Native ARM64 macOS runner is required.' >&2
  exit 1
fi
major=$(sw_vers -productVersion | cut -d . -f 1)
if [ "$major" -lt 26 ]; then
  echo 'macOS 26 or newer is required to execute the product and its tests.' >&2
  exit 1
fi
uname -m
sw_vers
