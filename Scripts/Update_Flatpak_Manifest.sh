#!/bin/bash

# Generates Flatpak/com.getlibation.Libation.yml from the template
# Flatpak/com.getlibation.Libation.yml.in for a release.
#
#   Scripts/Update_Flatpak_Manifest.sh <version>
#       Downloads Libation.<version>-linux-chardonnay-{amd64,arm64}.tar.gz from the GitHub
#       release tagged v<version> and fills in the urls and sha256 checksums.
#
#   Scripts/Update_Flatpak_Manifest.sh <version> <tarball-dir>
#       Uses tarballs that are already on disk (eg: the ./tarball dir made by Bundle_Tarball.sh).

set -e

VERSION=$1
TARBALL_DIR=$2
TEMPLATE=$(dirname "$0")/../Flatpak/com.getlibation.Libation.yml.in
MANIFEST=$(dirname "$0")/../Flatpak/com.getlibation.Libation.yml

if [ -z "$VERSION" ]
then
  echo "Usage: $0 <version> [tarball-dir]"
  exit 1
fi

if [ ! -f "$TEMPLATE" ]
then
  echo "Template not found: $TEMPLATE"
  exit 1
fi

TMP_DIR=""
if [ -z "$TARBALL_DIR" ]
then
  TMP_DIR=$(mktemp -d)
  trap 'rm -rf "$TMP_DIR"' EXIT
  TARBALL_DIR="$TMP_DIR"
  for ARCH in amd64 arm64
  do
    FILE="Libation.${VERSION}-linux-chardonnay-${ARCH}.tar.gz"
    echo "Downloading $FILE"
    curl -fsSL -o "$TARBALL_DIR/$FILE" \
      "https://github.com/LibationOrg/Libation/releases/download/v${VERSION}/${FILE}"
  done
fi

SHA_AMD64=""
SHA_ARM64=""
for ARCH in amd64 arm64
do
  FILE="$TARBALL_DIR/Libation.${VERSION}-linux-chardonnay-${ARCH}.tar.gz"
  if [ ! -f "$FILE" ]
  then
    echo "Missing tarball: $FILE"
    exit 1
  fi

  SHA=$(sha256sum "$FILE" | cut -d' ' -f1)
  echo "$ARCH: $SHA"
  if [ "$ARCH" = amd64 ]
  then
    SHA_AMD64=$SHA
  else
    SHA_ARM64=$SHA
  fi
done

sed -e "s/@VERSION@/${VERSION}/g" \
    -e "s/@SHA256_AMD64@/${SHA_AMD64}/" \
    -e "s/@SHA256_ARM64@/${SHA_ARM64}/" \
    "$TEMPLATE" > "$MANIFEST"

echo "Generated $MANIFEST (Libation $VERSION)"
