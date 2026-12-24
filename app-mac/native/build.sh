#!/bin/sh
# Builds libchillipty.dylib and the start guard, both for Apple silicon and Intel, into the folder given as $1.
set -e
cd "$(dirname "$0")"
mkdir -p "$1"
clang -O2 -Wall -Wextra -Werror -arch arm64 -arch x86_64 -mmacosx-version-min=13.0 -fvisibility=hidden -dynamiclib \
  -framework IOKit -framework CoreFoundation -install_name @rpath/libchillipty.dylib -o "$1/libchillipty.dylib" chillipty.c

# the start guard: a static part of the program itself
for a in arm64 x86_64; do
  clang -O2 -Wall -Wextra -Werror -arch $a -mmacosx-version-min=13.0 -c -o "$1/guard-$a.o" guard.c
done
lipo -create "$1/guard-arm64.o" "$1/guard-x86_64.o" -output "$1/guard.o"
rm -f "$1/libchilliguard.a"
libtool -static -o "$1/libchilliguard.a" "$1/guard.o"
rm -f "$1"/guard*.o
