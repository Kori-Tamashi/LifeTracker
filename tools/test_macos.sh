#!/bin/sh
set -eu

level=${1:-unit}
case "$level" in
  unit|integration) if [ "$#" -gt 0 ]; then shift; fi ;;
  --*) level=unit ;;
  *) echo 'Usage: sh tools/test_macos.sh [unit|integration] [swift test options]' >&2; exit 2 ;;
esac
package="tests/$level/macos"
action=test
build_flag=
if [ "${1:-}" = --build-only ]; then
  shift
  action=build
  build_flag=--build-tests
fi

# Command Line Tools ships Testing.framework but SwiftPM does not always add its paths.
# Derive paths from the selected toolchain; do not require a particular developer machine.
developer_dir=$(xcode-select -p)
frameworks="$developer_dir/Library/Developer/Frameworks"
runtime="$developer_dir/Library/Developer/usr/lib"
case "$developer_dir" in
  */CommandLineTools)
    swift "$action" $build_flag -Xswiftc -warnings-as-errors --package-path "$package" --disable-xctest \
      -Xswiftc -F -Xswiftc "$frameworks" \
      -Xlinker -F -Xlinker "$frameworks" \
      -Xlinker -rpath -Xlinker "$frameworks" \
      -Xlinker -rpath -Xlinker "$runtime" "$@"
    ;;
  *) swift "$action" $build_flag -Xswiftc -warnings-as-errors --package-path "$package" "$@" ;;
esac
