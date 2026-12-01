#!/bin/sh
set -eu
mode=${1:-lint}
case "$mode" in
  lint) action='lint --strict' ;;
  format) action='format --in-place' ;;
  *) echo 'Usage: sh tools/format_swift.sh [lint|format]' >&2; exit 2 ;;
esac
# Explicit paths exclude SwiftPM generated sources and build caches.
xcrun swift-format $action --configuration configs/swift-format.json --recursive \
  src/domain/macos/LifeTrackerDomain/Package.swift src/domain/macos/LifeTrackerDomain/Sources \
  src/application/macos/LifeTrackerApplication/Package.swift src/application/macos/LifeTrackerApplication/Sources \
  src/infrastructure/macos/LifeTrackerInfrastructure/Package.swift src/infrastructure/macos/LifeTrackerInfrastructure/Sources \
  src/presentation/macos/LifeTrackerPresentation/Package.swift src/presentation/macos/LifeTrackerPresentation/Sources \
  src/bootstrap/macos/LifeTrackerDesktop/Package.swift src/bootstrap/macos/LifeTrackerDesktop/Sources \
  tests/unit/macos/Package.swift tests/unit/macos/Tests \
  tests/integration/macos/Package.swift tests/integration/macos/Tests
