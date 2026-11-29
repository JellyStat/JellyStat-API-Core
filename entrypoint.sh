#!/bin/sh
set -e

DATA_DIRS="/app/wwwroot /app/backups"

# Started as root (the image default): hand the writable folders to PUID:PGID, then run dotnet as that user.
# Defaults to the .NET image's built-in app user.
if [ "$(id -u)" = "0" ]; then
    PUID="${PUID:-$APP_UID}"
    PGID="${PGID:-$APP_UID}"

    mkdir -p $DATA_DIRS
    chown -R "$PUID:$PGID" $DATA_DIRS /home/app \
        || echo "WARNING: could not change ownership of $DATA_DIRS"

    export HOME=/home/app
    echo "Container starting as $PUID:$PGID"
    exec setpriv --reuid="$PUID" --regid="$PGID" --clear-groups dotnet Jellystat-API-Core.dll "$@"
fi

# Started with a custom user (compose `user:` / docker run --user): ownership can't be changed from here
echo "Container starting as $(id -u):$(id -g)"
for dir in $DATA_DIRS; do
    [ -w "$dir" ] || echo "WARNING: $dir is not writable by UID $(id -u)"
done

exec dotnet Jellystat-API-Core.dll "$@"
