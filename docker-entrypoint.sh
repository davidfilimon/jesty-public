#!/bin/sh
set -eu

# The JWT signing key must stay stable across restarts, otherwise every restart
# signs users out. When the operator does not pass Jwt__SigningKey, generate a
# random key once and keep it in the persistent /data volume.
if [ -z "${Jwt__SigningKey:-}" ]; then
    key_file="/data/jwt-signing-key"
    mkdir -p /data
    if [ ! -s "$key_file" ]; then
        head -c 48 /dev/urandom | base64 | tr -d '\r\n' > "$key_file"
        chmod 600 "$key_file"
    fi
    Jwt__SigningKey="$(cat "$key_file")"
    export Jwt__SigningKey
fi

exec dotnet /app/Jesty.Music.Api.dll "$@"
