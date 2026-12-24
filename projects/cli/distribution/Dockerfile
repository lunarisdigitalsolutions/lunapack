FROM mcr.microsoft.com/dotnet/runtime-deps:11.0-resolute-chiseled-extra@sha256:5545562e7279a31b2545bbdd2024dcdd213ad0cd9325c797b84f4e8293f10bda

ARG VERSION
ARG REVISION

LABEL org.opencontainers.image.title="Luna" \
      org.opencontainers.image.description="LunaPack command-line interface" \
      org.opencontainers.image.version="$VERSION" \
      org.opencontainers.image.revision="$REVISION" \
      org.opencontainers.image.source="https://github.com/lunarisdigitalsolutions/lunapack" \
      org.opencontainers.image.licenses="MIT"

WORKDIR /workspace
COPY --chmod=0555 luna /usr/local/bin/luna

USER app
ENTRYPOINT ["/usr/local/bin/luna"]
