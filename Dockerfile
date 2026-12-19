# syntax=docker/dockerfile:1

# ---------- Web UI (React + Vite) ----------
FROM node:24-alpine AS ui
WORKDIR /ui
# Release tags embed their version so the web client can show What's new after
# an update; branch/SHA builds keep the dev placeholder and stay quiet.
ARG JESTY_BUILD_VERSION=0.0.0
COPY jesty-ui/package.json jesty-ui/package-lock.json ./
RUN npm ci
COPY jesty-ui/ ./
RUN case "$JESTY_BUILD_VERSION" in v[0-9]*) VERSION="${JESTY_BUILD_VERSION#v}" ;; *) VERSION="0.0.0" ;; esac; \
    JESTY_VERSION_NAME="$VERSION" npm run build

# ---------- API server (.NET 10) ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY jesty-server/ jesty-server/
RUN dotnet publish jesty-server/Jesty.Music.Api.csproj \
    -c Release -o /app/publish --nologo

# ---------- Runtime: API + Web UI + audio analysis tools ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# ffmpeg/py3+numpy power the offline audio analysis; curl is used by the healthcheck.
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates \
        curl \
        ffmpeg \
        python3 \
        python3-numpy \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

# Release metadata lets the in-app update card check GitHub and ask Watchtower
# to pull the matching published image. Local builds keep the placeholders and
# report that they cannot self-update.
ARG JESTY_BUILD_VERSION=local
ARG JESTY_BUILD_SHA=local
ARG JESTY_BUILD_CHANNEL=main
LABEL org.opencontainers.image.version=$JESTY_BUILD_VERSION \
      org.opencontainers.image.revision=$JESTY_BUILD_SHA

# Publish output already contains wwwroot/admin; copying the Vite build into
# wwwroot merges index.html/assets alongside it so the same server serves both
# the web client at / and the admin panel at /admin/.
COPY --from=build /app/publish /app
COPY --from=ui /ui/dist /app/wwwroot
COPY jesty-server/analyze-audio.py /app/analyze-audio.py
COPY jesty-server/requirements.txt /app/requirements.txt
COPY docker-entrypoint.sh /app/docker-entrypoint.sh
RUN chmod +x /app/docker-entrypoint.sh

ENV ASPNETCORE_URLS=http://+:5080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    JESTY_BUILD_VERSION=$JESTY_BUILD_VERSION \
    JESTY_BUILD_SHA=$JESTY_BUILD_SHA \
    JESTY_BUILD_CHANNEL=$JESTY_BUILD_CHANNEL \
    Music__Root=/music \
    Analysis__Python=python3 \
    Analysis__Script=/app/analyze-audio.py \
    Setup__FilePath=/data/setup.json \
    HOME=/data

EXPOSE 5080
VOLUME ["/music", "/data"]

HEALTHCHECK --interval=15s --timeout=3s --start-period=20s --retries=5 \
    CMD curl -fsS http://127.0.0.1:5080/health || exit 1

ENTRYPOINT ["/app/docker-entrypoint.sh"]
