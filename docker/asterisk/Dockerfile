# Asterisk 22 LTS built from the official source tarball (there is no official Docker image).
# First build takes ~5-10 minutes; after that it is cached.
FROM debian:bookworm-slim

ARG ASTERISK_VERSION=22-current

RUN apt-get update && apt-get install -y --no-install-recommends \
        build-essential ca-certificates curl pkg-config bzip2 patch xz-utils python3 \
        libedit-dev libjansson-dev libxml2-dev uuid-dev libsqlite3-dev libssl-dev libsrtp2-dev libcurl4-openssl-dev \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /usr/src
RUN curl -fsSL "https://downloads.asterisk.org/pub/telephony/asterisk/asterisk-${ASTERISK_VERSION}.tar.gz" | tar xz \
    && mv asterisk-22.* asterisk

WORKDIR /usr/src/asterisk
# Bundled pjproject (default) gives a PJSIP known to work with this Asterisk version.
# BUILD_NATIVE off keeps the binary portable; default menuselect includes ARI and the English core sounds.
RUN ./configure > /dev/null \
    && make menuselect.makeopts \
    && menuselect/menuselect --disable BUILD_NATIVE menuselect.makeopts \
    && make -j"$(nproc)" > /dev/null \
    && make install > /dev/null \
    && make samples > /dev/null \
    && ldconfig

COPY entrypoint.sh /usr/local/bin/entrypoint.sh
RUN chmod +x /usr/local/bin/entrypoint.sh

EXPOSE 5060/udp 8088/tcp 10000-10099/udp
ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]
CMD ["asterisk", "-f", "-vvv"]
