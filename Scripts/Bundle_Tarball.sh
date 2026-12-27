#!/bin/bash

# Packs the published Linux binaries into a tarball. This is the source archive the Flatpak
# manifest (Flatpak/com.getlibation.Libation.yml.in) builds from, and is also handy for a
# portable install. Unlike the .deb / .rpm bundles it does not move or delete the bin dir.

BIN_DIR=$1; shift
VERSION=$1; shift
ARCH=$1; shift

if [ -z "$BIN_DIR" ]
then
  echo "This script must be called with the Libation Linux bins directory as an argument."
  exit 1
fi

if [ ! -d "$BIN_DIR" ]
then
  echo "The directory \"$BIN_DIR\" does not exist."
  exit 1
fi

if [ -z "$VERSION" ]
then
  echo "This script must be called with the Libation version number as an argument."
  exit 1
fi

if [ -z "$ARCH" ]
then
  echo "This script must be called with the Libation cpu architecture as an argument."
  exit 1
fi

if [[ "$ARCH" == "x64" ]]
then
  ARCH="amd64"
fi

FILE_VERSION="${VERSION//\~/-}"

# The Flatpak manifest installs the AppStream metadata from the tarball, so the tarball has to
# carry it (the published bin dir only contains the desktop file and the icon).
METAINFO_DIR=$(cd "$(dirname "$0")/.." && pwd)/Source/LoadByOS/LinuxConfigApp
METAINFO=com.getlibation.Libation.metainfo.xml
if [ ! -f "$METAINFO_DIR/$METAINFO" ]
then
  echo "Metainfo not found: $METAINFO_DIR/$METAINFO"
  exit 1
fi

TAR_DIR=./tarball
mkdir -p "$TAR_DIR"

TARBALL="Libation.${FILE_VERSION}-linux-chardonnay-${ARCH}.tar.gz"

echo "Creating $TARBALL"
# Without this, a failed tar goes unnoticed because only the exit code of gzip counts.
set -o pipefail
# Deterministic archive: same contents produce the same file, so the Flatpak manifest's
# sha256 stays valid when the release is rebuilt from the same commit.
tar --sort=name --mtime='UTC 1970-01-01' --owner=0 --group=0 --numeric-owner \
  -C "$BIN_DIR" -cf - . -C "$METAINFO_DIR" "./$METAINFO" | gzip -9 -n > "$TAR_DIR/$TARBALL"

if [ $? -ne 0 ]
then
  echo "Error creating $TARBALL"
  exit 1
fi

echo "Done!"
