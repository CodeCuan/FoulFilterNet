# FoulFilterNet's Web host on an NVIDIA card, for switching the GPU-holding
# service on and off (docs/06-doorman-plan.md). The weights and the per-user
# data directory are bind-mounted by docker-compose.yml, never baked in.
# Running natively still works; see README "Running in Docker".

# ---------------------------------------------------------------------------
# Build
# ---------------------------------------------------------------------------
# global.json is deliberately not copied: it pins the host's SDK feature band,
# and the image tag pins this one.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src

# Project files first, so a source edit does not invalidate the restore layer.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/FoulFilterNet.Domain/FoulFilterNet.Domain.csproj               src/FoulFilterNet.Domain/
COPY src/FoulFilterNet.Media/FoulFilterNet.Media.csproj                 src/FoulFilterNet.Media/
COPY src/FoulFilterNet.Transcription/FoulFilterNet.Transcription.csproj src/FoulFilterNet.Transcription/
COPY src/FoulFilterNet.SmartCut/FoulFilterNet.SmartCut.csproj           src/FoulFilterNet.SmartCut/
COPY src/FoulFilterNet.Pipeline/FoulFilterNet.Pipeline.csproj           src/FoulFilterNet.Pipeline/
COPY src/FoulFilterNet.Jobs/FoulFilterNet.Jobs.csproj                   src/FoulFilterNet.Jobs/
COPY src/FoulFilterNet.Sources/FoulFilterNet.Sources.csproj             src/FoulFilterNet.Sources/
COPY src/FoulFilterNet.Watch/FoulFilterNet.Watch.csproj                 src/FoulFilterNet.Watch/
COPY src/FoulFilterNet.Web/FoulFilterNet.Web.csproj                     src/FoulFilterNet.Web/
RUN dotnet restore src/FoulFilterNet.Web/FoulFilterNet.Web.csproj

COPY src/ src/

# Whisper.net's runtime packages copy natives for every platform whatever the
# target, so everything but linux-x64 (and runtimes/cuda/linux-x64) is pruned;
# the Windows CUDA build alone is ~150 MB.
RUN dotnet publish src/FoulFilterNet.Web/FoulFilterNet.Web.csproj -c Release --no-restore -o /app \
 && find /app/runtimes -mindepth 1 -maxdepth 2 -type d \
      \( -name 'win-*' -o -name 'macos-*' -o -name 'osx-*' -o -name 'linux-arm*' \
         -o -name 'linux-musl-*' -o -name 'browser-*' -o -name 'android-*' -o -name 'ios-*' \
         -o -name 'maccatalyst*' -o -name 'tvos-*' \) \
      -prune -exec rm -rf {} + \
 && test -f /app/runtimes/cuda/linux-x64/libggml-cuda-whisper.so

# ---------------------------------------------------------------------------
# Runtime
# ---------------------------------------------------------------------------
# Whisper.net.Runtime.Cuda 1.9.1's libggml-cuda-whisper.so was built with
# "Cuda compilation tools, release 13.0" (sm_86 among its targets) and has
# DT_NEEDED libcudart.so.13 and libcublas.so.13, read with readelf from the
# package. The 13.0 runtime image carries exactly those and asks the least of
# the host driver (>= 580); a newer 13.x image would refuse to start on a
# driver whose CUDA is older than its minor. libcuda.so.1 is the host driver's,
# injected at run time, never installed here.
FROM nvidia/cuda:13.0.3-runtime-ubuntu24.04 AS runtime

# The ASP.NET runtime, copied from Microsoft's image of the same Ubuntu
# (noble) rather than installed from a second apt repository.
COPY --from=mcr.microsoft.com/dotnet/aspnet:10.0-noble /usr/share/dotnet /usr/share/dotnet
RUN ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet

# libgomp1 for the CPU backend whisper.cpp also loads. curl, unzip and xz-utils
# fetch the tools below, and curl stays for the health check.
# InvariantGlobalization is on, so no ICU.
RUN apt-get update \
 && apt-get install -y --no-install-recommends ca-certificates curl unzip xz-utils libgomp1 \
 && rm -rf /var/lib/apt/lists/*

# ffmpeg/ffprobe: BtbN's static GPL build of the newest release branch, checked
# against that release's checksums. Not Ubuntu's: noble is stuck on 6.1.1, two
# majors behind the host, and the two disagree on how a filtergraph script is
# spelled (L03, FilterScript.OptionFor). Bump FFMPEG_BRANCH for a new release;
# `docker compose build --no-cache` picks up the branch's latest fixes.
ARG FFMPEG_BRANCH=9.1
RUN set -eu \
 && base="https://github.com/BtbN/FFmpeg-Builds/releases/latest/download" \
 && name="ffmpeg-n${FFMPEG_BRANCH}-latest-linux64-gpl-${FFMPEG_BRANCH}" \
 && cd /tmp \
 && curl -fsSL -o "$name.tar.xz" "$base/$name.tar.xz" \
 && curl -fsSL -o checksums.sha256 "$base/checksums.sha256" \
 && grep " $name.tar.xz\$" checksums.sha256 | sha256sum -c - \
 && tar -xJf "$name.tar.xz" \
 && install -m 755 "$name/bin/ffmpeg" "$name/bin/ffprobe" /usr/local/bin/ \
 && rm -rf "$name" "$name.tar.xz" checksums.sha256 \
 && ffmpeg -version | head -n 1 && ffprobe -version | head -n 1

# yt-dlp and Deno (the JavaScript runtime yt-dlp needs for YouTube), the latest
# releases at build time. YouTube breaks old yt-dlp builds often: updating it
# is `docker compose build --no-cache` (or bump YTDLP_VERSION). The standalone
# yt-dlp_linux binary bundles its own Python.
ARG YTDLP_VERSION=latest
ARG DENO_VERSION=latest
RUN set -eu \
 && if [ "$YTDLP_VERSION" = latest ]; then \
      yt="https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp_linux"; \
    else \
      yt="https://github.com/yt-dlp/yt-dlp/releases/download/${YTDLP_VERSION}/yt-dlp_linux"; \
    fi \
 && curl -fsSL -o /usr/local/bin/yt-dlp "$yt" \
 && chmod +x /usr/local/bin/yt-dlp \
 && if [ "$DENO_VERSION" = latest ]; then \
      deno="https://github.com/denoland/deno/releases/latest/download/deno-x86_64-unknown-linux-gnu.zip"; \
    else \
      deno="https://github.com/denoland/deno/releases/download/${DENO_VERSION}/deno-x86_64-unknown-linux-gnu.zip"; \
    fi \
 && curl -fsSL -o /tmp/deno.zip "$deno" \
 && unzip -q /tmp/deno.zip -d /usr/local/bin \
 && rm /tmp/deno.zip \
 && yt-dlp --version && deno --version

WORKDIR /app
COPY --from=build /app ./

# Kestrel on every interface inside: compose publishes it on the host's
# loopback only. The data and model paths are the mount points compose binds.
# NVIDIA_* ask the container toolkit for the compute driver libraries.
ENV ASPNETCORE_HTTP_PORTS=8000 \
    ASPNETCORE_URLS= \
    Storage__DataDirectory=/data \
    Transcription__ModelDirectory=/models \
    NVIDIA_VISIBLE_DEVICES=all \
    NVIDIA_DRIVER_CAPABILITIES=compute,utility

EXPOSE 8000

# /health is a probe: it does not count as activity, so this cannot keep the
# container from going idle.
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD curl -fsS -H "Host: localhost" http://127.0.0.1:8000/health || exit 1

ENTRYPOINT ["dotnet", "FoulFilterNet.Web.dll"]
