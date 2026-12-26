#!/bin/sh
# Map the headless container's USER_UID/USER_GID names onto jlesage's USER_ID/GROUP_ID.
export USER_ID="${USER_UID:-${USER_ID:-1000}}"
export GROUP_ID="${USER_GID:-${GROUP_ID:-1000}}"
exec /init "$@"
