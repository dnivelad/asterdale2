#!/bin/sh
# Copies our config over the sample config, filling in the address phones should send audio to.
set -eu
EXTERNAL_IP="${EXTERNAL_IP:-127.0.0.1}"
for f in /etc/asterisk-custom/*.conf; do
    sed "s/@EXTERNAL_IP@/${EXTERNAL_IP}/g" "$f" > "/etc/asterisk/$(basename "$f")"
done
echo "Asterisk config applied (EXTERNAL_IP=${EXTERNAL_IP})"
exec "$@"
